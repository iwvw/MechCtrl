using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MechCtrl.EcProbe.Services.Api;

internal sealed class LocalApiServer : IDisposable
{
    private const int MaxHeaderBytes = 32 * 1024;
    private const int MaxBodyBytes = 1024 * 1024;
    private const int BroadcastIntervalMs = 1000;

    private readonly ApiControl _control = new();
    private readonly List<WsClient> _clients = new();
    private readonly object _clientsGate = new();

    private TcpListener? _listener;
    private Thread? _acceptThread;
    private Timer? _broadcastTimer;
    private volatile bool _stopping;
    private bool? _previousBackgroundMode;

    public int Port { get; }

    public string Token { get; }

    public bool IsRunning { get; private set; }

    public bool HasClients
    {
        get
        {
            lock (_clientsGate)
            {
                return _clients.Count > 0;
            }
        }
    }

    public LocalApiServer(int port, string token)
    {
        Port = port;
        Token = token;
    }

    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        try
        {
            _listener = new TcpListener(IPAddress.Loopback, Port);
            _listener.Start();
        }
        catch (Exception ex)
        {
            Log.Warn($"api listen failed on 127.0.0.1:{Port}: {ex.Message}");
            _listener = null;
            return;
        }

        IsRunning = true;
        _stopping = false;

        _acceptThread = new Thread(AcceptLoop)
        {
            IsBackground = true,
            Name = "MechCtrl.Api",
        };
        _acceptThread.Start();

