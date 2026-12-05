/* RAGEFORGE - Hair Export */

using System.Numerics;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

namespace RageForge.Gta6.Export;

public sealed record HairStrandSet(string Name, string Slot, string Placeholder, int K, Vector3[] Positions)
{
    public Vector2[] RootUv { get; init; } = [];
    public float[] Width { get; init; } = [];
    public float[] Clump { get; init; } = [];
    public float[] Variant { get; init; } = [];
    public Vector3[] Colour { get; init; } = [];
    public bool Guides { get; init; }
    public int Stored { get; init; }
    public float Share { get; init; }
    public uint Bone { get; init; }

    public int Strands => K > 0 ? Positions.Length / K : 0;
}

public sealed class HairExportOptions
{
    public float Density { get; set; } = 1;
    public int MaxStrands { get; set; }
    public bool Guides { get; set; } = true;
    public bool Settle { get; set; } = true;
    public HairContextKind Context { get; set; } = HairContextKind.Dry;
}

public sealed record HairExportResult(List<HairStrandSet> Sets, string Colliders);

public static class HairExport
{
    private const float DefaultWidth = 0.0003f;

    public static float ShareOf(Groom groom, HairExportOptions options)
    {
        float share = Math.Clamp(options.Density, 0f, 1f);
        int stored = HairGrowth.FullCount(groom);
        if (options.MaxStrands > 0 && stored > 0) share = MathF.Min(share, options.MaxStrands / (float)stored);
        return share;
    }

    public static List<HairStrandSet> Piece(Groom groom, string name, string slot, string placeholder, HairExportOptions options, StrandLook? look, HairColliders? colliders, (uint Root, uint Tip)[]? tone = null)
    {
        int k = groom.PointsPerStrand;
        var sets = new List<HairStrandSet>();
        if (k < 2) return sets;
        var guides = options.Settle && HairGrowth.Settle(groom, colliders) is { } settled ? settled : groom.Points;
        var shaped = groom with { Points = guides };
        float share = ShareOf(groom, options);
        var grown = HairGrowth.Coat(shaped, share, colliders, look?.MaterialMap);
        uint bone = groom.Bones.Length > 0 ? groom.Bones[0] : 0;
        if (grown is { Count: > 0 })
        {
            var strands = grown;
            if (look?.Context is { Styled: true } context)
            {
                var rig = new HairRig(groom, guides, grown, RootNormals(shaped));
                var styled = rig.Evaluate(guides, null, null, context);
                strands = [.. grown.Select((g, s) => g with { Points = styled.AsSpan(s * k, k).ToArray() })];
            }
            sets.Add(Build(groom, name, slot, placeholder, strands, look, tone) with { Stored = HairGrowth.FullCount(groom), Share = share, Bone = bone });
        }
        if (options.Guides || grown is not { Count: > 0 })
        {
            var single = Enumerable.Range(0, groom.Strands).Select(s => new GrownStrand(guides.AsSpan(s * k, k).ToArray(), s, s, s, Vector3.UnitX, (byte)(s & 3))).ToList();
            sets.Add(Build(groom, grown is { Count: > 0 } ? name + "_guides" : name, slot, placeholder, single, look, tone) with { Guides = grown is { Count: > 0 }, Stored = groom.Strands, Share = 1, Bone = bone });
        }
        return sets;
    }

    private static HairStrandSet Build(Groom groom, string name, string slot, string placeholder, List<GrownStrand> strands, StrandLook? look, (uint Root, uint Tip)[]? tone)
    {
        int k = groom.PointsPerStrand, n = strands.Count * k;
        var positions = new Vector3[n];
        var uv = new Vector2[n];
        var width = new float[n];
        var clump = new float[n];
        var variant = new float[n];
        var colour = look?.Colours is not null || tone is { Length: > 0 } ? new Vector3[n] : [];
        bool flatTaper = groom.Taper.Length != 16 || groom.Taper.All(t => t == 0);
        float baseWidth = groom.Width > 0 ? groom.Width : DefaultWidth;
        bool uvs = groom.RootUvs.Length == groom.Strands;
        for (int s = 0; s < strands.Count; s++)
        {
            var g = strands[s];
            var rootUv = uvs ? groom.RootUvs[g.A] * g.Weights.X + groom.RootUvs[g.B] * g.Weights.Y + groom.RootUvs[g.C] * g.Weights.Z : Vector2.Zero;
            int v = g.Variant & 3;
            for (int j = 0; j < k; j++)
            {
                int i = s * k + j;
                float along = j / (float)(k - 1);
                positions[i] = g.Points[j];
                uv[i] = rootUv;
                clump[i] = g.Clump;
                variant[i] = v;
                width[i] = look?.Parameters is { } p ? p.Ramps[v].Width(along)
                    : baseWidth * (flatTaper ? 1 - 0.6f * along : MathF.Max(groom.Taper[Math.Min((int)(along * 15), 15)] / 255f, 0.15f));
                if (colour.Length == 0) continue;
                colour[i] = look?.Colours is { } c ? Linear(c.Ramps[v].At(along)) : ToneAt(tone![g.Variant % tone.Length], along);
            }
        }
        return new HairStrandSet(name, slot, placeholder, k, positions) { RootUv = uv, Width = width, Clump = clump, Variant = variant, Colour = colour };
    }

