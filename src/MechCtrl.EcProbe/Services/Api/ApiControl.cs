using System.Text.Json;
using System.Text.Json.Serialization;
using MechCtrl.Hardware;

namespace MechCtrl.EcProbe.Services.Api;

internal sealed record ApiResult(int Status, object? Payload)
{
    public static ApiResult Ok(object? payload = null) => new(200, payload);

    public static ApiResult Error(int status, string message) => new(status, new { error = message });
}

internal sealed class ApiControl
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool? _ramFanTableSupported;
    private object? _capabilities;
    private readonly object _capGate = new();

    private static HardwareSession Session => HardwareSession.Current;

    public async Task<ApiResult> ReadAsync(Func<object?> build)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var payload = await Task.Run(build).ConfigureAwait(false);
            return ApiResult.Ok(payload);
        }
        catch (Exception ex)
        {
            Log.Warn($"api read failed: {ex.Message}");
            return ApiResult.Error(500, ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ApiResult> ExecuteAsync(string action, JsonElement body)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Execute(action, body)).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Error(400, ex.Message);
        }
        catch (NotSupportedException ex)
        {
            return ApiResult.Error(409, ex.Message);
        }
        catch (Exception ex)
        {
            Log.Warn($"api action '{action}' failed: {ex.Message}");
            return ApiResult.Error(500, ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    private ApiResult Execute(string action, JsonElement body) => action switch
    {
        "mode" => SetMode(Str(body, "mode")),
        "fan-boost" => SetFanBoost(Bool(body, "enabled") ?? throw new ArgumentException("缺少 enabled")),
        "turbo" => SetTurbo(Bool(body, "enabled") ?? throw new ArgumentException("缺少 enabled")),
        "touchpad" => SetTouchpad(Bool(body, "enabled") ?? throw new ArgumentException("缺少 enabled")),
        "backlight" => SetBacklight(body),
        "battery-limit" => SetBattery(body),
        "gpu-power" => SetGpuPower(body),
        "gpu-offsets" => SetGpuOffsets(body),
        "gpu-thermal" => SetGpuThermal(body),
        "preset-apply" => ApplyPreset(Str(body, "key")),
        "preset-upsert" => UpsertPreset(body),
        "preset-remove" => RemovePreset(Str(body, "key")),
        "settings" => UpdateSettings(body),
        "osd" => PresentOsd(body),
        "window" => WindowAction(Str(body, "action")),
        "restore" => Restore(),
        _ => throw new ArgumentException($"未知操作: {action}"),
    };

    public object BuildTelemetry()
    {
        var s = Session.Monitor.Current;
        return Telemetry(s);
    }

    public object BuildLive()
    {
        var s = Session.Monitor.Current;
        return new
        {
            telemetry = Telemetry(s),
            control = QuickControls(),
        };
    }

    public object BuildState()
    {
        var s = Session.Monitor.Current;
        return new
        {
            telemetry = Telemetry(s),
            control = QuickControls(),
            capabilities = BuildCapabilities(),
            presets = BuildPresets(),
            settings = BuildSettings(),
        };
    }

    public object BuildCapabilities()
    {
        lock (_capGate)
        {
            if (_capabilities is not null)
            {
                return _capabilities;
            }
        }

        var session = Session;
        var flags = session.Flags;

        var version = typeof(ApiControl).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

        object capabilities;
        try
        {
            capabilities = new
            {
                version,
                available = session.IsAvailable,
                transport = session.Ec.Kind.ToString(),
                cpu = session.CpuName,
                identity = new
                {
                    baseBoardManufacturer = session.Identity.BaseBoardManufacturer,
                    baseBoardProduct = session.Identity.BaseBoardProduct,
                    systemManufacturer = session.Identity.SystemManufacturer,
                    systemProductName = session.Identity.SystemProductName,
                    biosVersion = session.Identity.BiosVersion,
                    biosReleaseDate = session.Identity.BiosReleaseDate,
                },
                support = flags is null ? null : new
                {
                    fanBoost = flags.FanBoost,
                    lightbar = flags.Lightbar,
                    winKeyLock = flags.WinKeyLock,
                    fnLock = flags.FnLock,
                    batteryChargeLimit = flags.BatteryChargeLimit,
                    rgbKeyboard = flags.RgbKeyboard,
                    waterCooler = flags.WaterCooler,
                },
                nvapi = NvApi.IsAvailable,
                nvapiThermal = NvApi.SupportsThermalLimit,
                gpuTelemetryNvml = session.Monitor.GpuUsesNvml,
                ramFanTable = IsRamFanTableSupported(session),
            };
        }
        catch (Exception ex)
        {
            Log.Warn($"api capabilities failed: {ex.Message}");
            capabilities = new { version, available = false, error = ex.Message };
        }

        lock (_capGate)
        {
            _capabilities = capabilities;
        }

        return capabilities;
    }

    private bool IsRamFanTableSupported(HardwareSession session)
    {
        lock (_capGate)
        {
            if (_ramFanTableSupported is bool cached)
            {
                return cached;
            }
        }

        bool result;
        try
        {
            result = session.FanCurve.IsRamFanTableSupported();
        }
        catch
        {
            result = false;
        }

        lock (_capGate)
        {
            _ramFanTableSupported = result;
        }

        return result;
    }

    private static object Telemetry(LiveSnapshot s) => new
    {
        timestamp = s.Timestamp,
        mode = ModeKey(s.Mode),
        modeName = QKeyModeController.Name(s.Mode),
        rawModeByte = s.RawModeByte,
        fanBoost = s.FanBoost,
        fanBoostClamp = s.FanBoostClamp,
        customMode = s.CustomMode,
        statusByte = s.StatusByte,
        triggerByte = s.TriggerByte,
        apOemByte = s.ApOemByte,
        cpuFanRpm = s.CpuFanRpm,
        gpuFanRpm = s.GpuFanRpm,
        acOnline = s.AcOnline,
        charging = s.Charging,
        batteryPercent = s.BatteryPercent,
        cpu = new
        {
            usagePercent = s.CpuUsagePercent,
            usageSmoothed = s.CpuUsageSmoothed,
            currentMhz = s.CpuCurrentMhz,
            maxMhz = s.CpuMaxMhz,
            powerWatts = s.CpuPowerWatts,
            celsius = s.CpuCelsius,
            thermalZone = s.ThermalZone,
        },
        gpu = s.Gpu is { } g ? new
        {
            name = g.Name,
            driverVersion = g.DriverVersion,
            temperatureC = g.TemperatureC,
            utilizationPercent = g.UtilizationPercent,
            memoryTotalMb = g.MemoryTotalMb,
            memoryUsedMb = g.MemoryUsedMb,
            powerWatts = g.PowerWatts,
            powerLimitWatts = g.PowerLimitWatts,
            powerDefaultWatts = g.PowerDefaultWatts,
            powerMaxWatts = g.PowerMaxWatts,
            coreClockMhz = g.CoreClockMhz,
            memClockMhz = g.MemClockMhz,
        } : null,
        battery = new
        {
            protectionMode = s.BatteryProtectionMode,
            limitUp = s.BatteryLimitUp,
            limitDown = s.BatteryLimitDown,
        },
        platformRealId = s.PlatformRealId,
        acRecovery = s.AcRecovery,
        cameraCutoff = s.CameraCutoff,
        supportByte1 = s.SupportByte1,
        supportByte2 = s.SupportByte2,
        supportByte6 = s.SupportByte6,
    };

    public object QuickControls()
    {
        var session = Session;
        var s = session.Monitor.Current;

        bool? turbo = null;
        try
        {
            turbo = session.CpuFrequency.GetTurboBoost();
        }
        catch
        {
        }

        var touchpad = session.Touchpad.Read();
        var backlight = session.Backlight.Read();
        var gpuPower = session.GpuPower.Read();
        GpuClockOffsets? offsets = null;
        try
        {
            offsets = NvApi.ReadClockOffsets();
        }
        catch
        {
        }

        var (r255, g255, b255) = backlight.ToRgb255();

        return new
        {
            mode = ModeKey(session.QKey.CurrentMode),
            modeName = QKeyModeController.Name(session.QKey.CurrentMode),
            activePreset = session.ModeState.ActivePresetKey,
            fanBoost = s.FanBoost,
            turbo,
            touchpad = touchpad.IsEnabled,
            touchpadDescription = touchpad.Description,
            backlight = new
            {
                enabled = backlight.Enabled,
                level = backlight.Level,
                red = r255,
                green = g255,
                blue = b255,
                raw = backlight.Raw,
                singleColorMode = backlight.SingleColorMode,
            },
            battery = new
            {
                limitUp = s.BatteryLimitUp,
                limitDown = s.BatteryLimitDown,
                protectionMode = s.BatteryProtectionMode,
                modeDescription = BatteryModeDescription(s.BatteryProtectionMode),
                chargePercent = s.BatteryPercent,
                charging = s.Charging,
                acOnline = s.AcOnline,
            },
            gpuPower = new
            {
                enabled = gpuPower.DbEnabled,
                watts = gpuPower.DbWatts,
                handshakeOk = gpuPower.HandshakeOk,
                tgpOffset = gpuPower.TgpOffset,
            },
            gpuOffsets = offsets is null ? null : new
            {
                coreMhz = offsets.CoreMhz,
                memoryMhz = offsets.MemoryMhz,
            },
        };
    }

    private static string BatteryModeDescription(byte protectionMode)
    {
        var clean = (byte)(protectionMode & ~0x08);
        return clean switch
        {
            0x01 => "长效 100%",
            0x11 => "日常 80%",
            0x21 => "长寿 60%",
            _ => $"其他 0x{clean:X2}",
        };
    }

    private static object[] BuildPresets()
    {
        return PowerPresets.LoadAll().Select(p => (object)new
        {
            key = p.Key,
            name = p.Name,
            description = p.Description,
            pl1 = p.Pl1,
            pl2 = p.Pl2,
            pl4 = p.Pl4,
            tcc = p.Tcc,
            gpuDbWatts = p.GpuDbWatts,
            gpuDbEnabled = p.GpuDbEnabled,
            gpuCoreOffsetMhz = p.GpuCoreOffsetMhz,
            gpuMemoryOffsetMhz = p.GpuMemoryOffsetMhz,
            turboBoost = p.TurboBoost,
            maxProcessorPercent = p.MaxProcessorPercent,
            fanBoost = p.FanBoost,
            isBuiltin = p.IsBuiltin,
        }).ToArray();
    }

    private static object BuildSettings()
    {
        var s = App.Settings;
        return new
        {
            backdrop = s.Backdrop,
            showTrayIcon = s.ShowTrayIcon,
            closeToTray = s.CloseToTray,
            startMinimized = s.StartMinimized,
            miniPanelAutoHideMs = s.MiniPanelAutoHideMs,
            showOsd = s.ShowOsd,
            lastPage = s.LastPage,
            miniShowTelemetry = s.MiniShowTelemetry,
            miniShowBacklight = s.MiniShowBacklight,
            miniShowFanBoost = s.MiniShowFanBoost,
            miniShowTurbo = s.MiniShowTurbo,
            lastPreset = s.LastPreset,
            backlightConfigured = s.BacklightConfigured,
            backlightEnabled = s.BacklightEnabled,
            backlightLevel = s.BacklightLevel,
            backlightRed = s.BacklightRed,
            backlightGreen = s.BacklightGreen,
            backlightBlue = s.BacklightBlue,
            api = new
            {
                enabled = s.ApiEnabled,
                port = s.ApiPort,
            },
        };
    }

    private bool ReadFanBoost()
    {
        try
        {
            return (Session.Ec.Read(EcRegisters.FanBoostClamp) & EcMasks.FanBoostClampBit) != 0;
        }
        catch
        {
            return false;
        }
    }

    private static ApiResult SetMode(string? mode)
    {
        var parsed = ParseMode(mode) ?? throw new ArgumentException($"无效模式: {mode}");
        var result = Session.Orchestrator.ApplyMode(parsed);

        return ApiResult.Ok(new
        {
            mode = ModeKey(parsed),
            modeName = QKeyModeController.Name(parsed),
            ok = result.EcOk && result.TurboOk,
            ecOk = result.EcOk,
            turboOk = result.TurboOk,
            detail = result.Detail,
        });
    }

    private ApiResult SetFanBoost(bool enabled)
    {
        if (ReadFanBoost() != enabled)
        {
            Session.Ec.ModifyMask(EcRegisters.FanBoostClamp, EcMasks.FanBoostClampBit, enabled);
        }

        var actual = ReadFanBoost();
        MainWindow.Dispatch(() => App.Main?.OnApiFanBoostChanged(actual));

        return ApiResult.Ok(new { enabled = actual, ok = actual == enabled });
    }

    private static ApiResult SetTurbo(bool enabled)
    {
        Session.CpuFrequency.SetTurboBoost(enabled);
        var actual = Session.CpuFrequency.GetTurboBoost() ?? enabled;
        Session.NotifyTurboChanged(actual);
        MainWindow.Dispatch(() => App.EnsureOsd().PresentTurboBoost(actual));

        return ApiResult.Ok(new { enabled = actual, ok = actual == enabled });
    }

    private static ApiResult SetTouchpad(bool enabled)
    {
        Session.Touchpad.SetEnabled(enabled);
        var actual = Session.Touchpad.Read().IsEnabled;
        Session.NotifyTouchpadChanged(actual);
        MainWindow.Dispatch(() => App.EnsureOsd().PresentTouchpad(actual));

        return ApiResult.Ok(new { enabled = actual, ok = actual == enabled });
    }

    private static ApiResult SetBacklight(JsonElement body)
    {
        var enabled = Bool(body, "enabled") ?? true;
        var level = Int(body, "level") ?? 0;
        var r = (byte)Math.Clamp(Int(body, "red") ?? 255, 0, 255);
        var g = (byte)Math.Clamp(Int(body, "green") ?? 255, 0, 255);
        var b = (byte)Math.Clamp(Int(body, "blue") ?? 255, 0, 255);

        level = Math.Clamp(level, 0, 4);
        if (enabled && level == 0)
        {
            level = 1;
        }

        var on = enabled && level > 0;
        Session.Backlight.Apply(on, level, r, g, b);

        var settings = App.Settings;
        settings.BacklightConfigured = true;
        settings.BacklightEnabled = on;
        settings.BacklightLevel = on ? level : 0;
        settings.BacklightRed = r;
        settings.BacklightGreen = g;
        settings.BacklightBlue = b;
        App.SaveSettings();

        var state = Session.Backlight.Read();
        MainWindow.Dispatch(() => App.Main?.RefreshFlyoutContent());

        return ApiResult.Ok(new
        {
            enabled = state.Enabled,
            level = state.Level,
            red = r,
            green = g,
            blue = b,
        });
    }

    private static ApiResult SetBattery(JsonElement body)
    {
        if (Bool(body, "restore") == true)
        {
            var restored = Session.Battery.RestoreFullCharge();
            return ApiResult.Ok(new { ok = restored, limit = 100, restored = true });
        }

        var limit = Int(body, "limit") ?? throw new ArgumentException("缺少 limit");
        if (limit is not (60 or 80 or 100))
        {
            throw new ArgumentException("limit 仅支持 60 / 80 / 100");
        }

        var useOverride = Bool(body, "platformOverride") ?? true;
        var ok = Session.Battery.SetLimit((byte)limit, useOverride);

        return ApiResult.Ok(new { ok, limit, limitEnforced = Session.Battery.Read().LimitEnforced });
    }

    private static ApiResult SetGpuPower(JsonElement body)
    {
        var enabled = Bool(body, "enabled") ?? true;
        if (!enabled)
        {
            var disabled = Session.GpuPower.Disable();
            return ApiResult.Ok(new { enabled = disabled.DbEnabled, watts = disabled.DbWatts, handshakeOk = disabled.HandshakeOk });
        }

        var watts = Int(body, "watts") ?? throw new ArgumentException("缺少 watts");
        if (watts is < GpuPowerController.MinDbWatts or > GpuPowerController.MaxDbWatts)
        {
            throw new ArgumentException($"watts 必须在 {GpuPowerController.MinDbWatts}-{GpuPowerController.MaxDbWatts} 之间");
        }

        var state = Session.GpuPower.Apply((byte)watts, true);
        return ApiResult.Ok(new { enabled = state.DbEnabled, watts = state.DbWatts, handshakeOk = state.HandshakeOk });
    }

    private static ApiResult SetGpuOffsets(JsonElement body)
    {
        if (!NvApi.SupportsClockOffsets)
        {
            throw new NotSupportedException("当前环境不支持 GPU 超频（NVAPI 不可用）");
        }

        var core = Int(body, "coreMhz") ?? 0;
        var mem = Int(body, "memoryMhz") ?? 0;
        var ok = core == 0 && mem == 0
            ? NvApi.ResetClockOffsets()
            : NvApi.SetClockOffsets(core, mem);

        return ApiResult.Ok(new { ok, coreMhz = core, memoryMhz = mem });
    }

    private static ApiResult SetGpuThermal(JsonElement body)
    {
        if (!NvApi.SupportsThermalLimit)
        {
            throw new NotSupportedException("当前环境不支持 GPU 温度墙（NVAPI 不可用）");
        }

        var celsius = Int(body, "celsius") ?? throw new ArgumentException("缺少 celsius");
        if (celsius is < 65 or > 95)
        {
            throw new ArgumentException("celsius 必须在 65-95 之间");
        }

        var ok = NvApi.SetThermalLimit(celsius);
        return ApiResult.Ok(new { ok, celsius });
    }

    private static ApiResult ApplyPreset(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("缺少 key");
        }

        var preset = PowerPresets.Find(key);
        if (preset is null)
        {
            return ApiResult.Error(404, $"预设不存在: {key}");
        }

        Session.Orchestrator.SelectPreset(preset.Key);
        var result = Session.Orchestrator.ApplyPreset(preset);

        if (Session.QKey.CurrentMode == PowerMode.Custom)
        {
            Session.Orchestrator.ApplyMode(PowerMode.Custom);
        }

        MainWindow.Dispatch(() => App.Main?.OnApiPresetsChanged());

        return ApiResult.Ok(new
        {
            presetKey = result.PresetKey,
            ok = !result.AnyFailure,
            cpuOk = result.CpuOk,
            gpuDbOk = result.GpuDbOk,
            gpuOffsetOk = result.GpuOffsetOk,
            turboOk = result.TurboOk,
            detail = result.Detail,
        });
    }

    private static ApiResult UpsertPreset(JsonElement body)
    {
        var preset = JsonSerializer.Deserialize<PowerPreset>(body.GetRawText(), Json)
            ?? throw new ArgumentException("预设 JSON 无效");

        PowerPresets.AddOrUpdate(preset);
        MainWindow.Dispatch(() => App.Main?.OnApiPresetsChanged());

        return ApiResult.Ok(new { ok = true, key = preset.Key });
    }

    private static ApiResult RemovePreset(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("缺少 key");
        }

        var removed = PowerPresets.Remove(key);
        MainWindow.Dispatch(() => App.Main?.OnApiPresetsChanged());

        return removed
            ? ApiResult.Ok(new { ok = true, key })
            : ApiResult.Error(404, $"预设不存在或不可删除: {key}");
    }

    private static ApiResult UpdateSettings(JsonElement body)
    {
        var s = App.Settings;
        var restartRequired = false;

        if (Str(body, "backdrop") is { } backdrop) s.Backdrop = backdrop;
        if (Bool(body, "showTrayIcon") is { } tray) s.ShowTrayIcon = tray;
        if (Bool(body, "closeToTray") is { } closeToTray) s.CloseToTray = closeToTray;
        if (Bool(body, "startMinimized") is { } startMin) s.StartMinimized = startMin;
        if (Int(body, "miniPanelAutoHideMs") is { } autoHide) s.MiniPanelAutoHideMs = Math.Clamp(autoHide, 0, 600_000);
        if (Bool(body, "showOsd") is { } osd) s.ShowOsd = osd;
        if (Bool(body, "miniShowTelemetry") is { } m1) s.MiniShowTelemetry = m1;
        if (Bool(body, "miniShowBacklight") is { } m2) s.MiniShowBacklight = m2;
        if (Bool(body, "miniShowFanBoost") is { } m3) s.MiniShowFanBoost = m3;
        if (Bool(body, "miniShowTurbo") is { } m4) s.MiniShowTurbo = m4;
        if (Int(body, "memorySaverAfterMinutes") is { } memorySaver)
        {
            s.MemorySaverAfterMinutes = Math.Clamp(memorySaver, 0, 720);
        }

        if (Bool(body, "apiEnabled") is { } apiEnabled)
        {
            s.ApiEnabled = apiEnabled;
            restartRequired = true;
        }

        if (Int(body, "apiPort") is { } port and > 0 and < 65536)
        {
            s.ApiPort = port;
            restartRequired = true;
        }

        App.SaveSettings();
        MainWindow.Dispatch(() =>
        {
            App.Main?.ApplyExternalSettings();
            App.Main?.ApplyMemorySaverSetting();
        });

        return ApiResult.Ok(new { ok = true, restartRequired, settings = BuildSettings() });
    }

    private static ApiResult PresentOsd(JsonElement body)
    {
        var text = Str(body, "text");
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("缺少 text");
        }

        var glyph = Str(body, "glyph") ?? "\uE946";
        MainWindow.Dispatch(() => App.EnsureOsd().PresentText(glyph, text));

        return ApiResult.Ok(new { ok = true, text });
    }

    private static ApiResult WindowAction(string? action)
    {
        switch (action)
        {
            case "open":
                MainWindow.Dispatch(() => App.Main?.ShowAndActivate());
                break;
            case "hide":
                MainWindow.Dispatch(() => App.Main?.HideToTray());
                break;
            case "settings":
                MainWindow.Dispatch(() => App.Main?.OpenSettings());
                break;
            case "togglePanel":
                MainWindow.Dispatch(() => App.Main?.ToggleFlyout());
                break;
            case "showPanel":
                MainWindow.Dispatch(() => App.Main?.ShowMiniPanel());
                break;
            case "hidePanel":
                MainWindow.Dispatch(() => App.Main?.HideMiniPanel());
                break;
            default:
                throw new ArgumentException($"未知窗口动作: {action}");
        }

        return ApiResult.Ok(new { ok = true, action });
    }

    private static ApiResult Restore()
    {
        MainWindow.Dispatch(() => App.Main?.RestoreHardware());
        return ApiResult.Ok(new { ok = true });
    }

    public static string ModeKey(PowerMode mode) => mode switch
    {
        PowerMode.Office => "office",
        PowerMode.Balance => "balance",
        PowerMode.Turbo => "turbo",
        PowerMode.Custom => "custom",
        _ => "balance",
    };

    public static PowerMode? ParseMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "1" or "office" => PowerMode.Office,
        "2" or "balance" => PowerMode.Balance,
        "3" or "turbo" => PowerMode.Turbo,
        "4" or "custom" => PowerMode.Custom,
        _ => null,
    };

    public static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    public static bool? Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : null;

    public static int? Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)
            ? i
            : null;
}
