using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using StormConnect.Desktop.Services;
using StormConnect.Desktop.Views;

namespace StormConnect.Desktop;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "Local\\STORM_CONNECT_SingleInstanceMutex";
    private const string SingleInstanceWakeEventName = "Local\\STORM_CONNECT_WakeEvent";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _wakeEvent;
    private CancellationTokenSource? _wakeCts;

    public static SettingsStore Settings { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Law 68: Single-Instance guard + wake existing running instance from tray/minimized state
        bool createdNew;
        try
        {
            _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out createdNew);
        }
        catch
        {
            createdNew = true;
        }

        if (!createdNew)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(SingleInstanceWakeEventName);
                ev.Set();
            }
            catch { }
            Shutdown(0);
            return;
        }

        base.OnStartup(e);

        try { SetCurrentProcessExplicitAppUserModelID("STORM.CONNECT"); } catch { }

        Settings = new SettingsStore();
        LocalizationService.SetLanguage(Settings.Current.Language);
        ThemeService.Apply(Settings.Current.Theme, Settings.Current.Accent, Settings.Current.FontFamily, Settings.Current.ReducedMotion);

        var mainWin = new MainWindow();
        MainWindow = mainWin;
        StartWakeListener(mainWin);

        if (!e.Args.Contains("--minimized") && !Settings.Current.StartMinimizedToTray)
        {
            mainWin.Show();
        }
    }

    private void StartWakeListener(MainWindow mainWin)
    {
        try
        {
            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstanceWakeEventName);
            _wakeCts = new CancellationTokenSource();
            var ct = _wakeCts.Token;
            var handles = new WaitHandle[] { _wakeEvent, ct.WaitHandle };
            _ = Task.Run(() =>
            {
                while (!ct.IsCancellationRequested)
                {
                    int idx = WaitHandle.WaitAny(handles);
                    if (idx != 0 || ct.IsCancellationRequested) break;
                    Dispatcher.BeginInvoke(() => mainWin.RestoreFromTrayOrBackground());
                }
            }, ct);
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _wakeCts?.Cancel(); } catch { }
        try { _wakeCts?.Dispose(); } catch { }
        try { _wakeEvent?.Dispose(); } catch { }
        try { _instanceMutex?.ReleaseMutex(); } catch { }
        try { _instanceMutex?.Dispose(); } catch { }
        base.OnExit(e);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string AppID);
}
