using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GachaChecklist;

/// <summary>One line in the window.</summary>
public sealed class GameRow(TrackedGame game) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public TrackedGame Game => game;
    public string Name => game.Name;
    public string Initial => game.Name[..1].ToUpperInvariant();
    public bool IsDone { get; private set; }
    public string Detail { get; private set; } = "";
    public ImageSource? Icon { get; private set; }

    public bool IsDragging
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDragging)));
        }
    }

    public void Update(DateTimeOffset now)
    {
        var next = game.NextReset(now);
        IsDone = game.IsDone(now);
        Detail = $"Resets {next.ToLocalTime():HH:mm}, in {FormatRemaining(next - now)} · {game.Region ?? "custom time"}";
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public void LoadIcon(string path)
    {
        if (Icon is not null || !File.Exists(path))
            return;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 80;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            Icon = image;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or COMException)
        {
            // Unreadable, or Windows has no WebP decoder: the row shows the game's initial instead.
        }
    }

    public static string FormatRemaining(TimeSpan time)
    {
        var minutes = (int)Math.Ceiling(time.TotalMinutes);
        return minutes >= 60 ? $"{minutes / 60} h {minutes % 60} min" : $"{minutes} min";
    }
}

/// <summary>The user's games and everything that can be done with them.</summary>
public sealed class Checklist
{
    private readonly Store _store;
    private readonly GachaListClient _client;
    private bool _refreshing;

    public Checklist(Store store, GachaListClient client)
    {
        _store = store;
        _client = client;
        foreach (var game in store.Data.Games)
            AddRow(game);
        UpdateRows();
        Status = store.Data.LastRefresh is { } last ? UpdatedText(last) : "";
    }

    public event Action? Changed;
    public event Action? StatusChanged;

    public ObservableCollection<GameRow> Rows { get; } = [];
    public string Status { get; private set; }

    /// <summary>Games matching the text that are not on the list yet.</summary>
    public IEnumerable<string> Search(string text) => Search(KnownNames, text)
        .Where(name => _store.Data.Games.All(g => g.Name != name));

    private IEnumerable<string> KnownNames =>
        _store.Data.KnownNames.Count > 0 ? _store.Data.KnownNames : BundledTimes.Current.Games.Select(g => g.Name);

    /// <summary>Finds names ignoring case, accents, spaces and punctuation; names starting with the text come first.</summary>
    public static IEnumerable<string> Search(IEnumerable<string> names, string text)
    {
        const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreSymbols;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        return names
            .Select(name => (name, index: compare.IndexOf(name, text.Trim(), loose)))
            .Where(x => x.index >= 0)
            .OrderBy(x => x.index > 0)
            .Select(x => x.name);
    }

    /// <summary>Looks a game up on the site, or in the times built into the app when the site cannot be read.</summary>
    public async Task<GameInfo?> LookUpAsync(string name, string? slug = null)
    {
        try
        {
            return await _client.FindGameAsync(name, slug);
        }
        catch (Exception e) when (IsSiteFailure(e) && BundledTimes.Current.Find(name, slug) is not null)
        {
            SetStatus($"Could not read gachalist.com, using its times from {BundledTimes.Current.Updated:d MMM yyyy}");
            return BundledTimes.Current.Find(name, slug);
        }
    }

    /// <summary>Adds a game, or changes the time of one already on the list. A null region means a custom time.</summary>
    public async Task SetAsync(GameInfo info, string? region, TimeOnly resetUtc)
    {
        var game = _store.Data.Games.FirstOrDefault(g => g.Slug == info.Slug);
        if (game is null)
        {
            game = new TrackedGame { Slug = info.Slug, Name = info.Name };
            _store.Data.Games.Add(game);
            AddRow(game);
        }
        game.Region = region;
        game.ResetUtc = resetUtc;
        game.RemindedAt = DateTimeOffset.Now; // Only remind about what comes due from here on.
        Commit();
        await FetchIconAsync(info);
    }

    public void Toggle(GameRow row)
    {
        var now = DateTimeOffset.Now;
        row.Game.DoneAt = row.Game.IsDone(now) ? null : now;
        row.Game.RemindedAt = now; // Unticking should not bring up a reminder from earlier today.
        Commit();
    }

