using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace GachaChecklist;

/// <summary>
/// Every game's reset times as they were when the app was built, for when gachalist.com cannot be read.
/// tools/UpdateResetTimes writes the file; each release runs it first.
/// </summary>
public sealed record BundledTimes(DateOnly Updated, IReadOnlyList<GameInfo> Games)
{
    private const string FileName = "reset-times.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // Keeps names such as "King's Raid" readable.
    };

    private static readonly Lazy<BundledTimes> Loaded = new(() =>
    {
        using var stream = typeof(BundledTimes).Assembly.GetManifestResourceStream(FileName)!;
        return JsonSerializer.Deserialize<BundledTimes>(stream, Json)!;
    });

    public static BundledTimes Current => Loaded.Value;

    public GameInfo? Find(string name, string? slug) => Games.FirstOrDefault(g => slug is not null ? g.Slug == slug : g.Name == name);

    /// <summary>Replaces the file in one step, so a failure cannot leave half of it.</summary>
    public void Save(string path)
    {
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, Json).ReplaceLineEndings("\n") + "\n");
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