        _broadcastTimer = new Timer(_ => BroadcastTick(), null, BroadcastIntervalMs, BroadcastIntervalMs);
    }

    private void AcceptLoop()
    {
        while (!_stopping)
        {
            TcpClient client;
            try
            {
                client = _listener!.AcceptTcpClient();
            }
            catch (SocketException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Warn($"api accept failed: {ex.Message}");
                continue;
            }

            _ = Task.Run(() => HandleClient(client));
        }
    }

    private async Task HandleClient(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;

                using var stream = client.GetStream();
                stream.ReadTimeout = 10000;

                var request = await ReadRequestAsync(stream).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                if (IsWebSocketRequest(request))
                {
                    if (!IsAuthorized(request))
                    {
                        await WriteStatusAsync(stream, 401, "Unauthorized", "unauthorized").ConfigureAwait(false);
                        return;
                    }

                    stream.ReadTimeout = Timeout.Infinite;
                    await HandleWebSocketAsync(stream, request).ConfigureAwait(false);
                    return;
                }

                await RouteAsync(stream, request).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warn($"api client failed: {ex.Message}");
            }
        }
    }

    private async Task RouteAsync(NetworkStream stream, HttpRequest request)
    {
        if (request.Method == "OPTIONS")
        {
            await WriteStatusAsync(stream, 200, "OK", null).ConfigureAwait(false);
            return;
        }

        if (request.Path is "/" or "/index.html" or "/dashboard")
        {
            var html = Encoding.UTF8.GetBytes(ApiDashboard.Html(Port));
            await WriteResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", html).ConfigureAwait(false);
            return;
        }

        if (request.Path == "/api/v1/health")
        {
            var health = JsonSerializer.Serialize(new
            {
                status = "ok",
                port = Port,
                clients = ClientCount,
                time = DateTimeOffset.Now,
            }, ApiControl.Json);
            await WriteJsonAsync(stream, 200, health).ConfigureAwait(false);
            return;
        }

        if (!request.Path.StartsWith("/api/v1", StringComparison.Ordinal))
        {
            await WriteStatusAsync(stream, 404, "Not Found", "not found").ConfigureAwait(false);
            return;
        }

        if (!IsAuthorized(request))
        {
            await WriteJsonAsync(stream, 401, "{\"error\":\"unauthorized\"}").ConfigureAwait(false);
            return;
        }

        var result = await DispatchAsync(request).ConfigureAwait(false);
        var json = result.Payload is null
            ? "{}"
            : JsonSerializer.Serialize(result.Payload, ApiControl.Json);

        await WriteJsonAsync(stream, result.Status, json).ConfigureAwait(false);
    }

    private async Task<ApiResult> DispatchAsync(HttpRequest request)
    {
        JsonElement body;
        try
        {
            body = ParseBody(request);
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Error(400, ex.Message);
        }

        if (request.Method == "GET")
        {
            switch (request.Path)
            {
                case "/api/v1/state":
                    return await _control.ReadAsync(() => _control.BuildState()).ConfigureAwait(false);
                case "/api/v1/live":
                    return await _control.ReadAsync(() => _control.BuildLive()).ConfigureAwait(false);
                case "/api/v1/telemetry":
                    return await _control.ReadAsync(() => _control.BuildTelemetry()).ConfigureAwait(false);
                case "/api/v1/capabilities":
                    return await _control.ReadAsync(() => _control.BuildCapabilities()).ConfigureAwait(false);
                case "/api/v1/control":
                    return await _control.ReadAsync(() => _control.QuickControls()).ConfigureAwait(false);
                case "/api/v1/presets":
                    return await _control.ReadAsync(() => (object)PresetList()).ConfigureAwait(false);
                default:
                    return ApiResult.Error(404, $"未知路径: {request.Path}");
            }
        }

        if (request.Method != "POST")
        {
            return ApiResult.Error(405, "仅支持 GET / POST");
        }

        switch (request.Path)
        {
            case "/api/v1/mode":
                return await _control.ExecuteAsync("mode", body).ConfigureAwait(false);
            case "/api/v1/fan-boost":
                return await _control.ExecuteAsync("fan-boost", body).ConfigureAwait(false);
            case "/api/v1/turbo":
                return await _control.ExecuteAsync("turbo", body).ConfigureAwait(false);
            case "/api/v1/touchpad":
                return await _control.ExecuteAsync("touchpad", body).ConfigureAwait(false);
            case "/api/v1/backlight":
                return await _control.ExecuteAsync("backlight", body).ConfigureAwait(false);
            case "/api/v1/battery-limit":
                return await _control.ExecuteAsync("battery-limit", body).ConfigureAwait(false);
            case "/api/v1/gpu-power":
                return await _control.ExecuteAsync("gpu-power", body).ConfigureAwait(false);
            case "/api/v1/gpu-offsets":
                return await _control.ExecuteAsync("gpu-offsets", body).ConfigureAwait(false);
            case "/api/v1/gpu-thermal":
                return await _control.ExecuteAsync("gpu-thermal", body).ConfigureAwait(false);
            case "/api/v1/presets/apply":
                return await _control.ExecuteAsync("preset-apply", body).ConfigureAwait(false);
            case "/api/v1/presets":
                return await _control.ExecuteAsync("preset-upsert", body).ConfigureAwait(false);
            case "/api/v1/presets/remove":
                return await _control.ExecuteAsync("preset-remove", body).ConfigureAwait(false);
            case "/api/v1/settings":
                return await _control.ExecuteAsync("settings", body).ConfigureAwait(false);
            case "/api/v1/osd":
                return await _control.ExecuteAsync("osd", body).ConfigureAwait(false);
            case "/api/v1/window":
                return await _control.ExecuteAsync("window", body).ConfigureAwait(false);
            case "/api/v1/restore":
                return await _control.ExecuteAsync("restore", body).ConfigureAwait(false);
            case "/api/v1/command":
                var action = ApiControl.Str(body, "action") ?? string.Empty;
                return await _control.ExecuteAsync(action, body).ConfigureAwait(false);
            default:
                return ApiResult.Error(404, $"未知路径: {request.Path}");
        }
    }

    private static object[] PresetList()
    {
        return MechCtrl.Hardware.PowerPresets.LoadAll().Select(p => (object)new
        {
            p.Key,
            p.Name,
            p.Description,
            p.Pl1,
            p.Pl2,
            p.Pl4,
            p.Tcc,
            p.GpuDbWatts,
            p.GpuDbEnabled,
            p.GpuCoreOffsetMhz,
            p.GpuMemoryOffsetMhz,
            p.TurboBoost,
            p.MaxProcessorPercent,
            p.FanBoost,
            p.IsBuiltin,
        }).ToArray();
    }

    private int ClientCount
    {
        get
        {
            lock (_clientsGate)
            {
                return _clients.Count;
            }
        }
    }

    private async void BroadcastTick()
    {
        if (!IsRunning || _stopping)
        {
            return;
        }

        WsClient[] clients;
        lock (_clientsGate)
        {
            clients = _clients.ToArray();
        }

        if (clients.Length == 0)
        {
            return;
        }

        try
        {
            var result = await _control.ReadAsync(() => _control.BuildLive()).ConfigureAwait(false);
            var json = JsonSerializer.Serialize(new { type = "state", data = result.Payload }, ApiControl.Json);

            foreach (var client in clients)
            {
                client.SendText(json);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"api broadcast failed: {ex.Message}");
        }
    }

    private void OnClientsChanged()
    {
        bool hasClients;
        lock (_clientsGate)
        {
            hasClients = _clients.Count > 0;
        }

        if (hasClients)
        {
            WorkingSetTrimmer.BeginActivity("Api");
            if (_previousBackgroundMode is null)
            {
                _previousBackgroundMode = HardwareSession.Current.Monitor.BackgroundMode;
            }

            HardwareSession.Current.Monitor.BackgroundMode = false;
        }
        else
        {
            WorkingSetTrimmer.EndActivity("Api");
            if (_previousBackgroundMode is bool previous)
            {
                HardwareSession.Current.Monitor.BackgroundMode = previous;
                _previousBackgroundMode = null;
            }
        }
    }

    private async Task HandleWebSocketAsync(NetworkStream stream, HttpRequest request)
    {
        var key = request.Headers.TryGetValue("sec-websocket-key", out var k) ? k : null;
        if (string.IsNullOrWhiteSpace(key))
        {
            await WriteStatusAsync(stream, 400, "Bad Request", "missing websocket key").ConfigureAwait(false);
            return;
        }

        var accept = Convert.ToBase64String(SHA1.HashData(
            Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));

        var handshake =
            "HTTP/1.1 101 Switching Protocols\r\n" +
            "Upgrade: websocket\r\n" +
            "Connection: Upgrade\r\n" +
            $"Sec-WebSocket-Accept: {accept}\r\n" +
            "\r\n";

        var handshakeBytes = Encoding.ASCII.GetBytes(handshake);
        await stream.WriteAsync(handshakeBytes).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);

        var client = new WsClient(stream);
        lock (_clientsGate)
        {
            _clients.Add(client);
        }

        OnClientsChanged();

        try
        {
            var hello = JsonSerializer.Serialize(new
            {
                type = "hello",
                port = Port,
                intervalMs = BroadcastIntervalMs,
            }, ApiControl.Json);
            client.SendText(hello);

            await WebSocketLoopAsync(client).ConfigureAwait(false);
        }
        finally
        {
            lock (_clientsGate)
            {
                _clients.Remove(client);
            }

            OnClientsChanged();
        }
    }

    private async Task WebSocketLoopAsync(WsClient client)
    {
        var stream = client.Stream;
        var buffer = new byte[8];
        var payload = new MemoryStream();

        while (!_stopping)
        {
            if (!await ReadExactAsync(stream, buffer, 0, 2).ConfigureAwait(false))
            {
                return;
            }

            var opcode = buffer[0] & 0x0F;
            var masked = (buffer[1] & 0x80) != 0;
            long length = buffer[1] & 0x7F;

            if (length == 126)
            {
                if (!await ReadExactAsync(stream, buffer, 0, 2).ConfigureAwait(false)) return;
                length = (buffer[0] << 8) | buffer[1];
            }
            else if (length == 127)
            {
                if (!await ReadExactAsync(stream, buffer, 0, 8).ConfigureAwait(false)) return;
                length = 0;
                for (var i = 0; i < 8; i++)
                {
                    length = (length << 8) | buffer[i];
                }
            }

            if (length < 0 || length > MaxBodyBytes)
            {
                return;
            }

            var mask = new byte[4];
            if (masked && !await ReadExactAsync(stream, mask, 0, 4).ConfigureAwait(false))
            {
                return;
            }

            payload.SetLength(0);
            if (length > 0)
            {
                var data = new byte[length];
                if (!await ReadExactAsync(stream, data, 0, (int)length).ConfigureAwait(false))
                {
                    return;
                }

                if (masked)
                {
                    for (var i = 0; i < data.Length; i++)
                    {
                        data[i] ^= mask[i % 4];
                    }
                }

                payload.Write(data, 0, data.Length);
            }

            switch (opcode)
            {
                case 0x1:
                    await OnWebSocketMessageAsync(client, Encoding.UTF8.GetString(payload.ToArray())).ConfigureAwait(false);
                    break;
                case 0x8:
                    client.SendFrame(0x8, Array.Empty<byte>());
                    return;
                case 0x9:
                    client.SendFrame(0xA, payload.ToArray());
                    break;
            }
        }
    }

    private async Task OnWebSocketMessageAsync(WsClient client, string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var action = ApiControl.Str(root, "action") ?? string.Empty;
            if (action.Length == 0)
            {
                client.SendText(JsonSerializer.Serialize(new { type = "ack", ok = false, error = "缺少 action" }, ApiControl.Json));
                return;
            }

            var body = root.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object
                ? payload
                : root;

            var result = await _control.ExecuteAsync(action, body).ConfigureAwait(false);
            var ack = JsonSerializer.Serialize(new
            {
                type = "ack",
                action,
                ok = result.Status < 400,
                status = result.Status,
                data = result.Payload,
            }, ApiControl.Json);

            client.SendText(ack);
        }
        catch (Exception ex)
        {
            client.SendText(JsonSerializer.Serialize(new { type = "ack", ok = false, error = ex.Message }, ApiControl.Json));
        }
    }

    private bool IsAuthorized(HttpRequest request)
    {
        if (string.IsNullOrEmpty(Token))
        {
            return true;
        }

        string? provided = null;

        if (request.Headers.TryGetValue("authorization", out var auth)
            && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            provided = auth[7..].Trim();
        }
        else if (request.Headers.TryGetValue("x-api-token", out var headerToken))
        {
            provided = headerToken.Trim();
        }
        else if (request.Query.TryGetValue("token", out var queryToken))
        {
            provided = queryToken;
        }

        if (string.IsNullOrEmpty(provided))
        {
            return false;
        }

        var a = Encoding.UTF8.GetBytes(provided);
        var b = Encoding.UTF8.GetBytes(Token);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static bool IsWebSocketRequest(HttpRequest request) =>
        request.Method == "GET"
        && request.Headers.TryGetValue("upgrade", out var upgrade)
        && upgrade.Contains("websocket", StringComparison.OrdinalIgnoreCase);

    private static JsonElement ParseBody(HttpRequest request)
    {
        try
        {
            using var doc = request.Body.Length == 0
                ? JsonDocument.Parse("{}")
                : JsonDocument.Parse(request.Body);
            return doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"请求体 JSON 无效: {ex.Message}");
        }
    }

    private async Task<HttpRequest?> ReadRequestAsync(NetworkStream stream)
    {
        var header = new MemoryStream();
        var buffer = new byte[1024];

        while (header.Length < MaxHeaderBytes)
        {
            var read = await stream.ReadAsync(buffer).ConfigureAwait(false);
            if (read <= 0)
            {
                return null;
            }

            header.Write(buffer, 0, read);

            var bytes = header.GetBuffer();
            var end = IndexOfDoubleCrlf(bytes, (int)header.Length);
            if (end >= 0)
            {
                var headerText = Encoding.ASCII.GetString(bytes, 0, end);
                var bodyStart = end + 4;

                var request = ParseHeader(headerText);
                if (request is null)
                {
                    return null;
                }

                var contentLength = request.Headers.TryGetValue("content-length", out var cl)
                    && int.TryParse(cl, out var parsed) ? Math.Min(parsed, MaxBodyBytes) : 0;

                var body = new byte[contentLength];
                var alreadyHave = (int)header.Length - bodyStart;
                var copied = Math.Min(alreadyHave, contentLength);
                if (copied > 0)
                {
                    Array.Copy(bytes, bodyStart, body, 0, copied);
                }

                while (copied < contentLength)
                {
                    var readBody = await stream.ReadAsync(body.AsMemory(copied, contentLength - copied)).ConfigureAwait(false);
                    if (readBody <= 0)
                    {
                        break;
                    }

                    copied += readBody;
                }

                request.Body = body.AsSpan(0, copied).ToArray();
                return request;
            }
        }

        return null;
    }

    private static int IndexOfDoubleCrlf(byte[] bytes, int length)
    {
        for (var i = 0; i + 3 < length; i++)
        {
            if (bytes[i] == 13 && bytes[i + 1] == 10 && bytes[i + 2] == 13 && bytes[i + 3] == 10)
            {
                return i;
            }
        }

        return -1;
    }

    private static HttpRequest? ParseHeader(string headerText)
    {
        var lines = headerText.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0)
        {
            return null;
        }

        var requestLine = lines[0].Split(' ');
        if (requestLine.Length < 2)
        {
            return null;
        }

        var target = requestLine[1];
        var path = target;
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var qIndex = target.IndexOf('?');
        if (qIndex >= 0)
        {
            path = target[..qIndex];
            foreach (var pair in target[(qIndex + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                if (eq < 0)
                {
                    query[Uri.UnescapeDataString(pair)] = string.Empty;
                }
                else
                {
                    query[Uri.UnescapeDataString(pair[..eq])] = Uri.UnescapeDataString(pair[(eq + 1)..]);
                }
            }
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
        }

        return new HttpRequest
        {
            Method = requestLine[0].ToUpperInvariant(),
            Path = path,
            Query = query,
            Headers = headers,
        };
    }

    private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buffer, int offset, int count)
    {
        var total = 0;
        while (total < count)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset + total, count - total)).ConfigureAwait(false);
            if (read <= 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }

    private static Task WriteJsonAsync(NetworkStream stream, int status, string json) =>
        WriteResponseAsync(stream, status, StatusText(status), "application/json; charset=utf-8",
            Encoding.UTF8.GetBytes(json));

    private static Task WriteStatusAsync(NetworkStream stream, int status, string statusText, string? message) =>
        WriteResponseAsync(stream, status, statusText, "application/json; charset=utf-8",
            Encoding.UTF8.GetBytes(message is null ? "{}" : JsonSerializer.Serialize(new { error = message })));

    private static async Task WriteResponseAsync(
        NetworkStream stream, int status, string statusText, string contentType, byte[] body)
    {
        var header = new StringBuilder(256);
        header.Append("HTTP/1.1 ").Append(status).Append(' ').Append(statusText).Append("\r\n");
        header.Append("Content-Type: ").Append(contentType).Append("\r\n");
        header.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        header.Append("Connection: close\r\n");
        header.Append("Access-Control-Allow-Origin: *\r\n");
        header.Append("Access-Control-Allow-Headers: Authorization, Content-Type, X-Api-Token\r\n");
        header.Append("Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n");
        header.Append("Cache-Control: no-store\r\n");
        header.Append("\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(header.ToString())).ConfigureAwait(false);
        if (body.Length > 0)
        {
            await stream.WriteAsync(body).ConfigureAwait(false);
        }

        await stream.FlushAsync().ConfigureAwait(false);
    }

    private static string StatusText(int status) => status switch
    {
        200 => "OK",
        204 => "No Content",
        400 => "Bad Request",
        401 => "Unauthorized",
        404 => "Not Found",
        405 => "Method Not Allowed",
        409 => "Conflict",
        _ => "Error",
    };

    public void Dispose()
    {
        if (!IsRunning && _listener is null)
        {
            return;
        }

        _stopping = true;
        IsRunning = false;

        try
        {
            _broadcastTimer?.Dispose();
        }
        catch
        {
        }

        _broadcastTimer = null;

        try
        {
            _listener?.Stop();
        }
        catch
        {
        }

        _listener = null;

        WsClient[] clients;
        lock (_clientsGate)
        {
            clients = _clients.ToArray();
            _clients.Clear();
        }

        foreach (var client in clients)
        {
            client.Close();
        }

        OnClientsChanged();
    }

    private sealed class HttpRequest
    {
        public string Method { get; init; } = "GET";

        public string Path { get; init; } = "/";

        public Dictionary<string, string> Query { get; init; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);

        public byte[] Body { get; set; } = Array.Empty<byte>();
    }

    private sealed class WsClient
    {
        private readonly object _writeGate = new();
        private volatile bool _closed;

        public WsClient(NetworkStream stream) => Stream = stream;

        public NetworkStream Stream { get; }

        public void SendText(string text) => SendFrame(0x1, Encoding.UTF8.GetBytes(text));

        public void SendFrame(byte opcode, byte[] payload)
        {
            if (_closed)
            {
                return;
            }

            var frame = BuildFrame(opcode, payload);

            lock (_writeGate)
            {
                if (_closed)
                {
                    return;
                }

                try
                {
                    Stream.Write(frame, 0, frame.Length);
                    Stream.Flush();
                }
                catch
                {
                    _closed = true;
                }
            }
        }

        public void Close()
        {
            _closed = true;
            try
            {
                Stream.Close();
            }
            catch
            {
            }
        }

        private static byte[] BuildFrame(byte opcode, byte[] payload)
        {
            using var ms = new MemoryStream(payload.Length + 10);
            ms.WriteByte((byte)(0x80 | opcode));

            if (payload.Length < 126)
            {
                ms.WriteByte((byte)payload.Length);
            }
            else if (payload.Length < 65536)
            {
                ms.WriteByte(126);
                ms.WriteByte((byte)(payload.Length >> 8));
                ms.WriteByte((byte)(payload.Length & 0xFF));
            }
            else
            {
                ms.WriteByte(127);
                for (var i = 7; i >= 0; i--)
                {
                    ms.WriteByte((byte)((long)payload.Length >> (8 * i) & 0xFF));
                }
            }

            ms.Write(payload, 0, payload.Length);
            return ms.ToArray();
        }
    }
}
