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
    private static readonly System.Collections.Concurrent.BlockingCollection<string>
        Queue = new(new System.Collections.Concurrent.ConcurrentQueue<string>());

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
            Queue.Add(entry);
        }
        catch
        {
        }
    }

    private static void WriterLoop()
    {
        var buffer = new StringBuilder(4096);

        foreach (var entry in Queue.GetConsumingEnumerable())
        {
            buffer.Append(entry);

            while (Queue.TryTake(out var next, 20))
            {
                buffer.Append(next);
            }

            try
            {
                File.AppendAllText(AppPaths.LogFile, buffer.ToString());
            }
            catch
            {
            }

            buffer.Clear();
        }
    }

    public static void Flush()
    {
        var deadline = Environment.TickCount64 + 500;
        while (Queue.Count > 0 && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(20);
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
