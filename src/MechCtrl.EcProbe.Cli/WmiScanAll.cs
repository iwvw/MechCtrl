using System.Management;

internal static class WmiScanAll
{
    public static int Run(string[] args)
    {
        var seconds = args.Length > 0 && int.TryParse(args[0], out var s) ? s : 30;

        var candidates = new[]
        {
            "AcpiTest_EventULong",
            "AcpiTest_EventString",
            "AcpiTest_EventPackage",
            "AcpiTest_QULong",
            "AcpiTest_QString",
            "AcpiTest_QSPackage",
            "AcpiTest_QPStorage",
            "AcpiTest_MPackage",
        };

        var exitCode = 0;
        var thread = new Thread(() => { exitCode = Listen(candidates, seconds); })
        {
            Name = "wmi-scan-all",
            IsBackground = false,
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        thread.Join();
        return exitCode;
    }

    private static int Listen(string[] candidates, int seconds)
    {
        var scope = new ManagementScope(@"\\.\root\WMI");
        scope.Options.EnablePrivileges = true;

        try
        {
            scope.Connect();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"连接 root\\WMI 失败: {ex.Message}");
            Console.WriteLine("请确认以管理员身份运行且 WMI 服务可用。");
            return 1;
        }

        var watchers = new List<(string Name, ManagementEventWatcher Watcher)>();
        var hits = new List<(string Source, string Detail)>();

        Console.WriteLine("=== 多通道 WMI 事件监听 ===");
        Console.WriteLine($"监听 {candidates.Length} 个候选类，持续 {seconds} 秒");
        Console.WriteLine("请按机身模式切换键 4-5 次");
        Console.WriteLine();

        foreach (var cls in candidates)
        {
            ManagementEventWatcher? watcher = null;
            try
            {
                var query = new WqlEventQuery($"SELECT * FROM {cls}");
                watcher = new ManagementEventWatcher(scope, query);

                watcher.EventArrived += (_, e) =>
                {
                    try
                    {
                        var props = e.NewEvent.Properties
                            .Cast<PropertyData>()
                            .Where(p => p.Value is not null)
                            .Select(p => $"{p.Name}={Format(p.Value)}")
                            .ToArray();

                        var detail = string.Join(", ", props);
                        lock (hits)
                        {
                            hits.Add((cls, detail));
                        }

                        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {cls}  {detail}");
                    }
                    catch
                    {
                    }
                };

                watcher.Start();
                watchers.Add((cls, watcher));
                Console.WriteLine($"  ✓ {cls} 订阅成功");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ✗ {cls} 失败: {ex.Message}");
                if (watcher is not null)
                {
                    try { watcher.Stop(); } catch { }
                    watcher.Dispose();
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine("等待事件...");
        Console.WriteLine();

        Thread.Sleep(seconds * 1000);

        foreach (var (_, w) in watchers)
        {
            try
            {
                w.Stop();
                w.Dispose();
            }
            catch
            {
            }
        }

        Console.WriteLine();
        Console.WriteLine($"=== 收到 {hits.Count} 个事件 ===");

        if (hits.Count == 0)
        {
            Console.WriteLine("全部通道都没有事件。");
            Console.WriteLine("说明该机型的 Q-Key 不走 WMI 上报，需要换方案。");
        }
        else
        {
            foreach (var group in hits.GroupBy(h => h.Source))
            {
                Console.WriteLine($"  {group.Key}: {group.Count()} 个");
                foreach (var h in group.Take(5))
                {
                    Console.WriteLine($"    {h.Detail}");
                }
            }
        }

        return 0;
    }

    private static string Format(object value)
    {
        return value switch
        {
            byte[] bytes => $"[{string.Join(",", bytes.Select(b => b.ToString("X2")))}]",
            Array arr => $"[{string.Join(",", arr.Cast<object>())}]",
            _ => value.ToString() ?? "",
        };
    }
}
