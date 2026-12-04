/* RAGEFORGE - Vehicle Plates */

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed record PlateDefinition(uint Name, ulong Albedo, ulong Normal, ulong FontAtlas, ulong FontNormal, int DigitStart, int LetterStart, int GlyphCount, int AtlasRows);

public sealed record WindowTint(uint Name, uint Colour);

public sealed class VehiclePlates
{
    public const uint PlateStruct = 0xaf8b78f0;
    public const uint WindowTintStruct = 0xef71c095;
    public const uint Background = 0x48d0ceca;
    public const uint Fonts = 0x2b002c56;
    public const uint TextureAlbedo = 0x5d97c6ec;
    public const uint TextureNormal = 0xaa94cf1f;
    public const uint DigitStart = 0xff7488b5;
    public const uint LetterStart = 0x3e9dae19;
    public const uint GlyphCount = 0xaefc30ed;
    public const uint AtlasRows = 0xd5eb6c2a;
    public const uint TintColour = 0x5bdc13e3;
    public const ulong Placeholder = 0x5d7a3a87cc19967dUL;
    public const uint DefaultPlate = 0xe4df46d5;

    public required IReadOnlyList<PlateDefinition> Plates { get; init; }
    public required IReadOnlyList<WindowTint> WindowTints { get; init; }

    private static string K(uint h) => FieldNames.Of(h);
    private static string K(string name) => FieldNames.Of(FieldNames.Hash(name));

    private static void Read(MetaJson json, ConcurrentDictionary<uint, PlateDefinition> plates, ConcurrentDictionary<uint, WindowTint> tints)
    {
        foreach (var p in json.All(PlateStruct))
        {
            uint name = MetaJson.U(p[K("name")]) ?? 0;
            if (name == 0 || p[K(Background)] is not JsonObject bg || (MetaJson.U64Of(bg[K(TextureAlbedo)]) ?? 0) is not (> 0 and var albedo)) continue;
            var font = MetaJson.Items(p[K(Fonts)]).FirstOrDefault() as JsonObject;
            int I(uint h) => (int)(MetaJson.Integer(p[K(h)]) ?? 0);
            plates.TryAdd(name, new PlateDefinition(name, albedo, MetaJson.U64Of(bg[K(TextureNormal)]) ?? 0,
                MetaJson.U64Of(font?[K(TextureAlbedo)]) ?? 0, MetaJson.U64Of(font?[K(TextureNormal)]) ?? 0,
                I(DigitStart), Math.Max(10, I(LetterStart)), Math.Max(36, I(GlyphCount)), Math.Clamp(I(AtlasRows), 1, 8)));
        }
        foreach (var w in json.All(WindowTintStruct))
            if (MetaJson.U(w[K("name")]) is { } name and not 0)
                tints.TryAdd(name, new WindowTint(name, MetaJson.U(w[K(TintColour)]) ?? 0));
    }

    public static VehiclePlates Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var plates = new ConcurrentDictionary<uint, PlateDefinition>();
        var tints = new ConcurrentDictionary<uint, WindowTint>();
        byte[] a = BitConverter.GetBytes(PlateStruct), b = BitConverter.GetBytes(WindowTintStruct);
        Parallel.ForEach(index.Where(e => e.Archive is "data.rpf" or "packs.rpf" && (e.Kind == ResourceKind.Pso || e.Kind == ResourceKind.Resource && e.Sub == "7a")), e =>
        {
            try
            {
                if (e.Kind == ResourceKind.Pso)
                {
                    var data = e.ReadAll(Path.Combine(gameRoot, e.Archive));
                    if ((data.AsSpan().IndexOf(a) >= 0 || data.AsSpan().IndexOf(b) >= 0) && PsoFile.Parse(data) is { } pso) Read(new MetaJson(pso), plates, tints);
                }
                else
                {
                    var r = e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false);
                    if (r.Sys.AsSpan().IndexOf(a) >= 0 || r.Sys.AsSpan().IndexOf(b) >= 0) Read(new MetaJson(new MetaReader(r)), plates, tints);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or FormatException) { }
        });
        return new VehiclePlates
        {
            Plates = [.. plates.Values.OrderBy(p => p.Name == DefaultPlate ? 0 : 1).ThenBy(p => p.Name)],
            WindowTints = [.. tints.Values.OrderBy(t => t.Name)],
        };
    }

    public static int Apply(IEnumerable<DecodedMesh> meshes, PlateDefinition plate, TextureCatalog catalog)
    {
        if (catalog.Decode(plate.Albedo) is not { } albedo) return 0;
        var normal = plate.Normal != 0 ? catalog.Decode(plate.Normal) : null;
        int n = 0;
        foreach (var m in meshes)
        {
            if (!m.TextureParams.Any(p => p.Hash == Placeholder) && m.TextureHash != Placeholder) continue;
            m.Texture = albedo;
            m.TextureFallback = false;
            if (normal is not null) m.NormalMap = normal;
            n++;
        }
        return n;
    }
}
