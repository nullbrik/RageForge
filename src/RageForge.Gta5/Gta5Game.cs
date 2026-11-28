/* RAGEFORGE - GTA V Game */

using RageForge.Gta5.Crypto;

namespace RageForge.Gta5;

public static class Gta5Game
{
    public static readonly string[] ExecutableNames = ["GTA5.exe", "GTA5_Enhanced.exe"];

    public static string SettingsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RageForge");

    private static string MagicSettingPath => Path.Combine(SettingsDir, "gtav_magic.txt");

    public static string? FindExecutable(string gameRoot) =>
        ExecutableNames.Select(n => Path.Combine(gameRoot, n)).FirstOrDefault(File.Exists);

    public static bool LooksLikeGameFolder(string gameRoot) =>
        FindExecutable(gameRoot) is not null && File.Exists(Path.Combine(gameRoot, "common.rpf"));

    public static string? MagicPath
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("RAGEFORGE_GTAV_MAGIC");
            if (!string.IsNullOrWhiteSpace(env))
                return env;
            try
            {
                var saved = File.Exists(MagicSettingPath) ? File.ReadAllText(MagicSettingPath).Trim() : null;
                return string.IsNullOrEmpty(saved) ? null : saved;
            }
            catch (IOException)
            {
                return null;
            }
        }
    }

    public static void SaveMagicPath(string path)
    {
        Directory.CreateDirectory(SettingsDir);
        File.WriteAllText(MagicSettingPath, Path.GetFullPath(path));
    }

    public static Gta5Keys LoadKeys(string gameRoot, string? magicPath = null)
    {
        var exe = FindExecutable(gameRoot)
            ?? throw new FileNotFoundException($"No {string.Join(" or ", ExecutableNames)} in {gameRoot}.");
        var magic = magicPath ?? MagicPath
            ?? throw new InvalidOperationException("No GTA V magic source configured. Point RageForge to the key dll or magic.dat.");
        return Gta5Keys.Load(exe, magic);
    }
}
