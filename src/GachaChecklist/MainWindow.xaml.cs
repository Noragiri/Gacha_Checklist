using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GachaChecklist;

/// <summary>The checklist that opens above the tray and hides when it loses focus.</summary>
public partial class MainWindow : Window
{
    private sealed record RegionChoice(RegionInfo Region, string Time, string Note);

    private sealed record LaunchChoice(LaunchOption Option, string Note)
    {
        /// <summary>Where the shortcut is; in the Start menu that is usually a folder named after the launcher.</summary>
        public string Folder
        {
            get
            {
                var folder = Path.GetDirectoryName(Option.Path) ?? "";
                return folder == Environment.GetFolderPath(Environment.SpecialFolder.Programs)
                    || folder == Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms) ? "Start menu"
                    : Path.GetFileName(folder) is { Length: > 0 } name ? name
                    : Option.Path;
            }
        }
    }

    private sealed record ReminderItem(Reminder Reminder)
    {
        public string Text => Reminder.DailyAt is { } time ? $"Every day at {time:HH:mm}"
            : Reminder.HoursBefore == 1 ? "1 hour before reset"
            : $"{Reminder.HoursBefore} hours before reset";
    }

    private readonly Checklist _checklist;
    private DateTime _hiddenAt;
    private GameInfo? _choosing;
    private bool _busy;
    private GameRow? _pressedRow;
    private double _pressedAt;
    private bool _dragging;
    private TrackedGame? _launching;
    private bool _playOncePicked;
    private bool _browsing;

    public MainWindow(Checklist checklist)
    {
        _checklist = checklist;
        InitializeComponent();
        RowList.ItemsSource = checklist.Rows;
        checklist.Changed += UpdateSummary;
        checklist.StatusChanged += UpdateStatus;
        UpdateSummary();
        UpdateStatus();

        Deactivated += (_, _) => { if (!_browsing) Hide(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) _hiddenAt = DateTime.UtcNow; };
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public event Action? ExitRequested;

    /// <summary>Pressing the tray icon takes focus, so the window may have hidden itself an instant earlier.</summary>
    public bool IsOpenOrJustClosed => IsVisible || DateTime.UtcNow - _hiddenAt < TimeSpan.FromMilliseconds(250);

    public void Open()
    {
        if (!IsVisible)
        {
            if (!_busy)
                ShowPage(ListPage);
            _checklist.UpdateRows();
            UpdateSummary();
        }
        var area = SystemParameters.WorkArea;
        Height = Math.Min(560, area.Height - 24);
        Left = area.Right - Width - 12;
        Top = area.Bottom - Height - 12;
        Show();
        Activate();
    }

    public void OpenSettings()
    {
        Open();
        ShowSettings();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowCorners.Round(this);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 hides the window; the tray menu and the settings page are what exit the app.
        e.Cancel = true;
        Hide();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;
        if (ListPage.IsVisible)
            Hide();
        else
            ShowPage(ListPage);
        e.Handled = true;
    }

    private void ShowPage(UIElement page)
    {
        foreach (var p in new UIElement[] { ListPage, AddPage, RegionPage, LaunchPage, SettingsPage })
            p.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateSummary()
    {
        var total = _checklist.Rows.Count;
        var done = _checklist.Rows.Count(r => r.IsDone);
        Summary.Text = total == 0 ? "No games yet" : done == total ? "All done" : $"{done} of {total} done";
        EmptyText.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateStatus()
    {
        StatusText.Text = _checklist.Status;
        if (AddPage.IsVisible && !_busy)
            UpdateResults();
    }

    private static GameRow RowOf(object sender) => (GameRow)((FrameworkElement)sender).DataContext;

    private void ToggleRow(object sender, RoutedEventArgs e) => _checklist.Toggle(RowOf(sender));

    private void RemoveRow(object sender, RoutedEventArgs e) => _checklist.Remove(RowOf(sender));

    // Dragging a row: it moves as soon as the mouse does, and the order is saved on release.
    private void RowPressed(object sender, MouseButtonEventArgs e)
    {
        _pressedRow = (e.OriginalSource as FrameworkElement)?.DataContext as GameRow;
        _pressedAt = e.GetPosition(this).Y;
    }

    private void RowMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressedRow is null)
            return;
        if (!_dragging)
        {
            if (Math.Abs(e.GetPosition(this).Y - _pressedAt) < 6)
                return;
            // Taking the mouse from the row's button also stops the release from counting as a click.
            _dragging = true;
            _pressedRow.IsDragging = true;
            RowList.Cursor = Cursors.SizeNS;
            RowList.CaptureMouse();
        }

        var inView = e.GetPosition(RowScroll).Y;
        if (inView < 20)
            RowScroll.LineUp();
        else if (inView > RowScroll.ActualHeight - 20)
            RowScroll.LineDown();

        // All rows are equally tall, so the position gives the index directly.
        var rows = _checklist.Rows;
        var rowHeight = RowList.ActualHeight / rows.Count;
        var target = Math.Clamp((int)(e.GetPosition(RowList).Y / rowHeight), 0, rows.Count - 1);
        var current = rows.IndexOf(_pressedRow);
        if (current >= 0 && current != target)
            rows.Move(current, target);
    }

    private void RowReleased(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
            RowList.ReleaseMouseCapture();
        _pressedRow = null;
    }

    private void RowCaptureLost(object sender, MouseEventArgs e)
    {
        // Also raised by the row's button when the list takes the mouse over to start a drag.
        if (!_dragging || e.OriginalSource != RowList)
            return;
        _dragging = false;
        foreach (var row in _checklist.Rows)
            row.IsDragging = false;
        _pressedRow = null;
        RowList.ClearValue(CursorProperty);
        _checklist.SaveOrder();
    }

    private void OpenRowPage(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo($"{GachaListClient.BaseUrl}/{RowOf(sender).Game.Slug}") { UseShellExecute = true });

    private void PlayRow(object sender, RoutedEventArgs e)
    {
        var game = RowOf(sender).Game;
        if (File.Exists(game.LaunchPath))
        {
            Play(game, game.LaunchPath);
            return;
        }
        var options = Launcher.Find(game.Name, game.Slug);
        if (options.Count == 1)
            Play(game, options[0].Path);
        else
            ShowLaunchOptions(game, options, play: true, options.Count == 0
                ? "No shortcut with this name was found in the Start menu or on the desktop. Choose what to open."
                : "There is more than one shortcut for this game. Pick the one to use from now on.");
    }

    private void EditLaunch(object sender, RoutedEventArgs e)
    {
        var game = RowOf(sender).Game;
        ShowLaunchOptions(game, Launcher.Find(game.Name, game.Slug), play: false, "Pick what the Play button opens.");
    }

    private void Play(TrackedGame game, string path)
    {
        try
        {
            Launcher.Start(path);
            Hide();
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            // The user answered No to the Windows permission prompt.
        }
        catch (Exception e) when (e is Win32Exception or IOException)
        {
            Open();
            ShowLaunchOptions(game, Launcher.Find(game.Name, game.Slug), play: true, $"Windows could not open it: {e.Message}");
        }
    }

    private void ShowLaunchOptions(TrackedGame game, List<LaunchOption> options, bool play, string message)
    {
        _launching = game;
        _playOncePicked = play;
        LaunchTitle.Text = game.Name;
        LaunchMessage.Text = message;
        if (File.Exists(game.LaunchPath))
        {
            // Two shortcuts to the same thing are one choice, and the one in use is the one to show.
            var current = new LaunchOption(game.LaunchPath, Launcher.DescribeTarget(game.LaunchPath));
            options = [current, .. options.Where(o => !o.Target.Equals(current.Target, StringComparison.OrdinalIgnoreCase))];
        }
        LaunchOptions.ItemsSource = options
            .Select(o => new LaunchChoice(o, o.Path == game.LaunchPath ? "current" : "")).ToList();
        ShowPage(LaunchPage);
    }

    private void PickLaunch(object sender, RoutedEventArgs e) =>
        UseLaunchPath(((LaunchChoice)((FrameworkElement)sender).DataContext).Option.Path);

    private void BrowseLaunch(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = $"Choose what opens {_launching!.Name}",
            Filter = "Shortcuts and programs|*.lnk;*.url;*.exe",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            DereferenceLinks = false, // Keep the shortcut itself: its arguments say which game to start.
        };
        _browsing = true; // The dialog takes focus, which would otherwise hide this window.
        try
        {
            if (dialog.ShowDialog(this) != true)
                return;
        }
        finally
        {
            _browsing = false;
            Activate();
        }
        UseLaunchPath(dialog.FileName);
    }

    private void UseLaunchPath(string path)
    {
        _checklist.SetLaunchPath(_launching!, path);
        ShowPage(ListPage);
        if (_playOncePicked)
            Play(_launching!, path);
    }

    private void OpenRowMenu(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var menu = ((FrameworkElement)button.Parent).ContextMenu!;
        menu.PlacementTarget = button;
        menu.IsOpen = true;
    }

    // WPF may raise an item's Click after the menu has closed and lost its inherited row, so keep the row here.
    private void RowMenuOpened(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        menu.DataContext = ((FrameworkElement)menu.PlacementTarget).DataContext;
    }

    private async void EditRow(object sender, RoutedEventArgs e)
    {
        var game = RowOf(sender).Game;
        // Without the site there are no regions to offer, but a time can still be typed in.
        var info = new GameInfo(game.Slug, game.Name, null, []);
        var message = "Pick the server you play on.";
        try
        {
            info = await _checklist.LookUpAsync(game.Name, game.Slug) ?? info;
        }
        catch (Exception ex) when (Checklist.IsSiteFailure(ex))
        {
            message = "Could not reach gachalist.com, so its servers are not shown.";
        }
        ShowRegions(info, message, game.Region, "current");
    }

    private void ShowListPage(object sender, RoutedEventArgs e) => ShowPage(ListPage);

    private void ShowAddPage(object sender, RoutedEventArgs e)
    {
        ShowPage(AddPage);
        SearchBox.Clear();
        UpdateResults();
        SearchBox.Focus();
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => UpdateResults();

    private void UpdateResults()
    {
        var matches = _checklist.Search(SearchBox.Text).ToList();
        Results.ItemsSource = matches;
        AddMessage.Text = matches.Count > 0 ? "Type to search the games on gachalist.com."
            : SearchBox.Text.Length > 0 ? "No game with that name that isn't already on your list."
            : "The game list has not been downloaded yet. Check your connection.";
    }

    private async void SearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SearchBox.Text.Trim().Length > 0 && Results.Items.Count > 0)
            await AddAsync((string)Results.Items[0]!);
    }

    private async void PickResult(object sender, RoutedEventArgs e) =>
        await AddAsync((string)((FrameworkElement)sender).DataContext);

    private async Task AddAsync(string name)
    {
        if (_busy)
            return;
        _busy = true;
        AddMessage.Text = $"Looking up the reset times of {name}…";
        try
        {
            var info = await _checklist.LookUpAsync(name);
            if (AddPage.Visibility != Visibility.Visible)
                return; // Cancelled while waiting.

            if (info is null)
            {
                AddMessage.Text = $"gachalist.com returned no entry for {name}.";
            }
            else if (info.FindEuRegion() is { } region)
            {
                if (info.Regions.Count(r => r.IsUsable) > 1)
                {
                    ShowRegions(info, "Pick the server you play on.", region.Name, region.Name == "Europe" ? "EU" : "includes EU");
                    return;
                }
                ShowPage(ListPage);
                await _checklist.SetAsync(info, region.Name, region.DailyResetUtc!.Value);
            }
            else
            {
                ShowRegions(info, info.Regions.Any(r => r.IsUsable)
                    ? "gachalist.com has no EU or Global reset time for this game. Pick the server you play on."
                    : "gachalist.com has no reset time for this game yet.");
            }
        }
        catch (Exception e) when (Checklist.IsSiteFailure(e))
        {
            AddMessage.Text = "Could not reach gachalist.com. Try again in a moment.";
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Lists the game's servers with the suggested one first, so that Enter accepts it.</summary>
    private void ShowRegions(GameInfo info, string message, string? suggested = null, string note = "")
    {
        _choosing = info;
        RegionTitle.Text = info.Name;
        RegionMessage.Text = message;
        CustomTime.Clear();
        CustomError.Text = "";
        Regions.ItemsSource = info.Regions.Where(r => r.IsUsable)
            .OrderByDescending(r => r.Name == suggested)
            .Select(r => new RegionChoice(r, $"resets {ToLocal(r.DailyResetUtc!.Value):HH:mm}", r.Name == suggested ? note : ""))
            .ToList();
        ShowPage(RegionPage);
        if (suggested is not null)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Regions.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
    }

    private async void PickRegion(object sender, RoutedEventArgs e)
    {
        var region = ((RegionChoice)((FrameworkElement)sender).DataContext).Region;
        ShowPage(ListPage);
        await _checklist.SetAsync(_choosing!, region.Name, region.DailyResetUtc!.Value);
    }

    private void CustomTimeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            UseCustomTime(sender, e);
    }

    private async void UseCustomTime(object sender, RoutedEventArgs e)
    {
        if (!TryParseTime(CustomTime.Text, out var local))
        {
            CustomError.Text = "Enter a time such as 04:00.";
            return;
        }
        ShowPage(ListPage);
        await _checklist.SetAsync(_choosing!, null, TimeOnly.FromDateTime((DateTime.Today + local.ToTimeSpan()).ToUniversalTime()));
    }

    private void ShowSettingsPage(object sender, RoutedEventArgs e) => ShowSettings();

    private void ShowSettings()
    {
        DailyTime.Clear();
        HoursBefore.Clear();
        StartupBox.IsChecked = _checklist.StartWithWindows;
        UpdateReminders();
        ShowPage(SettingsPage);
    }

    private void UpdateReminders()
    {
        var reminders = _checklist.Reminders;
        ReminderList.ItemsSource = reminders.Select(r => new ReminderItem(r)).ToList();
        ReminderHint.Text = reminders.Count == 0
            ? "None set, so you will not be reminded."
            : "Lists the games you have not ticked off, and stays open until you close it.";
        ReminderError.Text = "";
    }

    private void AddDailyReminder(object sender, RoutedEventArgs e)
    {
        if (!TryParseTime(DailyTime.Text, out var time))
        {
            ReminderError.Text = "Enter a time such as 18:00.";
            return;
        }
        _checklist.AddReminder(Reminder.At(time));
        DailyTime.Clear();
        UpdateReminders();
    }

    private void AddHoursReminder(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(HoursBefore.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var hours) || hours is < 1 or > 23)
        {
            ReminderError.Text = "Enter whole hours from 1 to 23.";
            return;
        }
        _checklist.AddReminder(Reminder.Before(hours));
        HoursBefore.Clear();
        UpdateReminders();
    }

    private void DailyTimeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            AddDailyReminder(sender, e);
    }

    private void HoursBeforeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            AddHoursReminder(sender, e);
    }

    private void RemoveReminder(object sender, RoutedEventArgs e)
    {
        _checklist.RemoveReminder(((ReminderItem)((FrameworkElement)sender).DataContext).Reminder);
        UpdateReminders();
    }

    private void StartupClicked(object sender, RoutedEventArgs e) => _checklist.StartWithWindows = StartupBox.IsChecked == true;

    private void ExitClicked(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();

    private static bool TryParseTime(string text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    private static TimeOnly ToLocal(TimeOnly utc) =>
        TimeOnly.FromDateTime((DateTime.UtcNow.Date + utc.ToTimeSpan()).ToLocalTime());
}
