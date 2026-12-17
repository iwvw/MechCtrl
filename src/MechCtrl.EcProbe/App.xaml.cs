using MechCtrl.EcProbe.Services;
using MechCtrl.EcProbe.Services.Api;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using System.Security.Cryptography;

namespace MechCtrl.EcProbe;

public partial class App : Application
{
    public static new App Current => (App)Application.Current!;

    public static UiSettings Settings { get; private set; } = new();

    public static IStartupService Startup { get; } = new StartupService();

    public static MainWindow? Main { get; private set; }

    internal static LocalApiServer? Api { get; private set; }

    public static UpdateCoordinator? Updates { get; private set; }

    private static Osd.OsdWindow? _osd;

    public static Osd.OsdWindow? Osd => _osd;

    public static Osd.OsdWindow EnsureOsd() => _osd ??= new Osd.OsdWindow();

    public static bool IsDark => SystemTheme.IsDark;

    public App() : this(false)
    {
    }

    public App(bool startMinimized)
    {
        InitializeComponent();

        _ = Task.Run(() => HardwareSession.Current);

        UnhandledException += (_, e) =>
        {
            e.Handled = true;
            Log.Error(e.Exception, "unhandled xaml exception");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            Log.Error(e.Exception, "unobserved task exception");
        };

        try
        {
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }
        catch (Exception ex)
        {
            Log.Warn($"power event subscribe failed: {ex.Message}");
        }

        Settings = SettingsStore.Load();
        WorkingSetTrimmer.ConfigureResponsiveness();

        _ = Task.Run(RepairStartupTask);

        SystemTheme.Start();

        try
        {
            Main = new MainWindow(startMinimized);

            if (!startMinimized)
            {
                Main.Activate();
            }

            SingleInstance.Listen(() => UiQueue.TryEnqueue(() =>
            {
                try
                {
                    Main?.ShowAndActivate();
                }
                catch (Exception ex)
                {
                    Log.Warn($"single instance show failed: {ex.Message}");
                }
            }));

            SystemTheme.Changed += () =>
            {
                Main?.ApplyTheme();
                Osd?.ApplyTheme();
            };

            HardwareSession.Current.Start();

            StartApiServer();
            StartUpdates();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "startup failed");
            throw;
        }
    }

    public DispatcherQueue UiQueue { get; } = DispatcherQueue.GetForCurrentThread();

    public static DispatcherQueue? Ui => Current.UiQueue;

    public static void SaveSettings() => SettingsStore.Save(Settings);

    private static void StartApiServer()
    {
        try
        {
            if (!Settings.ApiEnabled)
            {
                Log.Info("api disabled by settings");
                return;
            }

            if (string.IsNullOrWhiteSpace(Settings.ApiToken))
            {
                Settings.ApiToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                SaveSettings();
            }

            var port = Settings.ApiPort is > 0 and < 65536 ? Settings.ApiPort : 8637;
            var server = new LocalApiServer(port, Settings.ApiToken);
            server.Start();

            if (server.IsRunning)
            {
                Api = server;
                Log.Info($"api listening http://127.0.0.1:{port}/ (token 见设置页)");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"api start failed: {ex.Message}");
        }
    }

    public static void RestartApi()
    {
        StopApi();

        if (Settings.ApiEnabled)
        {
            StartApiServer();
            StartUpdates();
        }
    }

    public static string RegenerateApiToken()
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        Settings.ApiToken = token;
        SaveSettings();
        RestartApi();
        return token;
    }

    public static void StopApi()
    {
        try
        {
            Updates?.Dispose();
        }
        catch
        {
        }
        Updates = null;

        try
        {
            Api?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"api stop failed: {ex.Message}");
        }

        Api = null;
    }

    private static void StartUpdates()
    {
        var updates = new UpdateCoordinator();
        updates.StateChanged += state => Main?.ApplyUpdateState(state);
        updates.UpdateAvailable += (info, notify) => Main?.NotifyUpdateAvailable(info, notify);
        updates.UpdateReadyToInstall += (info, notify) => Main?.NotifyUpdateReadyToInstall(info, notify);
        Updates = updates;
        updates.Start();
    }

    private static void RepairStartupTask()
    {
        try
        {
            if (Startup.RepairIfNeeded())
            {
                Log.Info("startup task repaired");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"startup task repair failed: {ex.Message}");
        }
    }

    public static void ApplyBackdrop(string style)
    {
        Settings.Backdrop = style;
        SaveSettings();
        Main?.ApplyBackdrop(style);
    }

    private static void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        Log.Info($"system power mode changed: {e.Mode}");

        if (e.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            Main?.OnSystemPowerResume();
        }
    }

    private static void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Log.Info("display settings changed");
        Main?.OnDisplaySettingsChanged();
    }
}
