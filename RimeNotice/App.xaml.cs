using System;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using RimeNotice.Services;
using RimeNotice.Windows;

namespace RimeNotice;

public partial class App : Application
{
    public static App Instance => (App)Current;
    public MainWindow? Main { get; private set; }
    private NativeTrayIcon? _tray;
    private TrayMenuWindow? _menu;
    private AppInstance? _instance;
    private Microsoft.UI.Dispatching.DispatcherQueue? _ui;
    private bool _exiting, _mainInitializing, _pendingShowMain;
    private string? _pendingShowSection;
    private System.Threading.Mutex? _updateMutex;
    private bool _ownsUpdateMutex;
    public ElementTheme CurrentTheme()
    {
        if (Main is not null) return Main.Theme;
        return SettingsStore.Shared.Current.Theme switch
        {
            1 => ElementTheme.Light,
            2 => ElementTheme.Dark,
            _ => Application.Current.RequestedTheme == ApplicationTheme.Dark ? ElementTheme.Dark : ElementTheme.Light
        };
    }
    private MainWindow EnsureMainWindow()
    {
        if (Main is not null) return Main;
        StartupDiagnostics.Write("window.create.begin");
        Main = new MainWindow();
        Main.AppWindow.Closing += (_, e) =>
        {
            if (!_exiting && _tray is not null) { e.Cancel = true; Main.AppWindow.Hide(); }
        };
        Main.Closed += (_, _) => { if (!_exiting) ExitApplication(); };
        StartupDiagnostics.Write("window.create.ready");
        return Main;
    }
    public App()
    {
        StartupDiagnostics.Write("app.construct");
        UnhandledException += (_, e) => { StartupDiagnostics.Write("fatal.ui", e.Exception); CrashLog.Write("UI", e.Exception); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write("AppDomain", e.ExceptionObject as Exception);
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => { CrashLog.Write("Task", e.Exception); e.SetObserved(); };
        try { StartupDiagnostics.Write("xaml.initialize.begin"); InitializeComponent(); StartupDiagnostics.Write("xaml.initialize.ready"); }
        catch (Exception ex) { StartupDiagnostics.Write("fatal.xaml.initialize", ex); throw; }
    }
    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try { await LaunchAsync(); }
        catch (Exception ex) { StartupDiagnostics.Write("fatal.launch", ex); throw; }
    }
    private async System.Threading.Tasks.Task LaunchAsync()
    {
        StartupDiagnostics.Write("launch.begin");
        try { var package = global::Windows.ApplicationModel.Package.Current; StartupDiagnostics.Write("package.context", detail: $"identity={package.Id.FullName}; signature={package.SignatureKind}"); }
        catch (InvalidOperationException) { StartupDiagnostics.Write("package.context", detail: "unpackaged"); }
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        bool settings = Array.Exists(Environment.GetCommandLineArgs(), a => a == "--settings");
        StartupDiagnostics.Write("instance.register.begin");
        _instance = AppInstance.FindOrRegisterForKey("RimeNotice.Main");
        if (!_instance.IsCurrent)
        {
            await _instance.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            StartupDiagnostics.Write("instance.redirected.exit");
            Exit(); return;
        }
        _updateMutex=new System.Threading.Mutex(false,@"Local\RimeNotice.SingleInstance");
        try{_ownsUpdateMutex=_updateMutex.WaitOne(0);}catch(System.Threading.AbandonedMutexException){_ownsUpdateMutex=true;}
        if(!_ownsUpdateMutex){StartupDiagnostics.Write("instance.mutex.busy.exit");_updateMutex.Dispose();_updateMutex=null;Exit();return;}
        StartupDiagnostics.Write("settings.load.begin");
        var settingsStore=SettingsStore.Shared;
        bool freshInstall=settingsStore.IsFreshInstall;
        // Persist the first-run boundary before attempting any system startup registration.
        if(freshInstall){try{settingsStore.Save(settingsStore.Current);MainWindow.MarkInitialHighlights();}catch(Exception ex){CrashLog.Write("首次设置保存",ex);freshInstall=false;}}
        StartupDiagnostics.Write("settings.load.ready");
        _ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        _instance.Activated += (_, activationArgs) =>
        {
            if (activationArgs.Data is global::Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch && Array.Exists(launch.Arguments.Split(' '), a => a == "--settings"))
                _ui?.TryEnqueue(() => ShowMain());
        };
        try
        {
            StartupDiagnostics.Write("tray.create.begin");
            _tray = new NativeTrayIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "icon.ico"));
            StartupDiagnostics.Write("tray.create.ready");
            _tray.OpenRequested += () => _ui?.TryEnqueue(() => ShowMain());
            _tray.MenuRequested += location => _ui?.TryEnqueue(() =>
            {
                _menu ??= new TrayMenuWindow(() => ShowMain("settings"), ExitApplication);
                _menu.ShowAt(location, CurrentTheme());
            });
        }
        catch (Exception ex) { StartupDiagnostics.Write("tray.create.failed", ex); QQNotificationListener.Shared.ReportPresentationError(ex); }

        _mainInitializing = true;
        if (_ui is null || !_ui.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () => InitializeMainAndListener(settings, freshInstall)))
        {
            InitializeMainAndListener(settings, freshInstall);
        }
    }
    private void InitializeMainAndListener(bool settings, bool freshInstall)
    {
        if (_exiting) return;
        StartupDiagnostics.Write("tray.interactive.ready");
        var main = EnsureMainWindow();
        _mainInitializing = false;
        if (MainWindow.Notices is null)
        {
            MainWindow.Notices = new NoticePresenter(CurrentTheme);
            QQNotificationListener.Shared.MessageReceived += MainWindow.Notices.Enqueue;
        }
        _ = StartupService.InitializeForNewUserAsync(freshInstall);
        // Listening must not depend on a visible settings window or its Loaded event,
        // but starts after the persistent hidden MainWindow is created.
        _ = QQNotificationListener.Shared.StartAsync(requestPermission: false);
        StartupDiagnostics.Write("listener.start.requested");
        bool showNow = _tray is null || settings || _pendingShowMain;
        string? targetSection = _pendingShowSection;
        _pendingShowMain = false;
        _pendingShowSection = null;
        if (showNow)
        {
            if (targetSection is not null) ShowMain(targetSection);
            else main.Activate();
        }
        else main.AppWindow.Hide();
        StartupDiagnostics.Write("launch.ready", detail: showNow ? "settings-visible" : "tray-only");
    }
    private static bool IsStartup(AppActivationArguments activation) =>
        activation.Kind == ExtendedActivationKind.StartupTask || activation.Data is global::Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch && Array.Exists(launch.Arguments.Split(' '), a => a == "--startup");
    public void ShowMain(string? section = null)
    {
        if (_exiting) return;
        if (_mainInitializing && Main is null)
        {
            _pendingShowMain = true;
            if (section is not null) _pendingShowSection = section;
            return;
        }
        var win = EnsureMainWindow();
        if (section is not null) win.NavigateTo(section);
        if (win.AppWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized) p.Restore();
        win.AppWindow.Show(); win.Activate();
        StartupDiagnostics.Write("settings.opened");
    }
    public void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        StartupDiagnostics.Write("app.exit.requested");
        QQNotificationListener.Shared.Stop();
        if (MainWindow.Notices is not null)
        {
            QQNotificationListener.Shared.MessageReceived -= MainWindow.Notices.Enqueue;
            MainWindow.Notices.Dispose();
            MainWindow.Notices = null;
        }
        _tray?.Dispose(); _tray = null;
        _menu?.Close(); Main?.Close();
        if(_ownsUpdateMutex){_updateMutex?.ReleaseMutex();_ownsUpdateMutex=false;}_updateMutex?.Dispose();_updateMutex=null;Exit();
    }
}
