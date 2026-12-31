using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace GachaChecklist;

/// <summary>Reads reset times from https://gachalist.com/daily-resets, which has no API, by parsing the page.</summary>
public sealed partial class GachaListClient
{
    public const string BaseUrl = "https://gachalist.com";

    private readonly HttpClient _http;

    public GachaListClient(HttpMessageHandler? handler = null)
    {
        _http = new HttpClient(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("GachaChecklist/1.0");
    }

    public async Task<List<string>> GetNamesAsync()
    {
        var names = ParseNames(await _http.GetStringAsync($"{BaseUrl}/daily-resets"));
        return names.Count > 0 ? names : throw new InvalidDataException("No games found on the page.");
    }

    /// <summary>Looks a game up by its exact name, or by slug when given. Returns null when the site does not list it.</summary>
    public async Task<GameInfo?> FindGameAsync(string name, string? slug = null)
    {
        var html = await _http.GetStringAsync($"{BaseUrl}/daily-resets?search={Uri.EscapeDataString(name)}");
        // The name list is on every page, so its absence means this is not the page we know how to read.
        if (ParseNames(html).Count == 0)
            throw new InvalidDataException("Unexpected page content.");
        return ParseGames(html).FirstOrDefault(g => slug is not null ? g.Slug == slug : g.Name == name);
    }

    public Task<byte[]> DownloadIconAsync(string url) => _http.GetByteArrayAsync(url);

    public static List<string> ParseNames(string html) =>
        [.. NameOption().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).Distinct()];

    public static List<GameInfo> ParseGames(string html)
    {
        var games = new List<GameInfo>();
        foreach (var card in html.Split("game-reset-card").Skip(1))
        {
            var link = GameLink().Match(card);
            if (!link.Success)
                continue;

            var regions = new List<RegionInfo>();
            foreach (var block in card.Split("<h3").Skip(1))
            {
                var region = RegionName().Match(block);
                if (!region.Success)
                    continue;
                var time = DailyTime().Match(block);
                TimeOnly? reset = time.Success && TimeOnly.TryParse(time.Groups[1].Value, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : null;
                regions.Add(new RegionInfo(
                    WebUtility.HtmlDecode(region.Groups[1].Value),
                    RegionStatus().Match(block).Groups[1].Value.ToLowerInvariant(),
                    reset));
            }

            var icon = IconUrl().Match(card);
            games.Add(new GameInfo(
                link.Groups[1].Value,
                WebUtility.HtmlDecode(link.Groups[2].Value),
                icon.Success ? WebUtility.HtmlDecode(icon.Groups[1].Value) : null,
                regions));
        }
        return games;
    }

    [GeneratedRegex("<option value=\"([^\"]+)\"></option>")]
    private static partial Regex NameOption();

    // The slug is used as a file name, so only safe characters are accepted.
    [GeneratedRegex("href=\"/([a-z0-9-]+)\" title=\"([^\"]+)\"")]
    private static partial Regex GameLink();

    [GeneratedRegex("class=\"truncate\">\\s*([^<]+?)\\s*<")]
    private static partial Regex RegionName();

    [GeneratedRegex("rounded-full[^>]*></span>\\s*([a-zA-Z]+)")]
    private static partial Regex RegionStatus();

    [GeneratedRegex("data-time-utc=\"([0-9:]+)\"")]
    private static partial Regex DailyTime();

    [GeneratedRegex("<img src=\"(https://static\\.gachalist\\.com/[^\"]+)\"")]
    private static partial Regex IconUrl();
}
