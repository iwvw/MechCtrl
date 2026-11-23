using System.Text;

namespace MechCtrl.EcProbe.Services;

internal static class AppPaths
{
    public static string DataDir { get; } = Resolve();

    public static string LogFile => Path.Combine(DataDir, "app.log");

    public static string SettingsFile => Path.Combine(DataDir, "ui.json");

    private static string Resolve()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MechCtrl");
            Directory.CreateDirectory(dir);
            return dir;
        }
        catch
        {
            var fallback = Path.Combine(Path.GetTempPath(), "MechCtrl");
            try
            {
                Directory.CreateDirectory(fallback);
                return fallback;
            }
            catch
            {
                return Path.GetTempPath();
            }
        }
    }
}

internal static class Log
{
    private const long MaxLogBytes = 1024 * 1024;
    private const int WriteRetries = 3;

    private static readonly System.Collections.Concurrent.BlockingCollection<string>
        Queue = new(new System.Collections.Concurrent.ConcurrentQueue<string>());

    private static readonly ManualResetEventSlim Idle = new(true);

    private static long _enqueued;
    private static long _written;
    private static long _dropped;

    public static long DroppedEntries => Interlocked.Read(ref _dropped);

    static Log()
    {
        var thread = new Thread(WriterLoop)
        {
            IsBackground = true,
            Name = "log-writer",
        };
        thread.Start();
    }

    public static void Info(string message) => Enqueue(Build("INFO", message, null));

    public static void Warn(string message) => Enqueue(Build("WARN", message, null));

    public static void Error(Exception? ex, string message) => Enqueue(Build("ERROR", message, ex));

    private static string Build(string level, string message, Exception? ex)
    {
        var sb = new StringBuilder(128);
        sb.Append('[').Append(DateTime.Now.ToString("HH:mm:ss.fff")).Append("] [")
          .Append(level).Append("] ").Append(message);

        if (ex is not null)
        {
            sb.Append('\n').Append(ex);
        }

        sb.Append("\n\n");
        return sb.ToString();
    }

    private static void Enqueue(string entry)
    {
        try
        {
            Interlocked.Increment(ref _enqueued);
            Idle.Reset();
            Queue.Add(entry);
        }
        catch
        {
            Interlocked.Decrement(ref _enqueued);
        }
    }

    private static void WriterLoop()
    {
        var buffer = new StringBuilder(4096);
        var count = 0;

        foreach (var entry in Queue.GetConsumingEnumerable())
        {
            buffer.Append(entry);
            count++;

            while (Queue.TryTake(out var next, 20))
            {
                buffer.Append(next);
                count++;
            }

            if (!TryAppend(buffer.ToString()))
            {
                Interlocked.Add(ref _dropped, count);
            }

            Interlocked.Add(ref _written, count);
            buffer.Clear();
            count = 0;

            if (Interlocked.Read(ref _written) >= Interlocked.Read(ref _enqueued))
            {
                Idle.Set();
            }
        }
    }

    private static bool TryAppend(string text)
    {
        for (var attempt = 0; attempt < WriteRetries; attempt++)
        {
            try
            {
                RotateIfNeeded();
                File.AppendAllText(AppPaths.LogFile, text);
                return true;
            }
            catch
            {
                if (attempt < WriteRetries - 1)
                {
                    Thread.Sleep(20 * (attempt + 1));
                }
            }
        }

        return false;
    }

    private static void RotateIfNeeded()
    {
        try
        {
            var info = new FileInfo(AppPaths.LogFile);
            if (info.Exists && info.Length >= MaxLogBytes)
            {
                File.Move(AppPaths.LogFile, AppPaths.LogFile + ".1", overwrite: true);
            }
        }
        catch
        {
        }
    }

    public static void Flush()
    {
        var deadline = Environment.TickCount64 + 2000;
        while (Interlocked.Read(ref _written) < Interlocked.Read(ref _enqueued)
               && Environment.TickCount64 < deadline)
        {
            Idle.Wait(20);
        }
    }
}

internal static class MonoClock
{
    public const long Never = long.MinValue;

    public static long NowMs => Environment.TickCount64;

    public static double ElapsedMs(long sinceMs) => NowMs - sinceMs;

    public static bool Within(long sinceMs, long windowMs) =>
        sinceMs != Never && NowMs - sinceMs < windowMs;
}