using System.Windows;

namespace Yiye;

public partial class App : Application
{
    private readonly bool _launchWindow;
    public App() : this(launchWindow: true) { }
    public App(bool launchWindow) => _launchWindow = launchWindow;

    // Share activation with existing installations that use the same local library.
    private const string InstanceMutexName = @"Local\QuietShelf.SingleInstance";
    private const string ActivationEventName = @"Local\QuietShelf.Activate";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activationEvent;
    private RegisteredWaitHandle? _activationWait;
    private IDisposable? _mcpDesktop;
    private bool _ownsInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!_launchWindow) return;

        _activationEvent = new EventWaitHandle(
            initialState: false,
            EventResetMode.AutoReset,
            ActivationEventName);
        _instanceMutex = new Mutex(initiallyOwned: false, InstanceMutexName);
        try
        {
            _ownsInstanceMutex = _instanceMutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            _ownsInstanceMutex = true;
        }
        if (!_ownsInstanceMutex)
        {
            _activationEvent.Set();
            Shutdown();
            return;
        }

        _activationWait = ThreadPool.RegisterWaitForSingleObject(
            _activationEvent,
            static (state, timedOut) =>
            {
                if (!timedOut && state is App app)
                {
                    _ = app.Dispatcher.BeginInvoke(app.ActivateCurrentWindow);
                }
            },
            this,
            Timeout.Infinite,
            executeOnlyOnce: false);

        Presentation.WindowPalette.Register();
        var database = new Yiye.Data.Database();
        MainWindow = new MainWindow(new Yiye.Operations.LibraryApplication(database));
        _mcpDesktop = new Yiye.Data.McpAccess(database.DatabasePath).RegisterDesktop();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mcpDesktop?.Dispose();
        _activationWait?.Unregister(null);
        if (_ownsInstanceMutex)
        {
            _instanceMutex?.ReleaseMutex();
        }
        _instanceMutex?.Dispose();
        _activationEvent?.Dispose();
        base.OnExit(e);
    }

    private void ActivateCurrentWindow()
    {
        var window = Windows.OfType<Window>().FirstOrDefault(candidate => candidate.IsActive)
                     ?? Windows.OfType<Window>().LastOrDefault(candidate => candidate.IsVisible)
                     ?? MainWindow;
        if (window is null)
        {
            return;
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Show();
        window.Activate();
        window.Topmost = true;
        window.Topmost = false;
        window.Focus();
    }
}
