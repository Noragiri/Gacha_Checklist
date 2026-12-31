using System.IO;
using System.Net;
using System.Net.Http;

namespace GachaChecklist.Tests;

public class ParserTests
{
    private static string Page(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void Reads_the_europe_reset_rather_than_another_region()
    {
        var game = Assert.Single(GachaListClient.ParseGames(Page("genshin.html")));

        Assert.Equal("genshin-impact", game.Slug);
        Assert.Equal("Genshin Impact", game.Name);
        Assert.Equal("https://static.gachalist.com/images/icons/genshin-impact.webp", game.IconUrl);
        Assert.Equal(["America", "Europe", "Asia", "HTM", "China"], game.Regions.Select(r => r.Name));
        Assert.Equal(new RegionInfo("Europe", "live", new TimeOnly(3, 0)), game.FindEuRegion());
    }

    [Fact]
    public void Reads_every_game_name_and_decodes_it()
    {
        var names = GachaListClient.ParseNames(Page("genshin.html"));

        Assert.Equal(["Genshin Impact", "King's Raid", "Romancing SaGa Re;univerSe"], names);
    }

    [Fact]
    public void Does_not_guess_when_the_global_server_has_shut_down()
    {
        var game = Assert.Single(GachaListClient.ParseGames(Page("romancing-saga.html")));

        Assert.Equal("Romancing SaGa Re;univerSe", game.Name);
        Assert.Null(game.FindEuRegion());
        Assert.Equal("Japan", Assert.Single(game.Regions, r => r.IsUsable).Name);
    }

    [Theory]
    [InlineData("Global,Europe", "Europe")]
    [InlineData("Global,NA/EU", "NA/EU")]
    [InlineData("Asia,Global", "Global")]
    [InlineData("North America,Asia", null)]
    public void Prefers_the_region_closest_to_eu(string regions, string? expected)
    {
        var game = new GameInfo("x", "X", null, [.. regions.Split(',').Select(r => new RegionInfo(r, "live", new TimeOnly(1, 0)))]);

        Assert.Equal(expected, game.FindEuRegion()?.Name);
    }
}

public class ResetTests
{
    private static DateTimeOffset Utc(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, TimeSpan.Zero);

    private static TrackedGame Game(DateTimeOffset? doneAt = null) =>
        new() { Slug = "x", Name = "X", ResetUtc = new TimeOnly(3, 0), DoneAt = doneAt };

    [Fact]
    public void Stays_done_past_midnight_until_the_reset()
    {
        var game = Game(doneAt: Utc(16, 20));

        Assert.True(game.IsDone(Utc(17, 2, 59)));
        Assert.False(game.IsDone(Utc(17, 3)));
    }

    [Fact]
    public void Done_just_before_the_reset_counts_for_the_old_day_only()
    {
        Assert.False(Game(doneAt: Utc(16, 2, 59)).IsDone(Utc(16, 3, 1)));
        Assert.True(Game(doneAt: Utc(16, 3)).IsDone(Utc(16, 3, 1)));
    }

    [Fact]
    public void Works_the_same_from_a_local_time_zone()
    {
        var localNow = new DateTimeOffset(2026, 12, 17, 0, 30, 0, TimeSpan.FromHours(1)); // 23:30 UTC on the 16th

        Assert.Equal(Utc(17, 3), Game().NextReset(localNow));
        Assert.Equal(Utc(16, 3), Game().LastReset(localNow));
    }

    // Fixed UTC+1, so a 03:00 UTC reset is at 04:00 local time.
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test");

    private static DateTimeOffset Local(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Each_daily_reminder_shows_once_until_the_game_is_done()
    {
        Reminder[] reminders = [Reminder.At(new TimeOnly(18, 0)), Reminder.At(new TimeOnly(21, 0))];
        var game = Game();

        Assert.False(game.IsReminderDue(Local(16, 17, 59), reminders, Zone));
        Assert.True(game.IsReminderDue(Local(16, 18), reminders, Zone));
        game.RemindedAt = Local(16, 18);
        Assert.False(game.IsReminderDue(Local(16, 20), reminders, Zone));
        Assert.True(game.IsReminderDue(Local(16, 21), reminders, Zone));
        game.DoneAt = Local(16, 20);
        Assert.False(game.IsReminderDue(Local(16, 21), reminders, Zone));
        Assert.True(game.IsReminderDue(Local(17, 18), reminders, Zone));
    }

    [Fact]
    public void A_missed_daily_reminder_shows_late_but_not_after_the_reset()
    {
        Reminder[] reminders = [Reminder.At(new TimeOnly(18, 0))];

        Assert.True(Game().IsReminderDue(Local(17, 1), reminders, Zone));
        Assert.False(Game().IsReminderDue(Local(17, 4), reminders, Zone));
    }

    [Fact]
    public void Hours_before_follows_the_reset_of_the_game()
    {
        Reminder[] reminders = [Reminder.Before(2)];

        Assert.False(Game().IsReminderDue(Local(17, 1, 59), reminders, Zone));
        Assert.True(Game().IsReminderDue(Local(17, 2), reminders, Zone));
        Assert.False(Game().IsReminderDue(Local(17, 2), [], Zone));
    }
}

public class SearchTests
{
    private static readonly string[] Names = ["Honkai: Star Rail", "Pokémon TCG Pocket", "Goddess of Victory: NIKKE", "Star Savior"];

