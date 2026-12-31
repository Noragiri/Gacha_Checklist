using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GachaChecklist;

/// <summary>A shortcut that starts a game or its launcher, and what it points to.</summary>
public sealed record LaunchOption(string Path, string Target);

/// <summary>
/// Starts games through the shortcuts their installers made. Those already know the right launcher and arguments,
/// so HoYoPlay, Steam, Google Play Games and the rest need no special handling.
/// </summary>
public static class Launcher
{
    private static readonly (Environment.SpecialFolder Folder, bool Recurse)[] ShortcutFolders =
    [
        (Environment.SpecialFolder.Programs, true),
        (Environment.SpecialFolder.CommonPrograms, true),
        // Desktops can hold whole folder trees, so only what lies directly on them is looked at.
        (Environment.SpecialFolder.DesktopDirectory, false),
        (Environment.SpecialFolder.CommonDesktopDirectory, false),
    ];

    /// <summary>The shortcuts named after the game, without those that point to the same thing.</summary>
    public static List<LaunchOption> Find(string name, string slug) =>
        Find(name, slug, ShortcutFolders.Select(f => (Environment.GetFolderPath(f.Folder), f.Recurse)));

    public static List<LaunchOption> Find(string name, string slug, IEnumerable<(string Path, bool Recurse)> folders)
    {
        // Only whole names count: "Arknights" must not start "Arknights: Endfield".
        string[] wanted = [Simplify(name), Simplify(slug)];
        return [.. folders
            .Where(f => Directory.Exists(f.Path))
            .SelectMany(f => Directory.EnumerateFiles(f.Path, "*",
                new EnumerationOptions { RecurseSubdirectories = f.Recurse, IgnoreInaccessible = true }))
            .Where(p => Path.GetExtension(p).ToLowerInvariant() is ".lnk" or ".url")
            .Where(p => wanted.Contains(Simplify(Path.GetFileNameWithoutExtension(p))))
            .Select(p => new LaunchOption(p, DescribeTarget(p)))
            .DistinctBy(o => o.Target, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Opens a shortcut or program the way Explorer would.</summary>
    public static void Start(string path) => Process.Start(new ProcessStartInfo(path)
    {
        UseShellExecute = true,
        WorkingDirectory = Path.GetDirectoryName(path),
    })?.Dispose();

    /// <summary>What a shortcut points to, or its own path when that cannot be told.</summary>
    public static string DescribeTarget(string path)
    {
        try
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".url":
                    var line = File.ReadLines(path).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase));
                    return line is null ? path : line[4..];
                case ".lnk":
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
                    var shortcut = shell.CreateShortcut(path);
                    string target = shortcut.TargetPath;
                    string arguments = shortcut.Arguments;
                    // Google Play Games shortcuts hold a link rather than a file, which reads as empty here.
                    return target.Length == 0 ? path : $"{target} {arguments}".TrimEnd();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException)
        {
            // Unreadable: it can still be offered by its path.
        }
        return path;
    }

    /// <summary>Lower-case letters and digits only, so that case, accents, spaces and punctuation do not matter.</summary>
    private static string Simplify(string text) => string.Concat(text.Normalize(NormalizationForm.FormD)
        .Where(c => char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
        .Select(char.ToLowerInvariant));
}
