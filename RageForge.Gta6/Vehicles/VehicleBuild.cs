/* RAGEFORGE - Vehicle Build */

using System.Globalization;
using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed record VehicleBuildOptions
{
    public int Configuration { get; init; }
    public uint? BodyColour { get; init; }
    public VehicleCoat? Coat { get; init; }
    public IReadOnlyCollection<uint>? With { get; init; }
    public IReadOnlyCollection<uint>? Without { get; init; }
    public bool Wheels { get; init; } = true;
    public string? Rim { get; init; }
    public string? Tyre { get; init; }
    public float SurfaceBlend { get; init; } = 0.5f;
}

public readonly record struct WheelDisc(Vector3 Centre, float Radius, float HalfWidth);

public sealed record VehiclePiece(string Name, string Kind, uint Bone, IReadOnlyList<DecodedMesh> Meshes);

public sealed record RigJoint(string Bone, string Kind, Vector3 Pivot);

public sealed class AssembledVehicle
{
    public required string Model { get; init; }
    public required Skeleton? Skeleton { get; init; }
    public required IReadOnlyList<DecodedMesh> Body { get; init; }
    public List<VehiclePiece> Pieces { get; } = [];
    public List<string> Report { get; } = [];
    public PartLook[]? Look { get; set; }
    public VehicleConfiguration? Configuration { get; init; }
    public List<RigJoint> Rig { get; } = [];

    public IEnumerable<DecodedMesh> All => Body.Concat(Pieces.SelectMany(p => p.Meshes));
}

public sealed class VehicleModelIndex
{
    private readonly Dictionary<uint, IndexEntry> _byHash = [];
    private readonly Dictionary<ulong, IndexEntry> _byAsset = [];

    private static int Rank(string name) => name.EndsWith("_hi", StringComparison.OrdinalIgnoreCase) ? 0 : name.EndsWith("_mid", StringComparison.OrdinalIgnoreCase) ? 2 : 1;

    public static string Stem(string name)
    {
        foreach (var suffix in (string[])["_hi", "_mid"])
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return name[..^suffix.Length].ToLowerInvariant();
        return name.ToLowerInvariant();
    }

    public VehicleModelIndex(IEnumerable<IndexEntry> index)
    {
        foreach (var e in index.Where(e => e.Tag is "dr" or "ft"))
        {
            string stem = Stem(e.Name);
            uint h = Joaat.Hash(stem);
            if (!_byHash.TryGetValue(h, out var known) || Rank(e.Name) < Rank(known.Name) || Rank(e.Name) == Rank(known.Name) && e.Size > known.Size) _byHash[h] = e;
            ulong a = Murmur3.NameId(stem);
            if (!_byAsset.TryGetValue(a, out var k2) || Rank(e.Name) < Rank(k2.Name) || Rank(e.Name) == Rank(k2.Name) && e.Size > k2.Size) _byAsset[a] = e;
        }
    }

    public IndexEntry? Find(VehicleElement e) => e.Asset != 0 && _byAsset.TryGetValue(e.Asset, out var a) ? a : _byHash.GetValueOrDefault(e.Model);

    public IndexEntry? Find(uint hash) => _byHash.GetValueOrDefault(hash);

    public IndexEntry? Find(string name) => _byHash.GetValueOrDefault(Joaat.Hash(Stem(name)));
}

public static class VehicleBuild
{
    public const byte PaintedAlpha = 128;
    public const byte SurfaceAlpha = 192;
    public const float WheelFactor = 2f;
    public const float SharedWheelScale = 0.5f;

    private static readonly string[] SkipPrefixes = ["brakedisc_", "drumbrake_", "caliper_", "rim_", "tyre_"];

    public static uint BoneKey(string name) => Joaat.Hash(name.ToLowerInvariant());

