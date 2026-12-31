using System.ComponentModel;
using System.Media;
using System.Windows;

namespace GachaChecklist;

/// <summary>
/// The reminder for unfinished games. Windows notifications time out and are silenced during full-screen games,
/// so this is a window of its own that stays until the user closes it or ticks off every game in it.
/// </summary>
public partial class ReminderWindow : Window
{
    private sealed record Line(string Name, string Detail);

    /// <summary>The games being reminded about, with the reset each one has to be done by.</summary>
    private readonly Dictionary<TrackedGame, DateTimeOffset> _deadlines = [];

    public ReminderWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowCorners.Round(this);
        SizeChanged += (_, _) => MoveToCorner();
    }

    public event Action? OpenRequested;

    /// <summary>Shows the window, or adds the games to it when it is still open from an earlier reminder.</summary>
    public void Remind(IReadOnlyCollection<TrackedGame> games, DateTimeOffset now)
    {
        foreach (var game in games)
            _deadlines[game] = game.NextReset(now);
        Refresh(now);
        Show();
        MoveToCorner();
        SystemSounds.Exclamation.Play();
    }

    /// <summary>Updates the countdowns and drops games that were ticked off or removed from the list.</summary>
    public void Update(IReadOnlyCollection<TrackedGame> tracked, DateTimeOffset now)
    {
        if (_deadlines.Count == 0)
            return;
        foreach (var (game, deadline) in _deadlines)
        {
            if (!tracked.Contains(game) || game.DoneAt >= deadline.AddDays(-1))
                _deadlines.Remove(game);
        }
        if (_deadlines.Count == 0)
            Hide();
        else
            Refresh(now);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true; // Kept for the next reminder.
        Dismiss();
    }

    private void Dismiss()
    {
        _deadlines.Clear();
        Hide();
    }

    private void Refresh(DateTimeOffset now)
    {
        Heading.Text = _deadlines.Count == 1 ? "Daily not done yet" : $"{_deadlines.Count} dailies not done yet";
        Lines.ItemsSource = _deadlines.OrderBy(x => x.Value).Select(x => new Line(x.Key.Name, Describe(x.Value, now))).ToList();
    }

    private static string Describe(DateTimeOffset deadline, DateTimeOffset now)
    {
        var time = deadline.ToLocalTime();
        return now < deadline ? $"Resets {time:HH:mm}, in {GameRow.FormatRemaining(deadline - now)}" : $"Missed, it reset at {time:HH:mm}";
    }

    private void MoveToCorner()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 12;
        Top = area.Bottom - ActualHeight - 12;
    }

    private void OpenClicked(object sender, RoutedEventArgs e)
    {
        Dismiss();
        OpenRequested?.Invoke();
    }

    private void CloseClicked(object sender, RoutedEventArgs e) => Dismiss();
}
