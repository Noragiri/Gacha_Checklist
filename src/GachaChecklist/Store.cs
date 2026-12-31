using System.IO;
using System.Text.Json;

namespace GachaChecklist;

/// <summary>Loads and saves the checklist as JSON in %APPDATA%\GachaChecklist.</summary>
public sealed class Store
{
    /// <summary>Set this variable to run against a separate data folder without touching Windows startup.</summary>
    public const string FolderOverride = "GACHA_CHECKLIST_DATA";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _folder;
    private readonly string _file;

    public Store(string folder)
    {
        _folder = folder;
        _file = Path.Combine(folder, "data.json");
        Directory.CreateDirectory(Path.Combine(folder, "icons"));
        Data = Load();
    }

    public AppData Data { get; }

    public static string DefaultFolder => Environment.GetEnvironmentVariable(FolderOverride)
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GachaChecklist");

    public string IconPath(string slug) => Path.Combine(_folder, "icons", slug + ".webp");

    public void Save()
    {
        // Write to the side first so a crash or power cut cannot leave a half-written list.
        var temp = _file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(Data, Json));
        File.Move(temp, _file, overwrite: true);
    }

    private AppData Load()
    {
        if (!File.Exists(_file))
            return new AppData();
        try
        {
            return JsonSerializer.Deserialize<AppData>(File.ReadAllText(_file)) ?? new AppData();
        }
        catch (JsonException)
        {
            File.Copy(_file, _file + ".bad", overwrite: true);
            return new AppData();
        }
    }
}
