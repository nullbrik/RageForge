/* RAGEFORGE - Weapon Assembler */

using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Weapons;

public sealed record WeaponPiece(string Name, uint Slot, IReadOnlyList<DecodedMesh> Meshes, IReadOnlyList<(string Bone, Matrix4x4 Bind)> Bones, uint Finish);

public static class WeaponAssembler
{
    public static Dictionary<uint, IndexEntry> PartModels(IEnumerable<IndexEntry> index)
    {
        var result = new Dictionary<uint, IndexEntry>();
        foreach (var e in index.Where(e => e.Category == AssetCategory.Weapons && e.Name.StartsWith("w_", StringComparison.OrdinalIgnoreCase)))
        {
            uint key = Joaat.Hash(WeaponCatalog.Stem(e.Name));
            bool hi = e.Name.EndsWith("_hi", StringComparison.OrdinalIgnoreCase);
            if (!result.TryGetValue(key, out var known) || hi && !known.Name.EndsWith("_hi", StringComparison.OrdinalIgnoreCase)) result[key] = e;
        }
        return result;
    }

    private static string[] Aliases(string key, string slot)
    {
        bool Has(string word) => key.Contains(word, StringComparison.Ordinal) || slot.Contains(word, StringComparison.Ordinal);
        if (Has("suppressor") || Has("muzzle") || Has("choke")) return ["wap_muzzle", "wap_suppressor"];
        if (Has("rail_bottom")) return ["wap_rail_front_bot", "wap_rail_bot", "wap_rail_bottom", "wap_frontgrip"];
        if (Has("rail_side")) return ["wap_rail_front_side_1", "wap_rail_front_side_2", "wap_rail_side", "wap_rail_side_1"];
        if (Has("optic") || slot == "ironsights") return ["wap_rail_optics", "wap_rail_optics_2", "wap_optic", "wap_optics", "wap_sight", "wap_sight_r", "wap_ironsight_r", "wap_rail_front_top"];
        if (Has("angledgrip") || Has("vertgrip") || Has("frontgrip") || Has("foregrip")) return ["wap_rail_adaptor_bot_01", "wap_frontgrip", "wap_rail_front_bot", "wap_rail_bot", "wap_foregrip"];
        if (Has("flashlight")) return ["wap_flashlight", "wap_rail_adaptor_side_01", "wap_rail_front_side_1", "wap_rail_front_bot", "wap_rail_bot", "wap_underbarrel"];
        if (slot is "ar_mag" or "mag") return ["wap_mag"];
        if (slot == "follower" || slot.EndsWith("_follower", StringComparison.Ordinal)) return ["wap_follower", "wpn_loc_follower_01"];
        if (slot == "ammo" || slot.StartsWith("ammo_", StringComparison.Ordinal)) return ["wap_ammo", "wpn_loc_follower_01", "wap_mag"];
        return [];
    }

    private static bool IsMount(string lower) => lower.StartsWith("wap_", StringComparison.Ordinal) || lower == "wpn_loc_follower_01";

    public static string SlotOf(string weapon, string part)
    {
        string w = WeaponCatalog.Stem(weapon), p = WeaponCatalog.Stem(part);
        string rest = p.StartsWith(w + "_", StringComparison.Ordinal) ? p[(w.Length + 1)..]
            : p.StartsWith("w_at_", StringComparison.Ordinal) ? p[5..]
            : string.Join('_', p.Split('_').Skip(4));
        int cut = rest.LastIndexOf('_');
        return cut > 0 ? rest[..cut] : rest;
    }

