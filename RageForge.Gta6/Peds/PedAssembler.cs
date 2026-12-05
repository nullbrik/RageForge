/* RAGEFORGE - Ped Assembler */

using RageForge.Gta6.Carve;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Peds;

public sealed record AssembledPed(PedCharacter Character, IReadOnlyList<IReadOnlyList<DecodedMesh>> Pieces, string? FaceSource, IReadOnlyList<Skeleton>? Skeletons = null)
{
    public IReadOnlyList<DecodedMesh> Meshes { get; } = [.. Pieces.SelectMany(p => p)];

    public int Textured => Meshes.Count(m => m.Texture is not null);

    public DecorationReport? Decorations { get; init; }
}

public static class PedAssembler
{
    public const uint MaterialMaskParam = 0x739e_3d0d;
    public const uint SpecularParam = 0xc6f4_6e79;
    public const uint MaterialIdParam = 0x8adb_8480;
    private const ulong SkinKey = 0x534b_494e_0000_0000;
    private const ulong ClothKey = 0x434c_4f54_0000_0000;
    private const int SkinTexels = 4;
    private const int ClothFloor = 48;
    private const float ClothRange = 0.62f;
    private const float RootExtent = 0.12f;
    private const float RootHeight = -0.85f;

    public const uint HairColour = 0x1e2836;
    public const ulong DetailNormalAtlas = 0xe4bb0ab707979121;
    public const ulong DetailControlAtlas = 0x3e830fd3713f2e21;
    public const uint DetailSettingsParam = 0x6022028b;
    public const uint DetailTableParam = 0xa6b9e97a;
    public const uint DetailForceParam = 0x24ffd0a6;
    public const uint FresnelParam = 0xb5fe3acb;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DecodedTexture Normal, DecodedTexture Control)?> DetailSheets = new();

    public static Action<string>? Trace { get; set; }

    private static void Mark(System.Diagnostics.Stopwatch clock, string phase)
    {
        if (Trace is not { } trace) return;
        trace($"assemble {phase} {clock.Elapsed.TotalSeconds:F2}s");
        clock.Restart();
    }

    public static AssembledPed Assemble(string gameRoot, PedCharacter character, TextureCatalog catalog, FacePresets faces, Wardrobe? wardrobe = null, ClothingLibrary? clothing = null,
        HairLinks? hair = null, SkinMaterials? skinMaterials = null, PedDecorations? decorations = null, SkinOverlays? overlays = null, PedStitches? stitches = null,
        HairStrandTables? strandTables = null, HairAssetSets? hairSets = null, PartSkins? partSkins = null, HairBodies? bodies = null, HairContextKind hairContext = HairContextKind.Dry)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var pieces = new IReadOnlyList<DecodedMesh>[character.Pieces.Count];
        var groomed = new List<RageForge.Gta6.Index.IndexEntry>?[character.Pieces.Count];
        var worn = WornHairStates(character);
        var skeletons = new List<Skeleton>[character.Pieces.Count];
        var linked = LinkedHairTone(character, clothing);
        uint linkedSet = strandTables is null ? 0 : character.Pieces.Where(p => p.Entry.Name.Contains("_hair", StringComparison.OrdinalIgnoreCase) && strandTables.ColourSet(p.Tone) is not null).Select(p => p.Tone).FirstOrDefault();
        Parallel.For(0, pieces.Length, i =>
        {
            var e = character.Pieces[i].Entry;
            skeletons[i] = [];
            try
            {
                var resource = e.Load(Path.Combine(gameRoot, e.Archive), withGfx: true);
                var meshes = Drawable.ExtractMeshes(resource, catalog);
                pieces[i] = character.Pieces[i].Slot == PedSlot.Clothing && AtRoot(meshes) ? [] : meshes;
                skeletons[i] = Skeleton.FindAll(resource);
                if (hair is not null && HairAssetOf(character.Pieces[i], worn) is var asset && (asset != 0 ? hair.GroomsOf(asset) : hair.GroomsOf(e.Name)) is { Count: > 0 } grooms)
                    groomed[i] = grooms;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
                pieces[i] = [];
            }
        });

        Mark(clock, "pieces");
        if (groomed.Any(g => g is not null))
        {
            var bind = HairBodies.BindWorld(skeletons.SelectMany(s => s));
            var colliders = bodies?.For(character) is { Pieces.Count: > 0 } body ? HairBodies.Evaluate(body.Pieces, bind) : null;
            var strandColours = character.Pieces.SelectMany(p => p.Look?.StrandColours ?? []).ToList();
            Parallel.For(0, pieces.Length, i =>
            {
                if (groomed[i] is not { } grooms) return;
                var piece = character.Pieces[i];
                var tone = clothing?.HairTone(piece.Tone) ?? linked;
                var built = new DecodedMesh?[grooms.Count];
                Parallel.For(0, grooms.Count, k =>
                {
                    var g = grooms[k];
                    Groom? groom;
                    try { groom = Grooms.Parse(g.Load(Path.Combine(gameRoot, g.Archive), withGfx: true)); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException) { return; }
                    if (groom is null) return;
                    var look = StrandLookOf(strandTables, hairSets, piece, piece.Entry.Name, groom, linkedSet, strandColours);
                    var context = StrandContext.Resolve(strandTables, groom.ContextPreset, hairContext, character.Kind == PedKind.Animal);
                    var map = MaterialMapOf(strandTables, catalog, piece, groom);
                    if (context.Styled || map is not null) look = (look ?? new StrandLook(null, null, null)) with { Context = context, MaterialMap = map };
                    built[k] = Grooms.Ribbons(groom, tone, groom.PointsPerStrand > 6 ? 6 : 1, 0.0012f, (int)(g.Offset & 0x7fffffff), look, colliders);
                });
                var strands = built.OfType<DecodedMesh>().ToList();
                if (strands.Count > 0) pieces[i] = strands;
            });
        }

        Mark(clock, "grooms");
        SkinRegions.Hide(character.Pieces, pieces);

        var (face, source) = character.Head is { } head ? faces.For(head.Name) : (null, null);
        var faceTexture = face is { } f ? catalog.Decode(f.Albedo) : null;
        var faceNormal = face is { Normal: not 0 } fn ? catalog.Decode(fn.Normal) : null;
        var skin = faceTexture is { } ft ? SkinTone(ft) : (DecodedTexture?)null;
        var cloth = new Dictionary<ulong, DecodedTexture?>();
        var decoded = new System.Collections.Concurrent.ConcurrentDictionary<ulong, DecodedTexture?>();
        DecodedTexture? DecodeOnce(ulong hash) => decoded.GetOrAdd(hash, h => catalog.Decode(h));
        if (clothing is not null)
            Parallel.For(0, pieces.Length, i =>
            {
                var piece = character.Pieces[i];
                if (piece.Slot == PedSlot.Clothing && piece.Preset != 0 && clothing.Fabric(piece.Preset) is { } fabric)
                    Fabrics(pieces[i], catalog, fabric, piece.Preset, stitches);
            });
        Mark(clock, "fabrics");

        for (int i = 0; i < pieces.Length; i++)
        {
            var slot = character.Pieces[i].Slot;
            var ramp = slot == PedSlot.Clothing ? wardrobe?.Ramp(pieces[i].SelectMany(m => m.TextureHashes)) : null;
            ulong rampKey = ramp is null ? 0 : (ulong)ramp.Aggregate(17L, (h, c) => h * 31 + c) << 1;
            var piece = character.Pieces[i];
            var skinSpec = (slot is PedSlot.Skin or PedSlot.Head) && skinMaterials?.Of(piece.Material) is { } sm ? sm : ((ulong, ulong)?)null;
            var specular = skinSpec is { } ss && ss.Item1 != 0 ? DecodeOnce(ss.Item1) : null;
            var detail = skinSpec is { } sd && sd.Item2 != 0 ? DecodeOnce(sd.Item2) : null;
            foreach (var m in pieces[i])
            {
                if (slot is PedSlot.Skin or PedSlot.Head && !m.Strands)
                {
                    m.Skin = true;
                    m.SpecularIntensity = m.Constants.TryGetValue(FresnelParam, out var fresnel) ? Math.Clamp(1 + BitConverter.UInt32BitsToSingle(fresnel[0]), 0f, 25f) : 1f;
                    if (specular is not null) m.SpecularMap = specular;
                    if (detail is not null && SkinDetail(m, catalog) is { } sheets)
                    {
                        m.SkinDetail = detail;
                        (m.SkinDetailNormal, m.SkinDetailControl) = sheets;
                    }
                }
                if (slot == PedSlot.Eyes && !m.Strands && m.Pass is not (MaterialPass.Alpha or MaterialPass.Decal))
                {
                    m.Cornea = true;
                    m.TextureCutout = false;
                    if (m.TextureParams.FirstOrDefault(p => p.Param == SpecularParam) is { Hash: not 0 } eyeSpec && catalog.Decode(eyeSpec.Hash) is { } eyeRough) m.SpecularMap = eyeRough;
                }
                if (m.Texture is not null) continue;
                if (slot == PedSlot.Head && faceTexture is { } tex)
                {
                    Apply(m, tex, face!.Value.Albedo);
                    if (faceNormal is { } n) m.NormalMap = n;
                }
                else if (slot == PedSlot.Skin && character.Pieces[i].Albedo is not 0 and var bodyAlbedo && catalog.Decode(bodyAlbedo) is { } body)
                {
                    Apply(m, body, bodyAlbedo);
                    if (character.Pieces[i].Normal is not 0 and var bodyNormal && catalog.Decode(bodyNormal) is { } normal) m.NormalMap = normal;
                }
                else if (slot == PedSlot.Skin && skin is { } s)
                    Apply(m, s, SkinKey ^ face!.Value.Albedo);
                else if (slot == PedSlot.Clothing && clothing is not null && character.Pieces[i].Preset is var preset and not 0 && clothing.Has(preset)
                    && Garment(m, catalog, clothing.ColoursOf(preset), clothing.SurfacesOf(preset), preset, cloth) is { } garment)
                    Apply(m, garment, garment.Key);
                else if (m.TextureParams.FirstOrDefault(p => p.Param == MaterialMaskParam) is { Hash: not 0 } mask)
                {
                    ulong key = ClothKey ^ mask.Hash ^ rampKey;
                    if (!cloth.TryGetValue(key, out var shade))
                        cloth[key] = shade = catalog.Decode(mask.Hash) is { } raw ? Cloth(raw, key, ramp) : null;
                    if (shade is { } c)
                        Apply(m, c, key);
                }
            }
        }
        Mark(clock, "materials");
        if (character.Kind == PedKind.Animal) partSkins?.Apply(character, pieces, catalog);
        if (overlays is not null) PaintOverlays(character, pieces, overlays, catalog);
        Mark(clock, "overlays");
        if (clothing is not null) PaintUnderHair(character, pieces, clothing, catalog);
        Mark(clock, "underhair");
        var report = decorations is null ? null : Decorate(character, pieces, catalog, decorations);
        Mark(clock, "decorations");
        return new AssembledPed(character, pieces, source, [.. skeletons.SelectMany(s => s)]) { Decorations = report };
    }

    private static int? DecorationTarget(PedCharacter character, Decoration d, int owner)
    {
        var pieces = character.Pieces;
        var slot = PedDecorations.SlotOf(d.Category);
        if (slot != DecorationSlot.None)
        {
            int byCategory = -1;
            for (int i = 0; i < pieces.Count && byCategory < 0; i++)
                if (pieces[i].Category == d.Category) byCategory = i;
            if (byCategory >= 0) return byCategory;
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                bool match = slot switch
                {
                    DecorationSlot.Head => p.Slot == PedSlot.Head,
                    DecorationSlot.BodyUpper => p.Name.StartsWith("hand_", StringComparison.OrdinalIgnoreCase),
                    _ => p.Name.StartsWith("feet_", StringComparison.OrdinalIgnoreCase),
                };
                if (match) return i;
            }
            return null;
        }
        if (owner >= 0 && (d.Category == 0 || pieces[owner].Category == d.Category)) return owner;
        if (d.Category == 0) return null;
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Category == d.Category) return i;
        return null;
    }

    private static DecorationReport Decorate(PedCharacter character, IReadOnlyList<DecodedMesh>[] pieces, TextureCatalog catalog, PedDecorations decorations)
    {
        var report = new DecorationReport();
        var names = new List<(uint Name, int Owner)>();
        for (int i = 0; i < character.Pieces.Count; i++)
            foreach (uint n in character.Pieces[i].Decorations ?? []) names.Add((n, i));
        foreach (uint n in character.Decorations ?? []) names.Add((n, -1));
        var assigned = new Dictionary<int, List<Decoration>>();
        var seen = new HashSet<uint>();
        foreach (var (name, owner) in names)
            foreach (var d in decorations.Records(name))
            {
                if (!seen.Add(d.Name) || DecorationTarget(character, d, owner) is not { } at) continue;
                if (!assigned.TryGetValue(at, out var list)) assigned[at] = list = [];
                list.Add(d);
                report.Records.Add((character.Pieces[at].Name, d.Name));
            }
        if (assigned.Count == 0) return report;
        uint? tone = decorations.SkinToneWord(character.SkinTone != 0 ? character.SkinTone : PedDecorations.DefaultSkinTone);
        var decals = new DecorationBake.Decals(catalog);
        foreach (var (i, found) in assigned)
        {
            bool skin = character.Pieces[i].Slot is PedSlot.Head or PedSlot.Skin;
            var groups = pieces[i].Where(m => m.Texture is { } t && !m.Strands && (!skin || m.Skin) && t.Rgba.Length > 0)
                .GroupBy(m => m.Texture!.Value.Rgba, ReferenceEqualityComparer.Instance).Select(g => g.ToList()).ToList();
            var added = new List<DecodedMesh>();
            foreach (var group in groups)
            {
                if (skin) added.AddRange(DecorationBake.BakeSkin(group, found, decorations, decals, tone, report));
                else DecorationBake.BakeGarment(group, found, decals, report);
            }
            if (added.Count > 0) pieces[i] = [.. pieces[i], .. added];
        }
        return report;
    }

    public static byte? SkinZone(PedPiece piece)
    {
        if (piece.Slot == PedSlot.Head) return 0;
        if (piece.Slot != PedSlot.Skin) return null;
        string name = piece.Name;
        if (name.StartsWith("hand_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("bodynipples", StringComparison.OrdinalIgnoreCase)) return 1;
        if (name.StartsWith("feet_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("bodygenitals", StringComparison.OrdinalIgnoreCase)) return 2;
        return null;
    }

    private static void PaintOverlays(PedCharacter character, IReadOnlyList<DecodedMesh>[] pieces, SkinOverlays overlays, TextureCatalog catalog)
    {
        var seen = new HashSet<uint>();
        var zones = new Dictionary<byte, List<OverlayLayer>>();
        foreach (var piece in character.Pieces)
            foreach (var (preset, opacity) in piece.Look?.Overlays ?? [])
                if (seen.Add(preset))
                    foreach (var (zone, layer) in overlays.Resolve(preset, opacity))
                    {
                        if (!zones.TryGetValue(zone, out var list)) zones[zone] = list = [];
                        list.Add(layer);
                    }
        if (zones.Count == 0) return;
        uint tone = character.Pieces.Select(p => p.Look?.SkinTone ?? 0).FirstOrDefault(t => t != 0);
        var chromophore = overlays.Chromophore(tone);
        foreach (var (zone, layers) in zones)
        {
            var groups = Enumerable.Range(0, pieces.Length).Where(i => SkinZone(character.Pieces[i]) == zone).SelectMany(i => pieces[i])
                .Where(m => !m.Strands && m.Texture is not null).GroupBy(m => m.Texture!.Value.Key);
            foreach (var group in groups)
            {
                var (painted, bumped) = SkinOverlayBake.Bake(group.First().Texture!.Value, group.First().NormalMap, [.. group], layers, chromophore, overlays.Lut, catalog.Decode);
                foreach (var m in group)
                {
                    if (painted is { } p) Apply(m, p, p.Key);
                    if (bumped is { } n) m.NormalMap = n;
                }
            }
        }
    }

    private static readonly string[] BodyHair = ["bodyhair", "genital", "armpit", "leghair", "chesthair"];

    private static void PaintUnderHair(PedCharacter character, IReadOnlyList<DecodedMesh>[] pieces, ClothingLibrary clothing, TextureCatalog catalog)
    {
        var paints = new List<HairPaint>();
        foreach (var piece in character.Pieces)
        {
            if (piece.Tone == 0 || BodyHair.Any(w => piece.Name.Contains(w, StringComparison.OrdinalIgnoreCase))) continue;
            string name = piece.Name.ToLowerInvariant();
            if (name.EndsWith("_full", StringComparison.Ordinal)) name = name[..^5];
            uint set = piece.Look is { LayerSet: not 0 } look ? look.LayerSet : RageForge.Core.Hashing.Joaat.Hash(name);
            paints.AddRange(clothing.UnderPaints(set, piece.Tone, 0));
        }
        if (paints.Count == 0) return;
        var heads = Enumerable.Range(0, pieces.Length).Where(i => character.Pieces[i].Slot == PedSlot.Head).SelectMany(i => pieces[i])
            .Where(m => !m.Strands && m.Texture is not null).GroupBy(m => m.Texture!.Value.Key);
        foreach (var group in heads)
            if (HairUnderPaint.Bake(group.First().Texture!.Value, [.. group], paints, catalog.Decode) is { } painted)
                foreach (var m in group)
                    Apply(m, painted, painted.Key);
    }

    private static (DecodedTexture Normal, DecodedTexture Control)? SkinDetail(DecodedMesh m, TextureCatalog catalog)
    {
        if (!m.Constants.TryGetValue(DetailSettingsParam, out var settings)) return null;
        var values = new System.Numerics.Vector4(BitConverter.UInt32BitsToSingle(settings[0]), BitConverter.UInt32BitsToSingle(settings[1]), BitConverter.UInt32BitsToSingle(settings[2]), BitConverter.UInt32BitsToSingle(settings[3]));
        if (values.X <= 0 && values.Y <= 0) return null;
        m.SkinDetailSettings = values;
        var table = m.Constants.TryGetValue(DetailTableParam, out var t) ? t : new uint[4];
        float force = m.Constants.TryGetValue(DetailForceParam, out var f) ? BitConverter.UInt32BitsToSingle(f[0]) : -1f;
        var slices = new uint[16];
        for (int r = 0; r < 16; r++)
            slices[r] = force >= 0 ? (uint)force : ((table[0] >> (2 * r)) & 3) | (((table[1] >> (2 * r)) & 3) << 2) | (((table[2] >> (2 * r)) & 3) << 4);
        string key = string.Join(",", slices);
        return DetailSheets.GetOrAdd(key, _ =>
        {
            var normal = Sheet(catalog, DetailNormalAtlas, slices, 0x5348_454e_0000_0000UL ^ RageForge.Core.Hashing.Joaat.Hash(key));
            var control = Sheet(catalog, DetailControlAtlas, slices, 0x5348_4543_0000_0000UL ^ RageForge.Core.Hashing.Joaat.Hash(key));
            return normal is { } n && control is { } c ? (n, c) : ((DecodedTexture, DecodedTexture)?)null;
        });
    }

    private static DecodedTexture? Sheet(TextureCatalog catalog, ulong atlas, uint[] slices, ulong key)
    {
        if (catalog.DecodeSlices(atlas, slices) is not { } tiles) return null;
        uint w = 0, h = 0;
        byte[]? sheet = null;
        for (int r = 0; r < 16; r++)
        {
            if (!tiles.TryGetValue(slices[r], out var tile)) return null;
            if (sheet is null)
            {
                (w, h) = (tile.Width, tile.Height);
                sheet = new byte[16 * w * h * 4];
            }
            if (tile.Width != w || tile.Height != h) return null;
            int cx = r % 4, cy = r / 4;
            for (int y = 0; y < h; y++)
                Array.Copy(tile.Rgba, y * w * 4, sheet, ((cy * h + y) * 4 * w + cx * w) * 4, w * 4);
        }
        return sheet is null ? null : new DecodedTexture { Rgba = sheet, Width = 4 * w, Height = 4 * h, Mip = 0, Key = key };
    }

    public static List<uint> WornHairStates(PedCharacter character)
    {
        var wanted = new List<uint>();
        foreach (var p in character.Pieces)
            foreach (uint state in PedSets.HairStatesWorn(PedSets.ItemWord(p.Entry.Name), p.Look?.State ?? 0))
                if (!wanted.Contains(state)) wanted.Add(state);
        return wanted;
    }

    public static ulong HairAssetOf(PedPiece piece, IReadOnlyList<uint> wornStates)
    {
        if (piece.Look is not { StateAssets.Count: > 0 } look) return 0;
        foreach (uint state in wornStates)
            foreach (var (name, guid) in look.StateAssets)
                if (name == state) return guid;
        return 0;
    }

    public static StrandMaterialMap? MaterialMapOf(HairStrandTables? tables, TextureCatalog catalog, PedPiece piece, Groom groom)
    {
        ulong hash = piece.Look is { MaterialMapPreset: not 0 } look && tables?.MaterialMapTexture(look.MaterialMapPreset) is { } name
            ? RageForge.Core.Hashing.Murmur3.NameId(name.ToLowerInvariant())
            : groom.MaterialMap;
        return hash == 0 ? null : StrandMaterialMap.Of(catalog.Decode(hash));
    }

    public static StrandLook? StrandLookOf(HairStrandTables? tables, HairAssetSets? sets, PedPiece piece, string placeholder, Groom groom, uint linkedSet = 0, IReadOnlyList<(uint Category, uint ColourSet)>? outfitColours = null)
    {
        if (tables is null) return null;
        string name = placeholder.ToLowerInvariant();
        var asset = sets?.Of(RageForge.Core.Hashing.Murmur3.NameId(name));
        string slot = name.Contains("eyebrow") || name.Contains("brows") ? "Brows" : name.Contains("lash") ? "Lashes" : name.Contains("beard") ? "Beard" : name.Contains("bodyhair") ? "BodyHair" : "Default";
        uint outfitSet = piece.Category != 0 && outfitColours?.FirstOrDefault(c => c.Category == piece.Category) is { ColourSet: not 0 } oc ? oc.ColourSet : 0;
        var colours = (outfitSet != 0 ? tables.ColourSet(outfitSet) : null) ?? (piece.Look is { HairColourSet: not 0 } own ? tables.ColourSet(own.HairColourSet) : null)
            ?? tables.ColourSet(piece.Tone) ?? (asset is { Colour: not 0 } a ? tables.ColourSet(a.Colour) : null) ?? (linkedSet != 0 ? tables.ColourSet(linkedSet) : null);
        string? fallback = slot switch { "Brows" => "Eyebrows_MidGloss_000", "Lashes" => "Eyelashes_HighGloss_002", "Default" => "Long_HighGloss_000", _ => null };
        var parameters = (asset is { Parameter: not 0 } p ? tables.ParameterSet(p.Parameter) : null) ?? (fallback is null ? null : tables.ParameterSet(HairStrandTables.NameHash(fallback)));
        var lod = tables.LodPreset(groom.LodPreset) ?? tables.LodPreset(slot);
        return colours is null && parameters is null ? null : new StrandLook(colours, parameters, lod);
    }

    private static (uint Root, uint Tip)[] LinkedHairTone(PedCharacter character, ClothingLibrary? clothing)
    {
        if (clothing is null) return [(HairColour, HairColour)];
        foreach (var piece in character.Pieces)
        {
            string name = piece.Entry.Name;
            if (!name.Contains("_hair", StringComparison.OrdinalIgnoreCase) || name.Contains("bodyhair", StringComparison.OrdinalIgnoreCase)) continue;
            if (clothing.HairTone(piece.Tone) is not { Length: > 0 } tone) continue;
            uint root = tone[0].Root, linear = 0;
            for (int c = 0; c < 3; c++)
                linear |= (uint)(MathF.Pow(((root >> (8 * c)) & 0xff) / 255f, 1.1f) * 255 + 0.5f) << (8 * c);
            return [(linear, linear)];
        }
        return [(HairColour, HairColour)];
    }

    private static bool AtRoot(List<DecodedMesh> meshes)
    {
        var points = meshes.SelectMany(m => m.Positions).ToList();
        if (points.Count == 0) return false;
        float minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
        float minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        float minZ = points.Min(p => p.Z), maxZ = points.Max(p => p.Z);
        float extent = MathF.Max(maxX - minX, MathF.Max(maxY - minY, maxZ - minZ));
        return extent < RootExtent && (minZ + maxZ) * 0.5f < RootHeight && MathF.Abs(minX + maxX) * 0.5f < RootExtent;
    }

    private static void Apply(DecodedMesh m, DecodedTexture texture, ulong key)
    {
        m.Texture = texture;
        m.TextureHash = key;
        m.TextureCutout = false;
        m.TextureFallback = false;
    }

    public static DecodedTexture SkinTone(DecodedTexture face)
    {
        int w = (int)face.Width, h = (int)face.Height;
        var r = new List<byte>();
        var g = new List<byte>();
        var b = new List<byte>();
        for (int y = h * 2 / 10; y < h * 4 / 10; y++)
            for (int x = w * 3 / 10; x < w * 7 / 10; x++)
            {
                int o = 4 * (y * w + x);
                r.Add(face.Rgba[o]);
                g.Add(face.Rgba[o + 1]);
                b.Add(face.Rgba[o + 2]);
            }
        byte Median(List<byte> v)
        {
            if (v.Count == 0) return 160;
            v.Sort();
            return v[v.Count / 2];
        }
        var rgba = new byte[4 * SkinTexels * SkinTexels];
        byte mr = Median(r), mg = Median(g), mb = Median(b);
        for (int k = 0; k < SkinTexels * SkinTexels; k++)
        {
            rgba[4 * k] = mr;
            rgba[4 * k + 1] = mg;
            rgba[4 * k + 2] = mb;
            rgba[4 * k + 3] = 255;
        }
        return new DecodedTexture { Rgba = rgba, Width = SkinTexels, Height = SkinTexels, Mip = 0, Key = SkinKey ^ face.Key };
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, (float Rough, float Metal)> TileMeans = new();

    private static (float Rough, float Metal)? TileMean(TextureCatalog catalog, ulong map)
    {
        if (map == 0) return null;
        if (TileMeans.TryGetValue(map, out var known)) return known;
        if (catalog.Decode(map) is not { } t || t.Rgba.Length < 4) return null;
        double r = 0, b = 0;
        int n = t.Rgba.Length / 4;
        for (int o = 0; o < t.Rgba.Length; o += 4)
        {
            r += t.Rgba[o];
            b += t.Rgba[o + 2];
        }
        var mean = ((float)(r / n / 255), (float)(b / n / 255));
        TileMeans[map] = mean;
        return mean;
    }

    private static (float Rough, float Metal) SurfaceOf(SubSurface s, TextureCatalog catalog)
    {
        var mean = TileMean(catalog, s.MaterialMap);
        float rough = Math.Clamp((mean?.Rough ?? 0.5f) * s.RoughnessMultiplier, 0f, 1f);
        float metal = s.MetalFromMap && mean is { } mm ? mm.Metal : s.Metallic;
        return (rough, Math.Clamp(metal, 0f, 1f));
    }

    public const uint HardAlphaParam = 0xe943_7406;
    public const uint SheenBlendParam = 0x803a_49c2;
    public const uint SheenColourParam = 0x574b_9ecb;
    public const uint SheenRoughnessParam = 0xa199_7d41;
    private const float SheenFallbackRoughness = 0.55f;
    private static readonly string[] ClothingShaderNames =
    [
        .. new[] { "", "_alpha", "_alpha_blendshape", "_alpha_secmo", "_anisotropy_alpha", "_anisotropy_sheen", "_anisotropy_sheen_secmo", "_blendshape", "_blendshape_cutout", "_cutout", "_cutout_secmo",
            "_diffraction", "_diffraction_secmo", "_emissive", "_emissive_secmo", "_iridescence", "_iridescence_alpha", "_iridescence_alpha_secmo", "_iridescence_secmo", "_retroreflection",
            "_retroreflection_secmo", "_secmo" }.Select(v => "ped_standard_muv" + v),
        "ped_standard_lod_muv", "ped_standard_lod_muv_alpha", "ped_standard_lod_muv_cutout",
    ];
    private static readonly HashSet<uint> CutoutShaders = [.. ClothingShaderNames.Where(n => n.Contains("cutout", StringComparison.Ordinal)).Select(RageForge.Core.Hashing.Joaat.Hash)];
    private static readonly HashSet<uint> GlassShaders = [.. ClothingShaderNames.Where(n => n.Contains("_alpha", StringComparison.Ordinal)).Select(RageForge.Core.Hashing.Joaat.Hash)];
    private static readonly HashSet<uint> SheenShaders = [.. ClothingShaderNames.Where(n => n.Contains("sheen", StringComparison.Ordinal)).Select(RageForge.Core.Hashing.Joaat.Hash)];

    private static GarmentKind KindOf(uint shader) => CutoutShaders.Contains(shader) ? GarmentKind.Cutout : GlassShaders.Contains(shader) ? GarmentKind.Glass : GarmentKind.Opaque;

    private static float? ConstantOf(DecodedMesh m, uint name, int index = 0) =>
        m.Constants.TryGetValue(name, out var v) && index < v.Length ? BitConverter.UInt32BitsToSingle(v[index]) : null;

    private static void Fabrics(IReadOnlyList<DecodedMesh> meshes, TextureCatalog catalog, GarmentFabric fabric, uint preset, PedStitches? stitches)
    {
        static ulong HashOf(DecodedMesh m, uint param) => m.TextureParams.FirstOrDefault(p => p.Param == param).Hash;
        foreach (var group in meshes.Where(m => m.Texture is null && !m.Strands).GroupBy(m => (Spec: HashOf(m, SpecularParam), Shade: HashOf(m, MaterialMaskParam), Ids: HashOf(m, MaterialIdParam))))
        {
            var (spec, shade, ids) = group.Key;
            if (spec == 0 && shade == 0) continue;
            var parts = group.Select(m => new GarmentPart(m, KindOf(m.Shader), ConstantOf(m, HardAlphaParam) ?? 0f)).ToList();
            var normal = parts.Select(p => p.Mesh.NormalMap).FirstOrDefault(n => n is not null);
            uint shape = RageForge.Core.Hashing.Joaat.Hash($"{preset},{parts.Count},{parts.Sum(p => p.Mesh.Positions.Count)},{parts.Sum(p => p.Mesh.Indices.Count)},{string.Join(",", parts.Select(p => (int)p.Kind))},{normal?.Key ?? 0}");
            ulong key = ClothKey ^ 0x0046_4200_0000_0000UL ^ spec ^ (shade * 7) ^ (ids * 31) ^ ((ulong)shape << 13);
            var shadeTexture = shade != 0 ? catalog.Decode(shade) : null;
            if (GarmentBake.Bake(catalog, fabric, parts, spec != 0 ? catalog.Decode(spec) : null, shadeTexture, shadeTexture, ids != 0 ? catalog.Decode(ids) : null, stitches, normal, key) is not { } result)
                continue;
            var weave = result.WeaveMap != 0 ? catalog.Decode(result.WeaveMap) : null;
            foreach (var part in parts)
            {
                var m = part.Mesh;
                Apply(m, result.Colour, key);
                m.TextureCutout = part.Kind == GarmentKind.Cutout;
                m.Tint = null;
                m.VertexTint = null;
                m.MetalRoughness = result.Surface;
                if (result.Normal is { } n) m.NormalMap = n;
                if (weave is not null)
                {
                    m.Weave = weave;
                    m.WeaveSettings = result.Weave;
                }
                if (!SheenShaders.Contains(m.Shader)) continue;
                var colour = fabric.SheenColour is { } sc
                    ? new System.Numerics.Vector3(GarmentBake.ToLinear((sc & 0xff) / 255f), GarmentBake.ToLinear(((sc >> 8) & 0xff) / 255f), GarmentBake.ToLinear(((sc >> 16) & 0xff) / 255f))
                    : new System.Numerics.Vector3(ConstantOf(m, SheenColourParam) ?? 1f, ConstantOf(m, SheenColourParam, 1) ?? 1f, ConstantOf(m, SheenColourParam, 2) ?? 1f);
                float blend = Math.Clamp(fabric.SheenBlend ?? ConstantOf(m, SheenBlendParam) ?? 0.5f, 0f, 1f);
                m.Sheen = new System.Numerics.Vector4(colour, blend);
                m.SheenRoughness = Math.Clamp(fabric.SheenRoughness ?? ConstantOf(m, SheenRoughnessParam) ?? SheenFallbackRoughness, 0.08f, 1f);
            }
        }
    }

    private static DecodedTexture? Garment(DecodedMesh m, TextureCatalog catalog, uint?[] colours, SubSurface[]? surfaces, uint preset, Dictionary<ulong, DecodedTexture?> cache)
    {
        ulong shadeHash = m.TextureParams.FirstOrDefault(p => p.Param == SpecularParam).Hash;
        if (shadeHash == 0) shadeHash = m.TextureParams.FirstOrDefault(p => p.Param == MaterialMaskParam).Hash;
        ulong idsHash = m.TextureParams.FirstOrDefault(p => p.Param == MaterialIdParam).Hash;
        if (shadeHash == 0) return null;
        uint fallback = colours.FirstOrDefault(c => c is not null) ?? 0x808080u;
        uint ColourOf(int sub) => colours[Math.Clamp(sub, 0, colours.Length - 1)] ?? colours[0] ?? fallback;
        if (idsHash == 0 && m.Colors is { } raw && raw.Length == 4 * m.Positions.Count)
        {
            var tint = new byte[raw.Length];
            for (int v = 0; v < m.Positions.Count; v++)
                BitConverter.TryWriteBytes(tint.AsSpan(4 * v, 4), ColourOf((raw[4 * v + 1] - 2) / 4) | 0xff00_0000);
            m.Tint = null;
            m.VertexTint = tint;
        }
        ulong key = ClothKey ^ shadeHash ^ (idsHash * 31) ^ ((ulong)preset << 17) ^ (idsHash == 0 ? 1UL : 0UL);
        if (cache.TryGetValue(key, out var known))
        {
            if (cache.TryGetValue(key ^ 0x4d52_0000_0000_0000UL, out var knownMr)) m.MetalRoughness = knownMr;
            return known;
        }
        DecodedTexture? result = null;
        var subs = surfaces?.Select(s => SurfaceOf(s, catalog)).ToArray();
        if (catalog.Decode(shadeHash) is { } shade)
        {
            var ids = idsHash != 0 ? catalog.Decode(idsHash) : null;
            var rgba = new byte[shade.Rgba.Length];
            var mr = subs is null ? null : new byte[shade.Rgba.Length];
            for (int y = 0, o = 0; y < shade.Height; y++)
                for (int x = 0; x < shade.Width; x++, o += 4)
                {
                    float g = shade.Rgba[o + 1] / 125f;
                    uint c = 0xffffff;
                    int sub = 0;
                    if (ids is { } id)
                    {
                        int ix = (int)(x * id.Width / shade.Width), iy = (int)(y * id.Height / shade.Height);
                        sub = Math.Clamp((id.Rgba[4 * (iy * (int)id.Width + ix)] * 63 + 127) / 255, 0, 7);
                        c = ColourOf(sub);
                    }
                    if (mr is not null && subs is not null)
                    {
                        var (rough, metal) = subs[sub];
                        mr[o] = 255;
                        mr[o + 1] = (byte)(rough * 255 + 0.5f);
                        mr[o + 2] = (byte)(metal * 255 + 0.5f);
                        mr[o + 3] = 255;
                    }
                    else if (m.VertexTint is null)
                    {
                        c = fallback;
                    }
                    rgba[o] = (byte)Math.Min(255f, (c & 0xff) * g);
                    rgba[o + 1] = (byte)Math.Min(255f, ((c >> 8) & 0xff) * g);
                    rgba[o + 2] = (byte)Math.Min(255f, ((c >> 16) & 0xff) * g);
                    rgba[o + 3] = 255;
                }
            result = new DecodedTexture { Rgba = rgba, Width = shade.Width, Height = shade.Height, Mip = 0, Key = key };
            if (mr is not null)
            {
                var mrKey = key ^ 0x4d52_0000_0000_0000UL;
                if (!cache.TryGetValue(mrKey, out var mrTexture)) cache[mrKey] = mrTexture = new DecodedTexture { Rgba = mr, Width = shade.Width, Height = shade.Height, Mip = 0, Key = mrKey };
                m.MetalRoughness = mrTexture;
            }
        }
        cache[key] = result;
        return result;
    }

    public static DecodedTexture Cloth(DecodedTexture mask, ulong key, uint[]? ramp = null)
    {
        var rgba = new byte[mask.Rgba.Length];
        for (int o = 0; o + 3 < rgba.Length; o += 4)
        {
            if (ramp is { Length: > 0 })
            {
                uint c = ramp[mask.Rgba[o + 1] * (ramp.Length - 1) / 255];
                BitConverter.TryWriteBytes(rgba.AsSpan(o, 4), c | 0xff00_0000);
                continue;
            }
            byte v = (byte)Math.Clamp(ClothFloor + mask.Rgba[o + 1] * ClothRange, 0, 255);
            rgba[o] = v;
            rgba[o + 1] = v;
            rgba[o + 2] = v;
            rgba[o + 3] = 255;
        }
        return new DecodedTexture { Rgba = rgba, Width = mask.Width, Height = mask.Height, Mip = 0, Key = key };
    }
}
