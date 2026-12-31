using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GachaChecklist;

public partial class App : Application
{
    private const string InstanceName = @"Local\GachaChecklist";

    private static readonly TimeSpan RefreshEvery = TimeSpan.FromHours(24);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(15) };
    private Mutex? _mutex;
    private EventWaitHandle? _showSignal;
    private Store _store = null!;
    private Checklist _checklist = null!;
    private TrayIcon? _tray;
    private MainWindow _window = null!;
    private ReminderWindow _reminder = null!;
    private DateTimeOffset _nextAttempt;
    private bool _wasOpenOnPress;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Only one copy runs; starting it again just opens the window of the first.
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Show");
        _mutex = new Mutex(true, InstanceName, out var isFirst);
        if (!isFirst)
        {
            AllowSetForegroundWindow(-1); // Lets the running copy bring its window to the front.
            _showSignal.Set();
            Shutdown();
            return;
        }

        _store = new Store(Store.DefaultFolder);
        _checklist = new Checklist(_store, new GachaListClient());
        Autostart.Apply(_store.Data.StartWithWindows);

        _window = new MainWindow(_checklist);
        _window.ExitRequested += Shutdown;
        _reminder = new ReminderWindow();
        _reminder.OpenRequested += _window.Open;
        _tray = new TrayIcon(_store.Data);
        _tray.Pressed += () => _wasOpenOnPress = _window.IsOpenOrJustClosed;
        _tray.Clicked += () => { if (_wasOpenOnPress) _window.Hide(); else _window.Open(); };
        _tray.OpenRequested += _window.Open;
        _tray.RefreshRequested += () => { _window.Open(); _ = _checklist.RefreshAsync(); };
        _tray.SettingsRequested += _window.OpenSettings;
        _tray.StartupToggled += () => _checklist.StartWithWindows = !_checklist.StartWithWindows;
        _tray.ExitRequested += Shutdown;

        _checklist.Changed += ShowState;
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        ThreadPool.RegisterWaitForSingleObject(
            _showSignal, (_, _) => Dispatcher.BeginInvoke(_window.Open), null, Timeout.Infinite, executeOnlyOnce: false);

        Tick();
        if (!e.Args.Contains(Autostart.TrayArgument))
            _window.Open();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _tray?.Dispose();
        base.OnExit(e);
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            Dispatcher.BeginInvoke(Tick);
    }

    private void Tick()
    {
        var now = DateTimeOffset.Now;
        _checklist.UpdateRows();
        ShowState();
        Remind(now);

        // Also covers sign-in, when the network is often not up yet: it simply tries again later.
        var isStale = _store.Data.LastRefresh is not { } last || now - last >= RefreshEvery;
        if (isStale && now >= _nextAttempt)
        {
            _nextAttempt = now + RetryAfter;
            _ = _checklist.RefreshAsync();
        }
    }

    private void ShowState()
    {
        var now = DateTimeOffset.Now;
        var games = _store.Data.Games;
        _tray!.Update(games.Count(g => !g.IsDone(now)), games.Count);
        _reminder.Update(games, now);
    }

    private void Remind(DateTimeOffset now)
    {
        var due = _store.Data.Games
            .Where(g => g.IsReminderDue(now, _store.Data.Reminders, TimeZoneInfo.Local))
            .ToList();
        if (due.Count == 0)
            return;

        foreach (var game in due)
            game.RemindedAt = now;
        _store.Save();

        _reminder.Remind(due, now);
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