    [Theory]
    [InlineData("honkai star", "Honkai: Star Rail")]
    [InlineData("pokemon", "Pokémon TCG Pocket")]
    [InlineData("nikke", "Goddess of Victory: NIKKE")]
    [InlineData("star", "Star Savior")]
    public void Finds_names_typed_loosely(string text, string first) => Assert.Equal(first, Checklist.Search(Names, text).First());

    [Fact]
    public void Empty_text_lists_everything() => Assert.Equal(Names, Checklist.Search(Names, ""));
}

public class LauncherTests
{
    [Fact]
    public void Finds_each_way_to_start_the_game_once_and_no_other_game()
    {
        var root = Directory.CreateTempSubdirectory("gacha-test").FullName;
        try
        {
            var menu = Directory.CreateDirectory(Path.Combine(root, "menu", "Steam")).Parent!.FullName;
            var desktop = Directory.CreateDirectory(Path.Combine(root, "desktop", "Old")).Parent!.FullName;
            var steam = Link(Path.Combine(menu, "Steam", "arknights.url"), "steam://rungameid/1");
            Link(Path.Combine(desktop, "Arknights.url"), "steam://rungameid/1");
            var other = Link(Path.Combine(menu, "Arknights.url"), "other://arknights");
            var endfield = Link(Path.Combine(desktop, "Arknights Endfield.url"), "other://endfield");
            Link(Path.Combine(desktop, "Old", "Arknights.url"), "other://not-directly-on-the-desktop");
            var nikke = Link(Path.Combine(menu, "NIKKE.url"), "other://nikke");
            File.WriteAllText(Path.Combine(menu, "Arknights.txt"), "");

            Assert.Equal([other, steam], Find("Arknights", "arknights"));
            Assert.Equal([endfield], Find("Arknights: Endfield", "arknights-endfield"));
            Assert.Equal([nikke], Find("Goddess of Victory: NIKKE", "nikke"));
            Assert.Empty(Find("Limbus Company", "limbus-company"));

            IEnumerable<string> Find(string name, string slug) =>
                Launcher.Find(name, slug, [(menu, true), (desktop, false), (Path.Combine(root, "missing"), true)]).Select(o => o.Path).Order();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        static string Link(string path, string url)
        {
            File.WriteAllText(path, $"[InternetShortcut]\r\nURL={url}\r\n");
            return path;
        }
    }
}

public class BundledTimesTests
{
    private sealed class Site(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(respond());
    }

    [Fact]
    public void Has_many_games_with_times()
    {
        Assert.True(BundledTimes.Current.Games.Count > 100);
        Assert.NotNull(BundledTimes.Current.Find("Genshin Impact", null)?.FindEuRegion());
    }

    [Fact]
    public async Task Are_used_when_the_site_is_down_or_unreadable()
    {
        Func<HttpResponseMessage>[] failures =
        [
            () => throw new HttpRequestException("offline"),
            () => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            () => new HttpResponseMessage { Content = new StringContent("<html>a new layout</html>") },
        ];
        var folder = Directory.CreateTempSubdirectory("gacha-test").FullName;
        try
        {
            foreach (var failure in failures)
            {
                var checklist = new Checklist(new Store(folder), new GachaListClient(new Site(failure)));

                Assert.Contains("Genshin Impact", checklist.Search("genshin"));
                Assert.Equal("Genshin Impact", (await checklist.LookUpAsync("Genshin Impact"))?.Name);
                Assert.Contains("Could not read gachalist.com", checklist.Status);
                await Assert.ThrowsAnyAsync<Exception>(() => checklist.LookUpAsync("Not a game"));
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Are_not_used_when_the_site_works()
    {
        var folder = Directory.CreateTempSubdirectory("gacha-test").FullName;
        try
        {
            var page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "genshin.html"));
            var site = new Site(() => new HttpResponseMessage { Content = new StringContent(page) });
            var checklist = new Checklist(new Store(folder), new GachaListClient(site));

            Assert.NotNull(await checklist.LookUpAsync("Genshin Impact"));
            Assert.Null(await checklist.LookUpAsync("King's Raid")); // Listed by name only: the site's answer counts.
            Assert.Equal("", checklist.Status);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

public class StoreTests
{
    [Fact]
    public void Saves_and_loads_the_list_and_survives_a_damaged_file()
    {
        var folder = Directory.CreateTempSubdirectory("gacha-test").FullName;
        try
        {
            var store = new Store(folder);
            var done = DateTimeOffset.Now;
            store.Data.Games.Add(new TrackedGame { Slug = "x", Name = "X", Region = "Europe", ResetUtc = new TimeOnly(3, 0), DoneAt = done });
            store.Data.Reminders = [Reminder.At(new TimeOnly(18, 30)), Reminder.Before(2)];
            store.Save();

            Assert.Equal(store.Data.Reminders, new Store(folder).Data.Reminders);
            var game = Assert.Single(new Store(folder).Data.Games);
            Assert.Equal(new TimeOnly(3, 0), game.ResetUtc);
            Assert.Equal(done, game.DoneAt);

            File.WriteAllText(Path.Combine(folder, "data.json"), "{ broken");
            Assert.Empty(new Store(folder).Data.Games);
            Assert.True(File.Exists(Path.Combine(folder, "data.json.bad")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