    public static Matrix4x4?[] Place(IReadOnlyList<(string Bone, Matrix4x4 Bind)> weapon, IReadOnlyList<(string Slot, IReadOnlyList<(string Bone, Matrix4x4 Bind)> Bones)> parts)
    {
        var points = new Dictionary<string, Matrix4x4>();
        foreach (var (bone, bind) in weapon)
            if (IsMount(bone.ToLowerInvariant())) points.TryAdd(bone.ToLowerInvariant(), bind);
        var result = new Matrix4x4?[parts.Count];
        for (int phase = 0; phase < 3; phase++)
        {
            bool progress = true;
            while (progress)
            {
                progress = false;
                for (int i = 0; i < parts.Count; i++)
                {
                    if (result[i] is not null) continue;
                    var (slot, bones) = parts[i];
                    if (phase == 1 && !bones.Any(b => IsMount(b.Bone.ToLowerInvariant()))) continue;
                    var aap = bones.FirstOrDefault(b => b.Bone.StartsWith("aap_", StringComparison.OrdinalIgnoreCase));
                    string? suffix = aap.Bone is { } a ? a.ToLowerInvariant()[4..] : null;
                    string slotLower = slot.ToLowerInvariant();
                    var wanted = new List<string>();
                    if (suffix is not null) wanted.Add("wap_" + suffix);
                    wanted.Add("wap_" + slotLower);
                    if (phase >= 1) wanted.AddRange(Aliases(suffix ?? slotLower, slotLower).Where(x => !wanted.Contains(x)));
                    string? hit = wanted.FirstOrDefault(points.ContainsKey);
                    if (hit is null) continue;
                    var own = aap.Bone is not null && Matrix4x4.Invert(aap.Bind, out var inverse) ? inverse : Matrix4x4.Identity;
                    var t = own * points[hit];
                    foreach (var (bone, bind) in bones)
                        if (IsMount(bone.ToLowerInvariant())) points.TryAdd(bone.ToLowerInvariant(), bind * t);
                    result[i] = t;
                    progress = true;
                }
            }
        }
        return result;
    }

    public static IReadOnlyList<(string Bone, Matrix4x4 Bind)> Bones(RageResource r) =>
        Skeleton.Find(r) is { } s ? [.. s.Bones.Select(b => (b.Name, b.Bind))] : [];

    public static List<DecodedMesh> Assemble(RageResource weapon, string weaponName, WeaponBuild? build, WeaponFamily family, IReadOnlyDictionary<uint, IndexEntry> models, string gameRoot, TextureCatalog? catalog, Func<uint, uint?[]?>? finish = null)
    {
        var picks = build is not null
            ? build.Parts.Select(p => (p.Slot, p.Model, p.Finish)).ToList()
            : family.Slots.Select(s => (s.Slot, s.Models[0], 0u)).ToList();
        var pieces = new List<(string Slot, IReadOnlyList<(string, Matrix4x4)> Bones, List<DecodedMesh> Meshes, uint Finish)>();
        foreach (var (_, model, look) in picks)
        {
            if (!models.TryGetValue(model, out var entry)) continue;
            try
            {
                var r = entry.Load(Path.Combine(gameRoot, entry.Archive));
                var meshes = Drawable.ExtractMeshes(r, catalog);
                if (meshes.Count > 0) pieces.Add((SlotOf(weaponName, entry.Name), Bones(r), meshes, look));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        }
        var places = Place(Bones(weapon), [.. pieces.Select(p => (p.Slot, p.Bones))]);
        var result = new List<DecodedMesh>();
        for (int i = 0; i < pieces.Count; i++)
        {
            if (places[i] is not { } t) continue;
            var colours = pieces[i].Finish != 0 ? finish?.Invoke(pieces[i].Finish) : null;
            foreach (var m in pieces[i].Meshes)
            {
                Transform(m, t);
                if (colours is { Length: > 0 } && colours[0] is { } c && (m.Texture is null || m.TextureFallback)) Tint(m, c);
                result.Add(m);
            }
        }
        return result;
    }

    private static void Tint(DecodedMesh m, uint colour)
    {
        var tint = new byte[4 * m.Positions.Count];
        for (int v = 0; v < m.Positions.Count; v++) BitConverter.TryWriteBytes(tint.AsSpan(4 * v, 4), colour | 0xff00_0000);
        m.Tint = null;
        m.VertexTint = tint;
    }

    private static void Transform(DecodedMesh m, Matrix4x4 t)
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
    }
}
