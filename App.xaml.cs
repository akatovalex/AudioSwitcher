using System.Windows;

namespace AudioSwitch;

public partial class App : Application
{
    private const string MutexName = @"Local\AudioSwitch_SingleInstance_Mutex_v1";
    private const string ActivateEventName = @"Local\AudioSwitch_Activate_Event_v1";

    private readonly bool _startRuntime;
    public App() : this(true) { }

    // Layout checks pump the dispatcher without opening audio devices or registering the tray hook.
    internal App(bool startRuntime) => _startRuntime = startRuntime;

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private ManualResetEventSlim? _stopListener;
    private Thread? _activationThread;
    private MainWindow? _mainWindow;
    private CancellationTokenSource? _deviceListener;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!_startRuntime) return;

        if (e.Args.Contains("--elevated-op", StringComparer.Ordinal))
        {
            int result = 1;
            try
            {
                using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                var principal = new System.Security.Principal.WindowsPrincipal(identity);
                if (e.Args.Length == 4 && e.Args[0] == "--elevated-op"
                    && principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)
                    && AudioManager.IsValidEndpointId(e.Args[2]) && e.Args[3] is "0" or "1"
                    && e.Args[1] is "visibility" or "loudness")
                {
                    using var audio = new AudioManager();
                    result = (e.Args[1] == "visibility"
                        ? audio.SetDeviceEnabled(e.Args[2], e.Args[3] == "1")
                        : audio.SetLoudnessEqualization(e.Args[2], e.Args[3] == "1")) == 0 ? 0 : 1;
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
            Shutdown(result);
            return;
        }
        string? outputId = DeviceJumpList.Parse(e.Args);
        if (e.Args.Contains(DeviceJumpList.Switch) && outputId == null) { Shutdown(2); return; }
        bool tray = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        bool restore = e.Args.Contains("--restore", StringComparer.OrdinalIgnoreCase);
        bool requestWindow = e.Args.Contains("--show", StringComparer.OrdinalIgnoreCase);

        _instanceMutex = new Mutex(false, MutexName);
        bool acquired;
        try
        {
            acquired = _instanceMutex.WaitOne(TimeSpan.Zero, false);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        if (!acquired)
        {
            if (outputId != null)
            {
                bool sent = DeviceJumpList.Send(outputId);
                _instanceMutex.Dispose();
                _instanceMutex = null;
                Shutdown(sent ? 0 : 1);
                return;
            }
            // A second login task must not pull the existing instance to the foreground.
            if ((tray || restore) && !requestWindow)
            {
                _instanceMutex.Dispose();
                _instanceMutex = null;
                Shutdown();
                return;
            }
            bool activated = false;
            // The primary instance may own the mutex before creating its event.
            for (int attempt = 0; attempt < 40; attempt++)
            {
                try
                {
                    using var existingEvent = EventWaitHandle.OpenExisting(ActivateEventName);
                    activated = existingEvent.Set();
                    if (activated) break;
                }
                catch (WaitHandleCannotBeOpenedException) { }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); break; }
                Thread.Sleep(50);
            }

            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown(activated ? 0 : 1);
            return;
        }

        var settings = SettingsStore.Load();
        Diagnostics.Log.Configure(settings.LogErrors,settings.DetailedDiagnostics);
        DispatcherUnhandledException+=(_,a)=>Diagnostics.Log.Write("UI dispatcher",a.Exception,fatal:true);
        AppDomain.CurrentDomain.UnhandledException+=(_,a)=>Diagnostics.Log.Write("Process",a.ExceptionObject as Exception,fatal:a.IsTerminating);
        TaskScheduler.UnobservedTaskException+=(_,a)=>Diagnostics.Log.Write("Background task",a.Exception);
        StartupManager.Initialize(settings);
        Loc.Instance.SetLanguage(settings.Language);
        ThemeManager.Initialize(settings.Theme);
        ThemeManager.SetDecorations(settings);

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
        _deviceListener = new CancellationTokenSource();
        _ = DeviceJumpList.ListenAsync(id => {
            if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() => _mainWindow?.SelectJumpOutput(id));
        }, _deviceListener.Token);
        if (outputId != null) _mainWindow.SelectJumpOutput(outputId);

        if (WindowStartup.Show(settings.LastWindowVisible,tray,restore,
                tray && StartupManager.LegacyTrayLogin(),outputId!=null,requestWindow))
            _mainWindow.ShowMainWindow();
        else
            _mainWindow.ScheduleIdleMemoryTrim();
    }

    private void ListenForActivation()
    {
        if (_activateEvent == null || _stopListener == null) return;
        WaitHandle[] handles = { _stopListener.WaitHandle, _activateEvent };

        while (true)
        {
            int idx = WaitHandle.WaitAny(handles);
            if (idx == 0 || Dispatcher.HasShutdownStarted) break;

            Dispatcher.BeginInvoke(() => _mainWindow?.ShowMainWindow());
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel) _mainWindow?.SaveSession(ending:true);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _deviceListener?.Cancel();
        _deviceListener?.Dispose();
        try { _stopListener?.Set(); } catch { }
        if (_activationThread == null || _activationThread.Join(500))
        {
            _activateEvent?.Dispose();
            _stopListener?.Dispose();
        }

        ThemeManager.Shutdown();
        Diagnostics.Log.Close();

        if (_instanceMutex != null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }

        base.OnExit(e);
    }
}