    public static List<WheelDisc> WheelDiscs(RageResource r)
    {
        var result = new List<WheelDisc>();
        var sys = r.Sys;
        int n = sys.Length;
        for (int at = 0; at + 0xa0 <= n; at += 16)
        {
            if (sys[at + 0x10] != 6) continue;
            int count = r.U16(at + 0x98);
            if (count is < 1 or > 1024 || r.U16(at + 0x9a) != count) continue;
            if (r.SysOff(r.U64(at + 0x70)) is not { } kids || r.SysOff(r.U64(at + 0x78)) is not { } transforms) continue;
            if (kids + 8L * count > n || transforms + 64L * count > n) continue;
            for (int i = 0; i < count; i++)
            {
                if (r.SysOff(r.U64(kids + 8 * i)) is not { } k || k + 0x50 > n || sys[k + 0x10] != 8) continue;
                float radius = r.F32(k + 0x14), margin = r.F32(k + 0x2c);
                float ex = r.F32(k + 0x20), ey = r.F32(k + 0x24), ez = r.F32(k + 0x28);
                if (!(radius > 0.03f && radius < 5f && margin > 0 && MathF.Abs(ex - margin) < 2e-3f && MathF.Abs(ey - radius) < 2e-3f && MathF.Abs(ez - radius) < 2e-3f)) continue;
                int t = transforms + 64 * i + 48;
                var c = new Vector3(r.F32(t), r.F32(t + 4), r.F32(t + 8));
                if (float.IsFinite(c.X) && float.IsFinite(c.Y) && float.IsFinite(c.Z) && MathF.Abs(c.X) < 100 && MathF.Abs(c.Y) < 100 && MathF.Abs(c.Z) < 100)
                    result.Add(new WheelDisc(c, radius, margin));
            }
            if (result.Count > 0) break;
        }
        return result;
    }

    private static int Dominant(DecodedMesh m, int v)
    {
        if (m.Joints is not { } j || m.Weights is not { } w || 4 * v + 3 >= j.Length || 4 * v + 3 >= w.Length) return -1;
        int best = 0;
        for (int k = 1; k < 4; k++)
            if (w[4 * v + k] > w[4 * v + best]) best = k;
        return j[4 * v + best];
    }

    private static uint? BoneTag(DecodedMesh m, int v, Skeleton? own)
    {
        int j = Dominant(m, v);
        if (j < 0) return null;
        if (m.BonePalette is { } palette) return j < palette.Length ? palette[j] : null;
        return own is not null && j < own.Bones.Count ? own.Bones[j].NameHash : null;
    }

    public static int DropBones(IEnumerable<DecodedMesh> meshes, Skeleton? skeleton, IReadOnlySet<uint> hidden)
    {
        if (skeleton is null || hidden.Count == 0) return 0;
        var tags = skeleton.Bones.Where(b => hidden.Contains(BoneKey(b.Name))).Select(b => b.NameHash).ToHashSet();
        if (tags.Count == 0) return 0;
        int dropped = 0;
        foreach (var m in meshes)
        {
            if (m.Joints is null) continue;
            var keep = new List<uint>(m.Indices.Count);
            for (int k = 0; k + 2 < m.Indices.Count; k += 3)
            {
                bool gone = true;
                for (int c = 0; c < 3 && gone; c++)
                    gone = BoneTag(m, (int)m.Indices[k + c], skeleton) is { } t && tags.Contains(t);
                if (gone) { dropped++; continue; }
                keep.Add(m.Indices[k]);
                keep.Add(m.Indices[k + 1]);
                keep.Add(m.Indices[k + 2]);
            }
            m.Indices = keep;
        }
        return dropped;
    }

    public static void Transform(DecodedMesh m, Matrix4x4 t, bool flip = false)
    {
        for (int i = 0; i < m.Positions.Count; i++)
        {
            var p = Vector3.Transform(new Vector3(m.Positions[i].X, m.Positions[i].Y, m.Positions[i].Z), t);
            m.Positions[i] = new Vec3(p.X, p.Y, p.Z);
        }
        if (m.Normals is { } normals)
            for (int i = 0; i < normals.Count; i++)
            {
                var n = Vector3.TransformNormal(new Vector3(normals[i].X, normals[i].Y, normals[i].Z), t);
                n = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : n;
                normals[i] = new Vec3(n.X, n.Y, n.Z);
            }
        if (flip)
            for (int k = 0; k + 2 < m.Indices.Count; k += 3)
                (m.Indices[k + 1], m.Indices[k + 2]) = (m.Indices[k + 2], m.Indices[k + 1]);
    }