    private static Vector3 Linear(Vector3 srgb)
    {
        static float D(float c)
        {
            c = Math.Clamp(c, 0f, 1f);
            return c < 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }
        return new Vector3(D(srgb.X), D(srgb.Y), D(srgb.Z));
    }

    private static Vector3 ToneAt((uint Root, uint Tip) tone, float t)
    {
        static Vector3 C(uint c) => new(MathF.Pow((c & 0xff) / 255f, 2.4f), MathF.Pow(((c >> 8) & 0xff) / 255f, 2.4f), MathF.Pow(((c >> 16) & 0xff) / 255f, 2.4f));
        return Vector3.Lerp(C(tone.Root), C(tone.Tip), t);
    }

    private static Vector3[] RootNormals(Groom groom)
    {
        int k = groom.PointsPerStrand;
        var normals = new Vector3[groom.Strands];
        for (int t = 0; t + 2 < groom.Roots.Length; t += 3)
        {
            int a = groom.Roots[t], b = groom.Roots[t + 1], c = groom.Roots[t + 2];
            if ((uint)a >= (uint)normals.Length || (uint)b >= (uint)normals.Length || (uint)c >= (uint)normals.Length) continue;
            var n = Vector3.Cross(groom.Points[b * k] - groom.Points[a * k], groom.Points[c * k] - groom.Points[a * k]);
            if (!float.IsFinite(n.X + n.Y + n.Z) || n.LengthSquared() < 1e-14f) continue;
            n = Vector3.Normalize(n);
            normals[a] += n;
            normals[b] += n;
            normals[c] += n;
        }
        for (int s = 0; s < normals.Length; s++) normals[s] = normals[s].LengthSquared() > 1e-12f ? Vector3.Normalize(normals[s]) : Vector3.UnitZ;
        return normals;
    }

    public static HairExportResult Character(string root, IReadOnlyList<IndexEntry> index, PedCharacter ped, HairLinks hair, HairStrandTables? tables, HairAssetSets? hairSets,
        HairBodies? bodies, TextureCatalog? catalog, ClothingLibrary? clothing, HairExportOptions options, Func<string, bool>? slotFilter = null)
    {
        var skeletons = new List<Skeleton>();
        foreach (var p in ped.Pieces)
            try { skeletons.AddRange(Skeleton.FindAll(p.Entry.Load(Path.Combine(root, p.Entry.Archive), withGfx: false))); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException) { }
        bool female = ped.Pieces.Any(p => p.Entry.Name.Contains("_fr1_", StringComparison.OrdinalIgnoreCase));
        string bodyName = female ? "ambient_femalebody" : "ambient_malebody";
        if (index.Where(e => e.Name.Equals(bodyName, StringComparison.OrdinalIgnoreCase)).MaxBy(e => e.Size) is { } body)
            try { if (Skeleton.Find(body.Load(Path.Combine(root, body.Archive), withGfx: false)) is { } b) skeletons.Add(b); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException) { }
        var bind = HairBodies.BindWorld(skeletons);
        var (pieces, note) = bodies?.For(ped) ?? ([], "no body bounds");
        var colliders = pieces.Count > 0 ? HairBodies.Evaluate(pieces, bind) : null;
        var worn = PedAssembler.WornHairStates(ped);
        var outfitColours = ped.Pieces.SelectMany(p => p.Look?.StrandColours ?? []).ToList();
        var sets = new List<HairStrandSet>();
        foreach (var piece in ped.Pieces)
        {
            string slot = PedSets.SlotOf(piece.Entry.Name);
            if (PedSets.KindOf(slot) != "hair" || slotFilter is not null && !slotFilter(slot)) continue;
            ulong asset = PedAssembler.HairAssetOf(piece, worn);
            var grooms = asset != 0 ? hair.GroomsOf(asset) : hair.GroomsOf(piece.Entry.Name);
            var tone = clothing?.HairTone(piece.Tone);
            int n = 0;
            foreach (var ge in grooms)
            {
                Groom? groom;
                try { groom = Grooms.Parse(ge.Load(Path.Combine(root, ge.Archive), withGfx: true)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException) { continue; }
                if (groom is null) continue;
                var look = PedAssembler.StrandLookOf(tables, hairSets, piece, piece.Entry.Name, groom, 0, outfitColours);
                var context = StrandContext.Resolve(tables, groom.ContextPreset, options.Context, ped.Kind == PedKind.Animal);
                var map = catalog is null ? null : PedAssembler.MaterialMapOf(tables, catalog, piece, groom);
                if (context.Styled || map is not null) look = (look ?? new StrandLook(null, null, null)) with { Context = context, MaterialMap = map };
                sets.AddRange(Piece(groom, $"{slot.Replace(' ', '_')}_{n++}", slot, piece.Entry.Name, options, look, colliders, tone));
            }
        }
        return new HairExportResult(sets, colliders is null ? note : $"{note}: {colliders.Tapers} round pieces, {colliders.Boxes} boxes");
    }
}
