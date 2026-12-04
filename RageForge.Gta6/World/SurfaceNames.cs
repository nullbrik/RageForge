/* RAGEFORGE - Collision Surface Names */

using System.Text;
using System.Text.RegularExpressions;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public sealed partial class SurfaceNames
{
    public const int Base = 18;
    public const uint Modulus = 32749;

    public static readonly IReadOnlyList<string> TerrainNames =
    [
        "TERRAIN_CORAL", "TERRAIN_DIRT_COMPACT", "TERRAIN_DIRT_LOOSE", "TERRAIN_GRASS_DEAD", "TERRAIN_GRASS_LONG", "TERRAIN_GRASS_LUSH",
        "TERRAIN_GRASS_SHORT", "TERRAIN_GRAVEL_LARGE", "TERRAIN_GRAVEL_MEDIUM", "TERRAIN_GRAVEL_SMALL", "TERRAIN_GRAVEL_TRAP", "TERRAIN_LEAVES",
        "TERRAIN_LEAVES_DEAD", "TERRAIN_MIXED_DIRT_GRASS", "TERRAIN_MIXED_GRAVEL_DIRT", "TERRAIN_MIXED_GRAVEL_GRASS", "TERRAIN_MIXED_SAND_DIRT",
        "TERRAIN_MIXED_SAND_GRASS", "TERRAIN_MIXED_SAND_GRAVEL", "TERRAIN_MUD_HARD", "TERRAIN_MUD_SOFT", "TERRAIN_PINE_NEEDLES", "TERRAIN_ROCK_BRITTLE",
        "TERRAIN_SAND_COMPACT", "TERRAIN_SAND_LOOSE", "TERRAIN_SAND_SHELL", "TERRAIN_SAND_WET", "TERRAIN_SEAWEED", "TERRAIN_SOIL", "TERRAIN_TWIGS",
        "TERRAIN_WOODCHIPS",
    ];

    private static readonly (string Key, string Category)[] Families =
    [
        ("WATER", "water"), ("SUBMERGED", "seabed"), ("CORAL", "seabed"), ("SEAWEED", "seabed"), ("SAND", "sand"), ("MUD", "mud"),
        ("GRASS", "grass"), ("LEAVES", "vegetation"), ("TWIGS", "vegetation"), ("PINE", "vegetation"), ("WOODCHIPS", "vegetation"), ("VEG", "vegetation"),
        ("BUSH", "vegetation"), ("TREE", "vegetation"), ("GRAVEL", "gravel"), ("ROCK", "rock"), ("STONE", "rock"), ("DIRT", "dirt"), ("SOIL", "dirt"),
        ("TARMAC", "road"), ("ASPHALT", "road"), ("ROAD", "road"), ("CONCRETE", "concrete"), ("PAVING", "concrete"), ("BRICK", "masonry"),
        ("TILE", "masonry"), ("PLASTER", "masonry"), ("METAL", "metal"), ("STEEL", "metal"), ("IRON", "metal"), ("WOOD", "wood"), ("GLASS", "glass"),
        ("PLASTIC", "plastic"), ("RUBBER", "plastic"), ("CARPET", "fabric"), ("CLOTH", "fabric"), ("FABRIC", "fabric"), ("LEATHER", "fabric"),
        ("PAPER", "paper"), ("CARDBOARD", "paper"), ("SNOW", "snow"), ("ICE", "snow"), ("FLESH", "organic"), ("PED", "organic"), ("CAR", "vehicle"),
        ("VEHICLE", "vehicle"), ("TRACK", "track"), ("STUNT", "track"), ("DEFORM", "deformable"), ("TERRAIN", "terrain"),
    ];

    private readonly Dictionary<ushort, string> _names;

    public SurfaceNames(IEnumerable<string> names)
    {
        _names = [];
        foreach (var name in names)
            _names.TryAdd(Id(name), name);
    }

    public int Count => _names.Count;

    public string? NameOf(ushort id) => _names.GetValueOrDefault(id);

    public string Label(ushort id) => NameOf(id) ?? $"surface_{id:x4}";

    public static uint Elf(string name)
    {
        uint h = 0;
        foreach (char c in name)
        {
            h = (h << 4) + (byte)c;
            uint g = h & 0xf0000000;
            if (g != 0) h ^= g >> 24;
            h &= ~g;
        }
        return h;
    }

    public static ushort Id(string name) => (ushort)(Base + Elf(name) % Modulus);

    public static string CategoryOf(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "unknown";
        var parts = name.ToUpperInvariant().Split('_', StringSplitOptions.RemoveEmptyEntries);
        foreach (var (key, category) in Families)
            if (parts.Contains(key)) return category;
        foreach (var (key, category) in Families)
            if (name.Contains(key, StringComparison.OrdinalIgnoreCase)) return category;
        return "other";
    }

    public static IEnumerable<string> NamesIn(string text)
    {
        if (text.Contains("<friction", StringComparison.OrdinalIgnoreCase))
            foreach (Match m in NameElement().Matches(text))
                if (IsName(m.Groups[1].Value)) yield return m.Groups[1].Value;
        foreach (Match block in MaterialsBlock().Matches(text))
            foreach (Match m in ItemElement().Matches(block.Groups[1].Value))
                if (IsName(m.Groups[1].Value)) yield return m.Groups[1].Value;
    }

    private static bool IsName(string value) => value.Length > 0 && value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');

    public static SurfaceNames Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var names = new List<string>();
        foreach (var e in index)
        {
            if (e.Kind is not (ResourceKind.Xml or ResourceKind.Text) || !e.Archive.Equals(Timecycles.CommonArchive, StringComparison.OrdinalIgnoreCase)) continue;
            string text;
            try { text = Encoding.UTF8.GetString(e.ReadAll(Path.Combine(gameRoot, e.Archive))); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { continue; }
            names.AddRange(NamesIn(text));
        }
        names.AddRange(TerrainNames);
        return new SurfaceNames(names);
    }

    [GeneratedRegex(@"<name>\s*([A-Za-z0-9_]+)\s*</name>", RegexOptions.IgnoreCase)]
    private static partial Regex NameElement();

    [GeneratedRegex(@"<PhysicsMaterials>(.*?)</PhysicsMaterials>", RegexOptions.Singleline)]
    private static partial Regex MaterialsBlock();

    [GeneratedRegex(@"<Item>\s*([A-Za-z0-9_]+)\s*</Item>")]
    private static partial Regex ItemElement();
}