    public static void Pin(DecodedMesh m, uint? boneTag)
    {
        int n = m.Positions.Count;
        if (boneTag is not { } tag)
        {
            m.Joints = null;
            m.Weights = null;
            m.BonePalette = null;
            return;
        }
        m.Joints = new ushort[4 * n];
        var w = new byte[4 * n];
        for (int v = 0; v < n; v++) w[4 * v] = 255;
        m.Weights = w;
        m.BonePalette = [tag];
    }

    private static List<DecodedMesh>? Load(IndexEntry e, string root, TextureCatalog? catalog, out Skeleton? skeleton, out RageResource? resource)
    {
        skeleton = null;
        resource = null;
        try
        {
            resource = e.Load(Path.Combine(root, e.Archive));
            skeleton = Skeleton.Find(resource);
            return Drawable.ExtractMeshes(resource, catalog);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    public static bool IsBoat(VehicleData data, uint model)
    {
        if (!data.ModelRecords.TryGetValue(model, out var record)) return false;
        var node = record[FieldNames.Of(FieldNames.Hash("type"))];
        long? type = MetaJson.Integer(node) ?? (node is System.Text.Json.Nodes.JsonObject o ? MetaJson.Integer(o["tag"]) : null);
        return type is 9 or 10;
    }

    public static bool IsWheelMount(string name)
    {
        string n = name.ToLowerInvariant();
        if (!n.StartsWith("wheel_", StringComparison.Ordinal)) return false;
        string r = n[6..];
        if (r.EndsWith("_inr", StringComparison.Ordinal)) r = r[..^4];
        return r.Length >= 2 && r[0] is 'l' or 'r' && r[1] is 'f' or 'm' or 'r' && r[2..].All(char.IsAsciiDigit);
    }

    public static string RigKind(string bone)
    {
        string b = bone.ToLowerInvariant();
        if (b.StartsWith("door_", StringComparison.Ordinal)) return "door";
        if (b is "bonnet" or "boot" or "tailgate" || b.StartsWith("bonnet", StringComparison.Ordinal) || b.StartsWith("boot", StringComparison.Ordinal)) return "panel";
        if (IsWheelMount(b)) return "wheel";
        if (b.StartsWith("roof", StringComparison.Ordinal) || b.Contains("convertible", StringComparison.Ordinal)) return "roof";
        if (b.StartsWith("steering", StringComparison.Ordinal) || b.StartsWith("steeringwheel", StringComparison.Ordinal)) return "steering";
        if (b.StartsWith("window_", StringComparison.Ordinal)) return "window";
        return "";
    }

    public static AssembledVehicle Assemble(RageResource body, string bodyName, IReadOnlyList<DecodedMesh> bodyMeshes, VehicleLibrary library, VehicleModelIndex models, TextureCatalog? catalog, VehicleBuildOptions options)
    {
        uint model = VehicleAssembler.ModelOf(bodyName);
        var data = library.Data;
        var skeleton = Skeleton.Find(body);
        var configurations = data?.ConfigurationsOf(model).ToList() ?? [];
        var configuration = configurations.Count > 0 ? configurations[Math.Clamp(options.Configuration, 0, configurations.Count - 1)] : null;
        var result = new AssembledVehicle { Model = library.NameOf(model), Skeleton = skeleton, Body = bodyMeshes, Configuration = configuration };
        if (skeleton is not null)
            foreach (var b in skeleton.Bones)
                if (RigKind(b.Name) is { Length: > 0 } kind) result.Rig.Add(new RigJoint(b.Name, kind, b.Bind.Translation));
        if (data is null || configuration is null)
        {
            result.Report.Add("no configuration: the model is shown as stored");
            return result;
        }
        result.Report.Add(string.Create(CultureInfo.InvariantCulture, $"configuration {configurations.IndexOf(configuration)} of {configurations.Count}, {configuration.Parts.Length} parts"));
        var fit = library.Parts.Fit(model, configuration.Parts, configurations.SelectMany(c => c.Parts), options.With, options.Without);
        var bind = new Dictionary<uint, Matrix4x4>();
        var tagOf = new Dictionary<uint, uint>();
        if (skeleton is not null)
            foreach (var b in skeleton.Bones)
            {
                bind.TryAdd(BoneKey(b.Name), b.Bind);
                tagOf.TryAdd(BoneKey(b.Name), b.NameHash);
            }
        int dropped = DropBones(bodyMeshes, skeleton, fit.Hidden);
        if (dropped > 0) result.Report.Add($"{dropped} stock triangles replaced by fitted parts");
        var pending = fit.Elements.Where(x => models.Find(x.Element) is not { } e || !SkipPrefixes.Any(p => e.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToList();
        foreach (var (e, _, source) in pending.Where(x => models.Find(x.Element) is null))
            result.Report.Add($"{source}: model {(e.Asset != 0 ? e.Asset.ToString("x16", CultureInfo.InvariantCulture) : library.NameOf(e.Model))} not found");
        pending.RemoveAll(x => models.Find(x.Element) is null);
        for (int pass = 0; pass < 4 && pending.Count > 0; pass++)
        {
            var next = new List<(VehicleElement Element, bool Body, string Source)>();
            bool any = false;
            foreach (var x in pending)
            {
                if (x.Element.Bone != 0 && !bind.ContainsKey(x.Element.Bone) && !x.Body) { next.Add(x); continue; }
                var entry = models.Find(x.Element)!;
                if (Load(entry, library.GameRoot, catalog, out var own, out _) is not { } meshes) { result.Report.Add($"{entry.Name}: could not be read"); continue; }
                var t = x.Element.Bone != 0 && bind.TryGetValue(x.Element.Bone, out var m) ? m : Matrix4x4.Identity;
                uint? parent = tagOf.TryGetValue(x.Element.Bone, out var tag) ? tag : null;
                if (own is not null)
                    foreach (var b in own.Bones)
                    {
                        uint key = BoneKey(b.Name);
                        if (x.Body) bind[key] = b.Bind * t; else bind.TryAdd(key, b.Bind * t);
                        if (parent is { } p) tagOf.TryAdd(key, p);
                    }
                foreach (var mesh in meshes)
                {
                    Transform(mesh, t);
                    Pin(mesh, parent);
                }
                result.Pieces.Add(new VehiclePiece(VehicleModelIndex.Stem(entry.Name), x.Body ? "body" : "part", x.Element.Bone, meshes));
                any = true;
            }
            pending = next;
            if (!any) break;
        }
        foreach (var x in pending) result.Report.Add($"{x.Source}: the vehicle has no bone {FieldNames.Of(x.Element.Bone)}");
        result.Report.AddRange(fit.Notes);
        if (options.Wheels && !IsBoat(data, model)) Wheels(result, model, body, configuration, fit, library, models, catalog, options);
        else if (options.Wheels) result.Report.Add("a boat: no wheels are fitted");
        var paint = library.Paint;
        if (VehicleAssembler.PartsOf(bodyName, data, paint) is { } set)
        {
            var own = library.Parts.PackOf(model);
            result.Look = paint.Look(set, configuration.Parts, p => own?.Lists.GetValueOrDefault(p));
            int painted = Paint(result.All.ToList(), result.Look, set, paint, (options.BodyColour ?? configuration.BodyColour) | 0xff00_0000, options.Coat, catalog, options.SurfaceBlend);
            result.Report.Add($"{painted} meshes take the configuration's part colours{(result.Look is null ? " (part set colours only)" : "")}");
            var worn = result.All.Where(m => m.Wear is not null).ToList();
            if (worn.Count > 0) result.Report.Add($"{worn.Count} meshes take the wear layers ({worn.Count(m => m.Wear!.Mask is not null)} with the wear mask, {worn.Count(m => m.Wear!.Detail is not null)} with the layer detail, {worn.Count(m => m.Wear!.Dust is not null)} with the dust mask, {worn.Count(m => m.Wear!.Material is not null)} with the material map){(worn[0].Wear!.Levels && result.Look is { } levels ? ", part wear levels " + string.Join(' ', levels.Where(p => p.WearLevel is >= 0 and not 255).GroupBy(p => p.WearLevel).OrderBy(g => g.Key).Select(g => $"{g.Key}x{g.Count()}")) : "")}");
        }
        return result;
    }

    private static float Radius(IEnumerable<DecodedMesh> meshes) =>
        meshes.SelectMany(m => m.Positions).Select(p => MathF.Max(MathF.Abs(p.Y), MathF.Abs(p.Z))).DefaultIfEmpty(0).Max();

    private static void ScaleRim(List<DecodedMesh> meshes, Skeleton? own, float factor)
    {
        foreach (var m in meshes)
        {
            for (int v = 0; v < m.Positions.Count; v++)
            {
                float tread = 0;
                if (m.Joints is { } j && m.Weights is { } w && 4 * v + 3 < j.Length)
                {
                    int sum = w[4 * v] + w[4 * v + 1] + w[4 * v + 2] + w[4 * v + 3];
                    for (int k = 0; k < 4 && sum > 0; k++)
                    {
                        int joint = j[4 * v + k];
                        string? name = m.BonePalette is { } pal ? joint < pal.Length && own is not null ? own.Bones.FirstOrDefault(b => b.NameHash == pal[joint])?.Name : null
                            : own is not null && joint < own.Bones.Count ? own.Bones[joint].Name : null;
                        if (name is not null && name.Contains("tread_profile", StringComparison.OrdinalIgnoreCase)) tread += w[4 * v + k] / (float)sum;
                    }
                }
                float f = factor * (1 - tread) + tread;
                var p = m.Positions[v];
                m.Positions[v] = new Vec3(p.X, p.Y * f, p.Z * f);
            }
        }
    }

    private static DecodedMesh Copy(DecodedMesh m) => new()
    {
        Positions = [.. m.Positions],
        Normals = m.Normals is { } n ? [.. n] : null,
        Uvs = [.. m.Uvs.Select(u => (u.Slot, new List<Vec2>(u.Uv)))],
        Indices = [.. m.Indices],
        Colors = m.Colors,
        Colors1 = m.Colors1,
        Texture = m.Texture,
        TextureHash = m.TextureHash,
        TextureName = m.TextureName,
        TextureCutout = m.TextureCutout,
        NormalMap = m.NormalMap,
        NormalHash = m.NormalHash,
        SpecularMap = m.SpecularMap,
        MetalRoughness = m.MetalRoughness,
        Pass = m.Pass,
        Shader = m.Shader,
        TextureParams = m.TextureParams,
        TextureHashes = m.TextureHashes,
        AxisOrder = m.AxisOrder,
        Tint = m.Tint,
        Emissive = m.Emissive,
        Constants = m.Constants,
    };

    private static void Wheels(AssembledVehicle result, uint model, RageResource body, VehicleConfiguration configuration, VehicleFitting fit, VehicleLibrary library, VehicleModelIndex models, TextureCatalog? catalog, VehicleBuildOptions options)
    {
        if (result.Skeleton is not { } skeleton) return;
        IndexEntry? Pick(string? over, string prefix)
        {
            if (over is { Length: > 0 } && models.Find(over) is { } o) return o;
            foreach (uint p in configuration.Parts)
                if (library.NameOf(p) is var n && n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && models.Find(p) is { } e) return e;
            return null;
        }
        var built = new List<(string Name, List<DecodedMesh> Meshes, float Radius, Skeleton? Own)>();
        foreach (var e in new[] { Pick(options.Rim, "rim_"), Pick(options.Tyre, "tyre_") }.OfType<IndexEntry>())
            if (Load(e, library.GameRoot, catalog, out var own, out _) is { Count: > 0 } meshes)
            {
                float rr = Radius(meshes);
                built.Add((VehicleModelIndex.Stem(e.Name), meshes, rr, own));
            }
        if (built.Count == 0) { result.Report.Add("no rim or tyre in the configuration"); return; }
        float unit = built.Max(b => b.Radius), rim = built.Min(b => b.Radius);
        float factor = built.Count >= 2 && fit.RimRatio > 0 && rim > 0 && unit > rim ? Math.Clamp(fit.RimRatio * unit / rim, 0.5f, 0.97f * unit / rim) : 1f;
        if (factor != 1f)
            foreach (var b in built) ScaleRim(b.Meshes, b.Own, factor);
        foreach (var b in built)
            foreach (var m in b.Meshes)
            {
                m.Joints = null;
                m.Weights = null;
                m.BonePalette = null;
            }
        float[] outward = new float[2], wider = new float[2];
        foreach (var f in fit.WheelFits)
            for (int axle = 0; axle < 2; axle++)
                if (f.OnAxle(axle))
                {
                    outward[axle] += f.Offset + f.Spacing;
                    wider[axle] += f.Width;
                }
        var discs = WheelDiscs(body);
        var info = library.Data!.Models.GetValueOrDefault(model);
        int placed = 0, byDisc = 0;
        foreach (var bone in skeleton.Bones.Where(b => IsWheelMount(b.Name)))
        {
            string lower = bone.Name.ToLowerInvariant();
            int axle = lower[7] == 'r' ? 1 : 0;
            var pivot = bone.Bind.Translation;
            var near = discs.Where(d => MathF.Abs(d.Centre.X - pivot.X) < 0.15f && MathF.Abs(d.Centre.Y - pivot.Y) < 0.03f && MathF.Abs(d.Centre.Z - pivot.Z) < 0.03f).ToList();
            Matrix4x4 place;
            bool right;
            if (near.Count > 0)
            {
                var d = near.MaxBy(x => x.Radius);
                float s = d.Radius / unit;
                right = d.Centre.X > 0;
                float x = d.Centre.X + MathF.CopySign(outward[axle], d.Centre.X);
                float sx = d.HalfWidth > 0 ? s * (d.HalfWidth + wider[axle] / 2) / d.HalfWidth : s;
                place = Matrix4x4.CreateScale(right ? -sx : sx, s, s) * Matrix4x4.CreateTranslation(x, d.Centre.Y, d.Centre.Z);
                byDisc++;
            }
            else
            {
                if (lower.Contains("_inr", StringComparison.Ordinal)) continue;
                float scale = info.WheelScale >= 0.1f ? (axle == 1 ? info.WheelScaleRear : info.WheelScale) * WheelFactor : SharedWheelScale;
                right = lower.Length > 6 && lower[6] == 'r';
                place = Matrix4x4.CreateScale(right ? -scale : scale, scale, scale) * bone.Bind;
            }
            var meshes = new List<DecodedMesh>();
            foreach (var b in built)
                foreach (var m in b.Meshes)
                {
                    var c = Copy(m);
                    Transform(c, place, right);
                    Pin(c, bone.NameHash);
                    meshes.Add(c);
                }
            result.Pieces.Add(new VehiclePiece($"{string.Join('+', built.Select(b => b.Name))}@{bone.Name}", "wheel", BoneKey(bone.Name), meshes));
            placed++;
        }
        result.Report.Add(string.Create(CultureInfo.InvariantCulture, $"{placed} wheels ({byDisc} sized by their collision disc, the others by wheelScale {info.WheelScale:0.###}/{info.WheelScaleRear:0.###}), rim ratio {fit.RimRatio:0.###} rim factor {factor:0.###}, moved out {outward[0]:0.###}/{outward[1]:0.###}, wider {wider[0]:0.###}/{wider[1]:0.###}"));
    }

    public static byte SurfaceCode(PartLook p, float t)
    {
        int metal = (int)(p.Metal(t) * 3 + 0.5f);
        int rough = (int)(p.Rough(t) * 15 + 0.5f);
        return (byte)(SurfaceAlpha + metal * 16 + rough);
    }

    public static (float Metal, float Rough) FromCode(byte alpha) =>
        alpha < SurfaceAlpha ? (0, 0.5f) : ((alpha - SurfaceAlpha) / 16 / 3f, (alpha - SurfaceAlpha) % 16 / 15f);

    private static float Shade(DecodedMesh m)
    {
        if (m.Texture is not { Rgba.Length: >= 4 } t) return 0.5f;
        long sum = 0;
        int n = 0;
        int step = Math.Max(4, t.Rgba.Length / 4 / 4096 * 4);
        for (int o = 0; o + 3 < t.Rgba.Length; o += step) { sum += t.Rgba[o]; n++; }
        return n == 0 ? 0.5f : 1f - sum / (255f * n);
    }

    public static int Paint(IReadOnlyList<DecodedMesh> meshes, PartLook[]? look, VehiclePart[] set, VehiclePaint paint, uint bodyColour, VehicleCoat? coatOverride, TextureCatalog? catalog, float blend)
    {
        var slices = new Dictionary<(ulong, int), RageForge.Gta6.Ttpf.DecodedTexture?>();
        var tables = new Dictionary<ulong, RageForge.Gta6.Ttpf.DecodedTexture>();
        var primaryLook = look?.FirstOrDefault(p => p.IsPrimary);
        var primary = set.FirstOrDefault(p => p.Colour == VehiclePaint.PrimaryPaint);
        uint coatName = primaryLook is { Coat: not 0 } pl ? pl.Coat : primary.Coat != 0 ? primary.Coat : VehiclePaint.DefaultCoat;
        VehicleCoat? coat = coatOverride ?? (paint.Coats.TryGetValue(coatName, out var own) ? own : null);
        var surface = primaryLook is { } ps ? new VehicleSurface(ps.Surface, ps.MetalLow, ps.MetalHigh, ps.RoughLow, ps.RoughHigh, 0, ps.Ladder)
            : paint.Surfaces.TryGetValue(primary.Surface, out var s) ? s : (VehicleSurface?)null;
        var finish = VehicleAssembler.Finish(surface, coat);
        int painted = 0;
        foreach (var m in meshes)
        {
            if (m.Colors is not { } colors || colors.Length != 4 * m.Positions.Count || m.TextureParams.FirstOrDefault(p => p.Param == Drawable.PaletteSlot) is not { Hash: not 0 } palette) continue;
            float u = Shade(m);
            var tint = new byte[colors.Length];
            for (int v = 0; v < m.Positions.Count; v++)
            {
                int id = colors[4 * v + 3];
                uint colour;
                if (look is not null)
                {
                    var p = look[id];
                    if (p.IsPrimary) colour = (bodyColour & 0x00ff_ffff) | (uint)PaintedAlpha << 24;
                    else
                    {
                        uint rgb = p.Rgb & 0x00ff_ffff;
                        if (p.FromPalette && catalog is not null)
                        {
                            if (!slices.TryGetValue((palette.Hash, p.Mode), out var slice)) slices[(palette.Hash, p.Mode)] = slice = catalog.DecodeSlice(palette.Hash, (uint)p.Mode);
                            if (slice is { } sl) rgb = VehicleLookLibrary.Ramp(sl, p.Row, u);
                        }
                        colour = rgb | (uint)SurfaceCode(p, blend) << 24;
                    }
                }
                else
                {
                    var part = set[id];
                    colour = part.Colour == VehiclePaint.PrimaryPaint ? (bodyColour & 0x00ff_ffff) | (uint)PaintedAlpha << 24
                        : paint.Colours.TryGetValue(part.Colour, out uint stored) && (stored & 0x00ff_ffff) != 0 ? stored | 0xff00_0000 : bodyColour | 0xff00_0000;
                }
                BitConverter.TryWriteBytes(tint.AsSpan(4 * v, 4), colour);
            }
            m.VertexTint = tint;
            m.Tint = null;
            m.Paint = finish;
            if (look is not null && paint.Looks is { } library && catalog is not null)
            {
                RageForge.Gta6.Ttpf.DecodedTexture? Slice(int mode)
                {
                    if (mode is < 0 or >= 8) return null;
                    if (!slices.TryGetValue((palette.Hash, mode), out var found)) slices[(palette.Hash, mode)] = found = catalog.DecodeSlice(palette.Hash, (uint)mode);
                    return found;
                }
                if (!tables.TryGetValue(palette.Hash, out var table)) tables[palette.Hash] = table = VehicleWearMaps.Table(look, library, Slice, bodyColour, coats: paint.Coats);
                m.Wear = VehicleWearMaps.Maps(m, table, VehicleWearMaps.HasLevels(look), catalog);
            }
            painted++;
        }
        return painted;
    }
}
