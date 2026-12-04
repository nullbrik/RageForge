/* RAGEFORGE - RDR2 Game */

using RageForge.Rdr2.Compression;
using RageForge.Rdr2.Crypto;
using RageForge.Rdr2.Names;
using RageForge.Rdr2.Rpf8;

namespace RageForge.Rdr2;

public static class Rdr2Game
{
    public const string ExecutableName = "RDR2.exe";

    public static string SettingsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RageForge");

    private static string MagicSettingPath => Path.Combine(SettingsDir, "rdr2_magic.txt");
    private static string NamesSettingPath => Path.Combine(SettingsDir, "rdr2_names.txt");
    public static string DefaultNamesPath => Path.Combine(SettingsDir, "names", "rdr2.txt");

    public static string? FindExecutable(string gameRoot)
    {
        var path = Path.Combine(gameRoot, ExecutableName);
        return File.Exists(path) ? path : null;
    }

    public static bool LooksLikeGameFolder(string gameRoot) =>
        FindExecutable(gameRoot) is not null && Directory.EnumerateFiles(gameRoot, "*.rpf").Any();

    public static string? MagicPath => Setting("RAGEFORGE_RDR2_MAGIC", MagicSettingPath);

    public static string? NamesPath =>
        Setting("RAGEFORGE_RDR2_NAMES", NamesSettingPath) ?? (File.Exists(DefaultNamesPath) ? DefaultNamesPath : null);

    public static void SaveMagicPath(string path) => Save(MagicSettingPath, path);

    public static void SaveNamesPath(string path) => Save(NamesSettingPath, path);

    public static Rdr2Keys LoadKeys(string gameRoot, string? magicPath = null)
    {
        var exe = FindExecutable(gameRoot)
            ?? throw new FileNotFoundException($"No {ExecutableName} in {gameRoot}.");
        var magic = magicPath ?? MagicPath
            ?? throw new InvalidOperationException("No RDR2 magic.dat configured. Point RageForge to your magic.dat.");
        if (!File.Exists(magic))
            throw new FileNotFoundException($"RDR2 magic.dat not found: {magic}", magic);
        return Rdr2Keys.Load(exe, magic);
    }

    public static Rdr2Names LoadNames(string? namesPath = null) =>
        (namesPath ?? NamesPath) is { } path ? Rdr2Names.Load(path) : Rdr2Names.Empty;

    public static Rpf8Context LoadContext(string gameRoot, string? magicPath = null, string? namesPath = null)
    {
        var keys = LoadKeys(gameRoot, magicPath);
        var oodle = Oodle.FindLibrary(gameRoot) is not null ? Oodle.Load(gameRoot) : null;
        return new Rpf8Context(keys, oodle, LoadNames(namesPath));
    }

    private static string? Setting(string variable, string file)
    {
        var env = Environment.GetEnvironmentVariable(variable);
        if (!string.IsNullOrWhiteSpace(env))
            return env;
        try
        {
            var saved = File.Exists(file) ? File.ReadAllText(file).Trim() : null;
            return string.IsNullOrEmpty(saved) ? null : saved;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static void Save(string file, string path)
    {
        Directory.CreateDirectory(SettingsDir);
        File.WriteAllText(file, Path.GetFullPath(path));
    }
}
