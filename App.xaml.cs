using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace AudioSwitch;

public partial class App : Application
{
    private const string MutexName = @"Local\AudioSwitch_SingleInstance_Mutex_v1";
    private const string ActivateEventName = @"Local\AudioSwitch_Activate_Event_v1";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private ManualResetEventSlim? _stopListener;
    private Thread? _activationThread;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Отключаем D3D9/GPU-буферы WPF ради минимального потребления ОЗУ на Windows 10/11
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        base.OnStartup(e);

        bool isElevatedRestart = e.Args.Contains("--elevated-op", StringComparer.Ordinal);
        bool startInTray = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase);

        _instanceMutex = new Mutex(false, MutexName);
        bool acquired;
        try
        {
            acquired = _instanceMutex.WaitOne(isElevatedRestart ? TimeSpan.FromSeconds(3) : TimeSpan.Zero, false);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        if (!acquired)
        {
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ActivateEventName);
                existingEvent.Set();
            }
            catch { }

            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown();
            return;
        }

        var settings = SettingsStore.Load();
        Loc.Instance.SetLanguage(settings.Language);
        ThemeManager.Initialize(settings.Theme);

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _stopListener = new ManualResetEventSlim(false);
        _activationThread = new Thread(ListenForActivation)
        {
            IsBackground = true,
            Name = "SingleInstanceListener"
        };
        _activationThread.Start();

        _mainWindow = new MainWindow(settings);
        MainWindow = _mainWindow;
        _mainWindow.InitializeRuntime();

        if (!startInTray)
            _mainWindow.ShowMainWindow();
        else
            _mainWindow.ScheduleIdleMemoryTrim();
    }

    private void ListenForActivation()
    {
        if (_activateEvent == null || _stopListener == null) return;
        WaitHandle[] handles = { _activateEvent, _stopListener.WaitHandle };

        while (true)
        {
            int idx = WaitHandle.WaitAny(handles);
            if (idx != 0) break;

            Dispatcher.BeginInvoke(() => _mainWindow?.ShowMainWindow());
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _stopListener?.Set(); } catch { }
        try { _activationThread?.Join(300); } catch { }
        try { _activateEvent?.Dispose(); } catch { }
        try { _stopListener?.Dispose(); } catch { }

        ThemeManager.Shutdown();

        if (_instanceMutex != null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }

        base.OnExit(e);
    }
}