    public void Remove(GameRow row)
    {
        _store.Data.Games.Remove(row.Game);
        Rows.Remove(row);
        Commit();
    }

    public void SetLaunchPath(TrackedGame game, string path)
    {
        game.LaunchPath = path;
        _store.Save();
    }

    /// <summary>The reminders, daily times first.</summary>
    public IReadOnlyList<Reminder> Reminders =>
        [.. _store.Data.Reminders.OrderBy(r => r.DailyAt is null).ThenBy(r => r.DailyAt).ThenByDescending(r => r.HoursBefore)];

    public void AddReminder(Reminder reminder)
    {
        if (_store.Data.Reminders.Contains(reminder))
            return;
        _store.Data.Reminders.Add(reminder);
        foreach (var game in _store.Data.Games)
            game.RemindedAt = DateTimeOffset.Now; // A time that already passed today starts counting tomorrow.
        _store.Save();
    }

    public void RemoveReminder(Reminder reminder)
    {
        _store.Data.Reminders.Remove(reminder);
        _store.Save();
    }

    public bool StartWithWindows
    {
        get => _store.Data.StartWithWindows;
        set
        {
            _store.Data.StartWithWindows = value;
            _store.Save();
            Autostart.Apply(value);
        }
    }

    /// <summary>Updates the ticks and countdowns. The order is the user's own and is left alone.</summary>
    public void UpdateRows()
    {
        var now = DateTimeOffset.Now;
        foreach (var row in Rows)
            row.Update(now);
    }

    /// <summary>Saves the order the rows were dragged into.</summary>
    public void SaveOrder()
    {
        _store.Data.Games = [.. Rows.Select(r => r.Game)];
        _store.Save();
    }

    /// <summary>Reads the game list and every tracked game's reset time from the site again.</summary>
    public async Task RefreshAsync()
    {
        if (_refreshing)
            return;
        _refreshing = true;
        SetStatus("Updating reset times…");
        try
        {
            _store.Data.KnownNames = await _client.GetNamesAsync();
            var missing = new List<string>();
            foreach (var game in _store.Data.Games.ToList())
            {
                var info = await _client.FindGameAsync(game.Name, game.Slug);
                if (info is not null)
                    await FetchIconAsync(info);
                if (game.Region is null)
                    continue;
                if (info?.Regions.FirstOrDefault(r => r.Name == game.Region) is { IsUsable: true } region)
                    game.ResetUtc = region.DailyResetUtc!.Value;
                else
                    missing.Add(game.Name);
            }
            _store.Data.LastRefresh = DateTimeOffset.Now;
            Commit();
            SetStatus(missing.Count == 0
                ? UpdatedText(_store.Data.LastRefresh.Value)
                : $"No longer listed, using the saved time: {string.Join(", ", missing)}");
        }
        catch (Exception e) when (IsSiteFailure(e))
        {
            SetStatus("Could not read gachalist.com, using saved times");
        }
        finally
        {
            _refreshing = false;
        }
    }

    public static bool IsSiteFailure(Exception e) =>
        e is HttpRequestException or TaskCanceledException or InvalidDataException;

    private static string UpdatedText(DateTimeOffset time) => $"Reset times from gachalist.com, {time.ToLocalTime():d MMM HH:mm}";

    private void AddRow(TrackedGame game)
    {
        var row = new GameRow(game);
        row.LoadIcon(_store.IconPath(game.Slug));
        Rows.Add(row);
    }

    private async Task FetchIconAsync(GameInfo info)
    {
        var path = _store.IconPath(info.Slug);
        if (info.IconUrl is null || File.Exists(path))
            return;
        try
        {
            await File.WriteAllBytesAsync(path, await _client.DownloadIconAsync(info.IconUrl));
        }
        catch (Exception e) when (IsSiteFailure(e) || e is IOException)
        {
            return; // Icons are decoration; the next refresh tries again.
        }
        if (Rows.FirstOrDefault(r => r.Game.Slug == info.Slug) is { } row)
        {
            row.LoadIcon(path);
            row.Update(DateTimeOffset.Now);
        }
    }

    private void Commit()
    {
        _store.Save();
        UpdateRows();
        Changed?.Invoke();
    }

    private void SetStatus(string text)
    {
        Status = text;
        StatusChanged?.Invoke();
    }
}
