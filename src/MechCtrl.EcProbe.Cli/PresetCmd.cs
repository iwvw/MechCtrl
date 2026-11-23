using System.Text.Json;
using MechCtrl.Hardware;

internal static class PresetCmd
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static int Run(string[] args)
    {
        if (args.Length == 0 || args[0] == "list")
        {
            return List(args.Length > 1 && args[1] == "--json");
        }

        return args[0] switch
        {
            "show" => Show(args.Skip(1).ToArray()),
            "add" => Add(args.Skip(1).ToArray()),
            "update" => Update(args.Skip(1).ToArray()),
            "remove" or "rm" => Remove(args.Skip(1).ToArray()),
            "export" => Export(args.Skip(1).ToArray()),
            "import" => Import(args.Skip(1).ToArray()),
            "apply" => Apply(args.Skip(1).ToArray()),
            "gpu" => Gpu(),
            "custom" => Custom(),
            "path" => PathCmd(),
            _ => Usage(),
        };
    }

    private static int Usage()
    {
        Console.WriteLine("""
            preset 子命令：
              list [--json]              列出全部预设
              show <key> [--json]        查看单个预设完整配置
              add <file.json>            从 JSON 新增预设
              update <file.json>         从 JSON 更新预设（按 key）
              remove <key>               删除自定义预设
              export <file.json>         导出全部自定义预设
              import <file.json>         导入预设（合并）
              apply <key>                应用预设
              gpu                        查看 GPU 功耗状态
              custom                     切到自定义模式
              path                       显示预设存储路径

            JSON 字段（全部必填）：
              Key, Name, Description,
              Pl1, Pl2, Pl4, Tcc,
              GpuDbWatts, GpuDbEnabled,
              GpuCoreOffsetMhz, GpuMemoryOffsetMhz,
              TurboBoost, MaxProcessorPercent, FanBoost
            """);
        return 1;
    }

    private static int PathCmd()
    {
        Console.WriteLine($"预设存储: {PowerPresets.StorePath}");
        Console.WriteLine($"模式状态: {ModeStateStore.Path}");
        return 0;
    }

    private static int List(bool json)
    {
        var all = PowerPresets.LoadAll();

        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(all, JsonOptions));
            return 0;
        }

        foreach (var p in all)
        {
            var tag = p.IsBuiltin ? "[内置]" : "[自定义]";
            Console.WriteLine($"{tag} {p.Key}");
            Console.WriteLine($"    {p.Name} · {p.Description}");
            Console.WriteLine($"    {p.Summary}");
            Console.WriteLine($"    {p.GlobalSummary}");
        }

        return 0;
    }

    private static int Show(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("用法: preset show <key> [--json]");
            return 1;
        }

        var preset = PowerPresets.Find(args[0]);
        if (preset is null)
        {
            Console.WriteLine($"未找到预设: {args[0]}");
            return 1;
        }

        if (args.Length > 1 && args[1] == "--json")
        {
            Console.WriteLine(JsonSerializer.Serialize(preset, JsonOptions));
            return 0;
        }

        Console.WriteLine($"Key         : {preset.Key}");
        Console.WriteLine($"名称        : {preset.Name}");
        Console.WriteLine($"说明        : {preset.Description}");
        Console.WriteLine($"来源        : {(preset.IsBuiltin ? "内置" : "自定义")}");
        Console.WriteLine($"PL1/PL2/PL4 : {preset.Pl1}/{preset.Pl2}/{preset.Pl4} W");
        Console.WriteLine($"TCC         : {preset.Tcc} °");
        Console.WriteLine($"GPU DB      : {(preset.GpuDbEnabled ? $"{preset.GpuDbWatts} W" : "关闭")}");
        Console.WriteLine($"GPU 核心偏移: {preset.GpuCoreOffsetMhz:+#;-#;0} MHz");
        Console.WriteLine($"GPU 显存偏移: {preset.GpuMemoryOffsetMhz:+#;-#;0} MHz");
        Console.WriteLine($"睿频        : {(preset.TurboBoost ? "开" : "关")}");
        Console.WriteLine($"处理器上限  : {preset.MaxProcessorPercent} %");
        Console.WriteLine($"强冷        : {(preset.FanBoost ? "开" : "关")}");

        return 0;
    }

    private static int Add(string[] args) => SaveFromFile(args, requireExisting: false);

    private static int Update(string[] args) => SaveFromFile(args, requireExisting: true);

    private static int SaveFromFile(string[] args, bool requireExisting)
    {
        if (args.Length == 0)
        {
            Console.WriteLine($"用法: preset {(requireExisting ? "update" : "add")} <file.json>");
            return 1;
        }

        if (!File.Exists(args[0]))
        {
            Console.WriteLine($"文件不存在: {args[0]}");
            return 1;
        }

        try
        {
            var json = File.ReadAllText(args[0]);
            var preset = JsonSerializer.Deserialize<PowerPreset>(json, JsonOptions);

            if (preset is null)
            {
                Console.WriteLine("JSON 解析失败");
                return 1;
            }

            if (requireExisting && PowerPresets.Find(preset.Key) is null)
            {
                Console.WriteLine($"预设不存在: {preset.Key}");
                return 1;
            }

            preset.Validate();
            PowerPresets.AddOrUpdate(preset);

            Console.WriteLine($"已保存预设 {preset.Key}（{preset.Name}）");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"保存失败: {ex.Message}");
            return 1;
        }
    }

    private static int Remove(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("用法: preset remove <key>");
            return 1;
        }

        var ok = PowerPresets.Remove(args[0]);
        Console.WriteLine(ok ? $"已删除 {args[0]}" : $"删除失败（内置预设或不存在）: {args[0]}");

        return ok ? 0 : 1;
    }

    private static int Export(string[] args)
    {
        var target = args.Length > 0 ? args[0] : "presets.json";

        try
        {
            var custom = PowerPresets.LoadCustom();
            File.WriteAllText(target, JsonSerializer.Serialize(custom, JsonOptions));
            Console.WriteLine($"已导出 {custom.Count} 个自定义预设到 {target}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"导出失败: {ex.Message}");
            return 1;
        }
    }

    private static int Import(string[] args)
    {
        if (args.Length == 0 || !File.Exists(args[0]))
        {
            Console.WriteLine("用法: preset import <file.json>");
            return 1;
        }

        try
        {
            var json = File.ReadAllText(args[0]);
            var list = JsonSerializer.Deserialize<List<PowerPreset>>(json, JsonOptions);

            if (list is null)
            {
                Console.WriteLine("JSON 解析失败");
                return 1;
            }

            var count = 0;
            var skipped = 0;
            foreach (var preset in list)
            {
                if (preset is null)
                {
                    skipped++;
                    Console.WriteLine("跳过 null 项");
                    continue;
                }

                try
                {
                    preset.Validate();
                    PowerPresets.AddOrUpdate(preset with { IsBuiltin = false });
                    count++;
                }
                catch (Exception ex)
                {
                    skipped++;
                    Console.WriteLine($"跳过 {preset?.Key ?? "(未知)"}: {ex.Message}");
                }
            }

            Console.WriteLine($"已导入 {count} 个预设,跳过 {skipped} 个");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"导入失败: {ex.Message}");
            return 1;
        }
    }

    private static int Apply(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("用法: preset apply <key>");
            return 1;
        }

        var preset = PowerPresets.Find(args[0]);
        if (preset is null)
        {
            Console.WriteLine($"未找到预设: {args[0]}");
            return 1;
        }

        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用（需管理员）");
            return 1;
        }

        var cpu = new CpuFrequencyController();
        var gpu = new GpuPowerController(ec);
        var qkey = new QKeyModeController(ec);
        var state = ModeStateStore.Load();
        var orchestrator = new ModeOrchestrator(ec, qkey, cpu, gpu, state);

        Console.WriteLine($"应用 {preset.Name} …");
        var result = orchestrator.ApplyPreset(preset);

        Console.WriteLine($"  CPU={result.CpuOk} GPU={result.GpuDbOk} " +
                          $"Offset={result.GpuOffsetOk} Turbo={result.TurboOk}");
        Console.WriteLine($"  {result.Detail}");

        ShowState(ec, cpu, qkey);
        return 0;
    }

    private static int Gpu()
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用（需管理员）");
            return 1;
        }

        var gpu = new GpuPowerController(ec);
        var s = gpu.Read();

        Console.WriteLine($"DB_CTRL={s.DbCtrl:X2} FLAG={s.DbFlag:X2} WATTS={s.DbWatts} TGP_OFF={s.TgpOffset}");
        Console.WriteLine($"状态: {s.Description}  握手={(s.HandshakeOk ? "OK" : "异常")}");

        var nv = NvApi.ReadClockOffsets();
        Console.WriteLine(nv is null
            ? "NVAPI: 不可用"
            : $"NVAPI: 核心 {nv.CoreMhz:+0;-0;0} / 显存 {nv.MemoryMhz:+0;-0;0} MHz");

        return 0;
    }

    private static int Custom()
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用（需管理员）");
            return 1;
        }

        var cpu = new CpuFrequencyController();
        var gpu = new GpuPowerController(ec);
        var qkey = new QKeyModeController(ec);
        var state = ModeStateStore.Load();
        var orchestrator = new ModeOrchestrator(ec, qkey, cpu, gpu, state);

        var result = orchestrator.ApplyMode(PowerMode.Custom);
        Console.WriteLine($"切到自定义: ec={result.EcOk} turbo={result.TurboOk}");
        Console.WriteLine($"  {result.Detail}");

        ShowState(ec, cpu, qkey);
        return 0;
    }

    private static void ShowState(EcTransport ec, CpuFrequencyController cpu, QKeyModeController qkey)
    {
        var stored = qkey.ReadCustomParameters();

        Console.WriteLine("--- 回读 ---");
        Console.WriteLine($"Custom 槽: PL1={stored.Pl1} PL2={stored.Pl2} PL4={stored.Pl4} TCC={stored.Tcc}°");
        Console.WriteLine($"CLAMP={ec.Read(EcRegisters.FanBoostClamp):X2} " +
                          $"MODE={ec.Read(EcRegisters.ModeIndex):X2} " +
                          $"CUSTOM={ec.Read(0x0706):X2}");
        Console.WriteLine($"睿频={cpu.GetTurboBoost()} 处理器上限={cpu.GetMaxProcessorState()}%");

        var g = new GpuPowerController(ec).Read();
        Console.WriteLine($"DB_WATTS={g.DbWatts} ({g.Description})");
    }
}
