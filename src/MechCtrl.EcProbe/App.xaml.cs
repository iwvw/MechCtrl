using MechCtrl.EcProbe.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace MechCtrl.EcProbe;

public partial class App : Application
{
    public static new App Current => (App)Application.Current!;

    public static UiSettings Settings { get; private set; } = new();

    public static IStartupService Startup { get; } = new StartupService();

    public static MainWindow? Main { get; private set; }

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
