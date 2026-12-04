/* RAGEFORGE - OBJ And MTL Writer */

using System.Globalization;
using System.Text;

namespace RageForge.Gta5.Writers;

public sealed record ObjExport(string Obj, string Mtl, IReadOnlyDictionary<string, byte[]> Textures);

public static class ObjWriter
{
    public static ObjExport Write(IReadOnlyList<GltfMesh> meshes, IReadOnlyList<GltfMaterial> materials, string baseName)
    {
        var ci = CultureInfo.InvariantCulture;
        string mtlName = GltfWriter.SafeName(baseName) + ".mtl";
        var obj = new StringBuilder();
        var mtl = new StringBuilder();
        var textures = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        obj.Append("mtllib ").AppendLine(mtlName);

        var materialNames = new string[materials.Count];
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < materials.Count; i++)
        {
            var m = materials[i];
            string name = Unique(Token(m.Name.Length > 0 ? m.Name : $"material_{i}"), used);
            materialNames[i] = name;
            mtl.Append("newmtl ").AppendLine(name);
            var kd = m.Pbr?.BaseColorFactor ?? System.Numerics.Vector4.One;
            mtl.AppendLine(string.Format(ci, "Kd {0} {1} {2}", kd.X, kd.Y, kd.Z));
            mtl.AppendLine("Ks 0 0 0");
            mtl.AppendLine(string.Format(ci, "Ns {0}", (1 - Math.Clamp(m.Pbr?.Roughness ?? 1, 0, 1)) * 1000));
            if (m.Pbr is { } pbr)
            {
                if (pbr.MetallicRoughnessPng is null) mtl.AppendLine(string.Format(ci, "Pm {0}", Math.Clamp(pbr.Metallic, 0, 1)));
                if (pbr.MetallicRoughnessPng is null) mtl.AppendLine(string.Format(ci, "Pr {0}", Math.Clamp(pbr.Roughness, 0, 1)));
                if (pbr.Emissive is { } e && pbr.EmissivePng is not null) mtl.AppendLine(string.Format(ci, "Ke {0} {1} {2}", e.X, e.Y, e.Z));
                if (pbr.Ior is { } ior) mtl.AppendLine(string.Format(ci, "Ni {0}", ior));
            }
            if (m.Alpha != GltfAlpha.Opaque) mtl.AppendLine("d 1");
            void Map(string key, byte[]? png, string suffix)
            {
                if (png is null) return;
                string file = $"{name}{suffix}.png";
                textures[file] = png;
                mtl.Append(key).Append(' ').AppendLine(file);
            }
            Map("map_Kd", m.BaseColorPng, "_d");
            if (m.Alpha != GltfAlpha.Opaque && m.BaseColorPng is not null) mtl.Append("map_d ").AppendLine($"{name}_d.png");
            Map("map_Bump", m.NormalPng, "_n");
            Map("map_Ks", m.Pbr?.SpecularPng, "_s");
            Map("map_Ke", m.Pbr?.EmissivePng, "_e");
            mtl.AppendLine();
        }

        int vBase = 1;
        var meshNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mesh in meshes)
        {
            obj.Append("o ").AppendLine(Unique(Token(mesh.Name), meshNames));
            foreach (var p in mesh.Positions)
                obj.AppendLine(string.Format(ci, "v {0} {1} {2}", p.X, p.Z, -p.Y));
            bool uv = mesh.Uv is { } t && t.Length == mesh.Positions.Length;
            bool normals = mesh.Normals is { } n && n.Length == mesh.Positions.Length;
            if (uv)
                foreach (var t2 in mesh.Uv!)
                    obj.AppendLine(string.Format(ci, "vt {0} {1}", t2.X, 1 - t2.Y));
            if (normals)
                foreach (var n2 in mesh.Normals!)
                    obj.AppendLine(string.Format(ci, "vn {0} {1} {2}", n2.X, n2.Z, -n2.Y));
            if (mesh.Material >= 0 && mesh.Material < materials.Count)
                obj.Append("usemtl ").AppendLine(materialNames[mesh.Material]);
            for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
            {
                obj.Append('f');
                for (int k = 0; k < 3; k++)
                {
                    long v = vBase + mesh.Indices[i + k];
                    obj.Append(' ').Append(v.ToString(ci));
                    if (uv || normals) obj.Append('/').Append(uv ? v.ToString(ci) : "");
                    if (normals) obj.Append('/').Append(v.ToString(ci));
                }
                obj.AppendLine();
            }
            vBase += mesh.Positions.Length;
        }
        return new ObjExport(obj.ToString(), mtl.ToString(), textures);
    }

    public static void Save(ObjExport export, string objPath)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(objPath))!;
        Directory.CreateDirectory(dir);
        File.WriteAllText(objPath, export.Obj, new UTF8Encoding(false));
        string mtlName = export.Obj.Split('\n', 2)[0]["mtllib ".Length..].Trim();
        File.WriteAllText(Path.Combine(dir, mtlName), export.Mtl, new UTF8Encoding(false));
        foreach (var (file, png) in export.Textures)
            File.WriteAllBytes(Path.Combine(dir, file), png);
    }

    private static string Token(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name) sb.Append(char.IsWhiteSpace(c) || c == '#' ? '_' : c);
        return sb.Length == 0 ? "unnamed" : sb.ToString();
    }

    private static string Unique(string name, HashSet<string> used)
    {
        string n = name;
        for (int k = 2; !used.Add(n); k++) n = $"{name}_{k}";
        return n;
    }
}
