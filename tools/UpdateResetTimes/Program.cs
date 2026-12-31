// Reads every game's reset times from gachalist.com into the file that is built into the app.
// Usage: dotnet run --project tools/UpdateResetTimes -- src/GachaChecklist/reset-times.json
// On any problem the file is left as it was and the exit code is 1.

using System.IO;
using System.Net.Http;
using GachaChecklist;

const int MaxPages = 60;

if (args is not [var output])
{
    Console.Error.WriteLine("Give the path of the file to write.");
    return 1;
}

try
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("GachaChecklist/1.0");

    var names = new List<string>();
    var games = new Dictionary<string, GameInfo>();
    for (var page = 1; page <= MaxPages; page++)
    {
        var html = await GetAsync(http, $"{GachaListClient.BaseUrl}/daily-resets?page={page}");
        if (page == 1)
            names = GachaListClient.ParseNames(html);
        // Past the end there are no games, or the last page again.
        if (GachaListClient.ParseGames(html).Count(g => games.TryAdd(g.Slug, g)) == 0)
            break;
        await Task.Delay(500); // Go easy on the site.
    }

    // The page lists every name, so a shortfall means pages are missing or their layout has changed.
    var withTime = games.Values.Count(g => g.Regions.Any(r => r.IsUsable));
    Console.WriteLine($"Read {games.Count} of {names.Count} games, {withTime} with a reset time.");
    if (names.Count == 0 || games.Count < names.Count * 0.9 || withTime < games.Count / 2)
        throw new InvalidDataException("That is too few to trust.");

    new BundledTimes(DateOnly.FromDateTime(DateTime.UtcNow), [.. games.Values.OrderBy(g => g.Slug, StringComparer.Ordinal)]).Save(output);
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine($"Reset times not updated: {e.Message}");
    return 1;
}

static async Task<string> GetAsync(HttpClient http, string url)
{
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            return await http.GetStringAsync(url);
        }
        catch (Exception e) when (attempt < 3 && e is (HttpRequestException or TaskCanceledException))
        {
            await Task.Delay(TimeSpan.FromSeconds(2 * attempt));
        }
    }
}
