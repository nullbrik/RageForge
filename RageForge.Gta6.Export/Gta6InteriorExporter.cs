/* RAGEFORGE - GTA VI Interior Exporter */

using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using RageForge.Core.Hashing;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Export;

public sealed record InteriorEntry(IndexEntry File, MapPlacement Placement, InteriorLayout Layout, string Display, IReadOnlyList<string> Models)
{
    public string Hash => Layout.Name.ToString("x8");
}

public sealed record InteriorExportOptions(bool AllSets = false, IReadOnlyList<string>? Sets = null, bool Portals = false, bool Textures = true, (Vector3 Position, Quaternion Rotation)? World = null);

public sealed record InteriorExportResult(string Glb, string Manifest, int Entities, int Placed, int Models, int MissingModels, int Rooms, int Sets, int Portals);

public static class Gta6InteriorExporter
{
    public static List<InteriorEntry> Catalog(string gameRoot, IReadOnlyList<IndexEntry> index, IReadOnlyDictionary<uint, ModelRef> models)
    {
        var found = new System.Collections.Concurrent.ConcurrentBag<InteriorEntry>();
        var files = index.Where(e => e.Tag is "it" or "mp" && e.Kind == Carve.ResourceKind.Resource && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase)
            && (e.Tag == "it" || !e.HasBounds)).ToList();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, e =>
        {
            try
            {
                var r = e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false);
                var layouts = InteriorLayouts.Read(r);
                if (layouts.Count == 0 || MapPlacement.Parse(r) is not { } mp) return;
                foreach (var layout in layouts)
                {
                    var names = layout.Entities.Concat(layout.SetEntities).Where(i => i < mp.Entities.Count)
                        .Select(i => models.TryGetValue(mp.Entities[i].Archetype, out var m) ? m.Entry.Name : null).OfType<string>()
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    string display = names.FirstOrDefault(n => n.Contains("shell", StringComparison.OrdinalIgnoreCase))
                        ?? names.FirstOrDefault() ?? layout.Name.ToString("x8");
                    found.Add(new InteriorEntry(e, mp, layout, display, names));
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return [.. found.OrderBy(i => i.Display, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Layout.Name)];
    }

    public static IEnumerable<InteriorEntry> Match(IEnumerable<InteriorEntry> catalog, string query)
    {
        string q = query.Trim().ToLowerInvariant();
        uint? hash = uint.TryParse(q.StartsWith("0x") ? q[2..] : q, System.Globalization.NumberStyles.HexNumber, null, out uint h) && q.Length >= 8 ? h : null;
        uint joaat = Joaat.Hash(q);
        return catalog.Where(i => i.Layout.Name == hash || i.Layout.Name == joaat || i.Display.Contains(q, StringComparison.OrdinalIgnoreCase)
            || i.Models.Any(m => m.Contains(q, StringComparison.OrdinalIgnoreCase)));
    }

    public static List<(IndexEntry Map, InteriorInstance Instance)> Instances(string gameRoot, IReadOnlyList<IndexEntry> index, uint archetype)
    {
        var found = new System.Collections.Concurrent.ConcurrentBag<(IndexEntry, InteriorInstance)>();
        var maps = index.Where(e => e.Tag == "mp" && e.Kind == Carve.ResourceKind.Resource).ToList();
        Parallel.ForEach(maps, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, e =>
        {
            try
            {
                var r = e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false);
                if (!MapPlacement.Blocks(r).Any(b => b.Hash == MapPlacement.InteriorInstanceField) || MapPlacement.Parse(r) is not { } mp) return;
                foreach (var i in mp.InteriorInstances)
                    if (i.Archetype == archetype) found.Add((e, i));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return [.. found.OrderBy(f => f.Item1.Offset)];
    }

    public static InteriorExportResult Export(InteriorEntry interior, string gameRoot, IReadOnlyDictionary<uint, ModelRef> models, TextureCatalog? catalog, string outDir,
        InteriorExportOptions options, IProgress<string>? progress = null)
    {
        var layout = interior.Layout;
        var entities = interior.Placement.Entities;
        var sets = layout.EntitySets.Where(s => options.AllSets || options.Sets?.Any(q => SetLabel(s.Name).Contains(q, StringComparison.OrdinalIgnoreCase)
            || s.Name == Joaat.Hash(q.ToLowerInvariant())) == true).ToList();
        var roomOf = new Dictionary<int, int>();
        for (int k = 0; k < layout.Rooms.Count; k++)
            foreach (int e in layout.Rooms[k].Entities) roomOf.TryAdd(e, k);

        var scene = new SceneGlb();
        var root = scene.Node($"Interior_{interior.Display}", Matrix4x4.CreateFromQuaternion(Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2)));
        int top = root;
        if (options.World is { } world)
            top = scene.Node("World_Instance", Matrix4x4.CreateFromQuaternion(world.Rotation) * Matrix4x4.CreateTranslation(world.Position), root);
        var roomNodes = new Dictionary<int, int>();
        int unassigned = -1;
        var meshOf = new Dictionary<uint, int?>();
        int missing = 0, placed = 0;

        int? MeshFor(uint archetype)
        {
            if (meshOf.TryGetValue(archetype, out var cached)) return cached;
            int? mesh = null;
            if (models.TryGetValue(archetype, out var model))
            {
                progress?.Report($"model {model.Name}");
                try
                {
                    var meshes = Drawable.ExtractMeshes(model.Entry.Load(Path.Combine(gameRoot, model.Entry.Archive), withGfx: true), catalog, model.Drawable);
                    meshes.RemoveAll(m => m.Pass == MaterialPass.Decal && m.Texture is null);
                    if (meshes.Count > 0 && scene.Mesh(model.Name, meshes, options.Textures) is var built && built >= 0) mesh = built;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or NotSupportedException)
                {
                }
            }
            if (mesh is null) missing++;
            meshOf[archetype] = mesh;
            return mesh;
        }

        void Place(int index, int parent)
        {
            if (index >= entities.Count) return;
            var e = entities[index];
            if (!Scene.IsFinite(e)) return;
            var mesh = MeshFor(e.Archetype);
            string name = models.TryGetValue(e.Archetype, out var m) ? m.Name : e.Archetype.ToString("x8");
            scene.Node($"{name}#{index}", Scene.EntityTransform(e), parent, mesh);
            if (mesh is not null) placed++;
        }

        foreach (int index in layout.Entities)
        {
            int parent;
            if (roomOf.TryGetValue(index, out int room))
            {
                if (!roomNodes.TryGetValue(room, out parent))
                    roomNodes[room] = parent = scene.Node($"Room_{room}_{layout.Rooms[room].Name:x8}", Matrix4x4.Identity, top);
            }
            else
            {
                if (unassigned < 0) unassigned = scene.Node("Unassigned", Matrix4x4.Identity, top);
                parent = unassigned;
            }
            Place(index, parent);
        }
        foreach (var set in sets)
        {
            int node = scene.Node($"EntitySet_{SetLabel(set.Name)}", Matrix4x4.Identity, top);
            foreach (int index in set.Entities) Place(index, node);
        }
        int portals = 0;
        if (options.Portals && layout.Portals.Any(p => p.Corners.Length >= 3))
        {
            int node = scene.Node("Portals", Matrix4x4.Identity, top);
            for (int k = 0; k < layout.Portals.Count; k++)
            {
                var p = layout.Portals[k];
                if (p.Corners.Length < 3) continue;
                int mesh = scene.Polygon($"portal_{k}", p.Corners, [120, 180, 255, 90]);
                scene.Node($"Portal_{k}_{p.RoomFrom}_{p.RoomTo}", Matrix4x4.Identity, node, mesh);
                portals++;
            }
        }

        Directory.CreateDirectory(outDir);
        string stem = GltfWriter.SafeName(interior.Display);
        string glb = Path.Combine(outDir, stem + ".glb");
        File.WriteAllBytes(glb, scene.Write());
        string manifest = Path.Combine(outDir, "scene.json");
        WriteManifest(manifest, interior, sets, models, options, placed, missing);
        return new InteriorExportResult(glb, manifest, layout.Entities.Length + sets.Sum(s => s.Entities.Length), placed, scene.MeshCount, missing, layout.Rooms.Count, sets.Count, portals);
    }

    private static string SetLabel(uint name) => name.ToString("x8");

    private static void WriteManifest(string path, InteriorEntry interior, IReadOnlyList<InteriorEntitySet> sets, IReadOnlyDictionary<uint, ModelRef> models,
        InteriorExportOptions options, int placed, int missing)
    {
        var layout = interior.Layout;
        var entities = interior.Placement.Entities;
        using var stream = File.Create(path);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        void Vec(string name, Vector3 v)
        {
            w.WriteStartArray(name);
            w.WriteNumberValue(v.X); w.WriteNumberValue(v.Y); w.WriteNumberValue(v.Z);
            w.WriteEndArray();
        }
        w.WriteStartObject();
        w.WriteString("archetype", interior.Hash);
        w.WriteString("display", interior.Display);
        w.WriteString("file", $"{interior.File.Archive}@{interior.File.Offset:x}");
        w.WriteString("flags", layout.Flags.ToString("x8"));
        Vec("bbox_min", layout.Min);
        Vec("bbox_max", layout.Max);
        w.WriteString("space", options.World is null ? "interior (RAGE Z up; the root node turns it to glTF Y up)" : "world (RAGE Z up; the root node turns it to glTF Y up)");
        if (options.World is { } world)
        {
            Vec("world_position", world.Position);
            w.WriteStartArray("world_rotation");
            w.WriteNumberValue(world.Rotation.X); w.WriteNumberValue(world.Rotation.Y); w.WriteNumberValue(world.Rotation.Z); w.WriteNumberValue(world.Rotation.W);
            w.WriteEndArray();
        }
        w.WriteNumber("placed", placed);
        w.WriteNumber("missing_models", missing);
        w.WriteStartArray("rooms");
        for (int k = 0; k < layout.Rooms.Count; k++)
        {
            var def = layout.Rooms[k];
            w.WriteStartObject();
            w.WriteNumber("index", k);
            w.WriteString("name", def.Name.ToString("x8"));
            Vec("min", def.Min);
            Vec("max", def.Max);
            w.WriteString("timecycle", def.Timecycle.ToString("x8"));
            w.WriteString("secondary_timecycle", def.SecondaryTimecycle.ToString("x8"));
            w.WriteString("flags", def.Flags.ToString("x8"));
            w.WriteNumber("floor", def.Floor);
            w.WriteNumber("entities", def.Entities.Length);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("portals");
        foreach (var p in layout.Portals)
        {
            w.WriteStartObject();
            w.WriteNumber("room_from", p.RoomFrom);
            w.WriteNumber("room_to", p.RoomTo);
            w.WriteString("flags", p.Flags.ToString("x8"));
            w.WriteNumber("opacity", p.Opacity);
            w.WriteStartArray("corners");
            foreach (var c in p.Corners)
            {
                w.WriteStartArray();
                w.WriteNumberValue(c.X); w.WriteNumberValue(c.Y); w.WriteNumberValue(c.Z);
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteNumber("entities", p.Entities.Length);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("entity_sets");
        foreach (var s in layout.EntitySets)
        {
            w.WriteStartObject();
            w.WriteString("name", s.Name.ToString("x8"));
            w.WriteNumber("entities", s.Entities.Length);
            w.WriteBoolean("exported", sets.Contains(s));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("entities");
        var room = new Dictionary<int, int>();
        for (int k = 0; k < layout.Rooms.Count; k++)
            foreach (int e in layout.Rooms[k].Entities) room.TryAdd(e, k);
        foreach (var (index, set) in layout.Entities.Select(i => (i, (uint?)null)).Concat(sets.SelectMany(s => s.Entities.Select(i => (i, (uint?)s.Name)))))
        {
            if (index >= entities.Count) continue;
            var e = entities[index];
            w.WriteStartObject();
            w.WriteNumber("index", index);
            w.WriteString("archetype", e.Archetype.ToString("x8"));
            if (models.TryGetValue(e.Archetype, out var m)) w.WriteString("model", m.Name);
            Vec("position", e.Position);
            w.WriteStartArray("rotation");
            w.WriteNumberValue(-e.Rotation.X); w.WriteNumberValue(-e.Rotation.Y); w.WriteNumberValue(-e.Rotation.Z); w.WriteNumberValue(e.Rotation.W);
            w.WriteEndArray();
            w.WriteNumber("scale_xy", e.ScaleXY);
            w.WriteNumber("scale_z", e.ScaleZ);
            if (room.TryGetValue(index, out int r)) w.WriteNumber("room", r);
            if (set is { } sn) w.WriteString("entity_set", sn.ToString("x8"));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private sealed class SceneGlb
    {
        private readonly List<(string Name, Matrix4x4 Matrix, int Parent, int? Mesh)> _nodes = [];
        private readonly List<(string Name, List<(int Position, int? Normal, int? Uv, int Indices, int Material)> Primitives)> _meshes = [];
        private readonly List<(string Name, int? Image, int? Normal, GltfAlpha Alpha, byte[]? Colour)> _materials = [];
        private readonly Dictionary<(object?, object?, GltfAlpha), int> _materialKey = [];
        private readonly List<int> _images = [];
        private readonly List<(int Offset, int Length, int? Target)> _views = [];
        private readonly List<Action<Utf8JsonWriter>> _accessors = [];
        private readonly MemoryStream _bin = new();

        public int MeshCount => _meshes.Count;

        public int Node(string name, Matrix4x4 matrix, int parent = -1, int? mesh = null)
        {
            _nodes.Add((name, matrix, parent, mesh));
            return _nodes.Count - 1;
        }

        private int View(ReadOnlySpan<byte> bytes, int? target)
        {
            while (_bin.Length % 4 != 0) _bin.WriteByte(0);
            _views.Add(((int)_bin.Length, bytes.Length, target));
            _bin.Write(bytes);
            return _views.Count - 1;
        }

        private int Accessor(int view, int componentType, int count, string type, Vector3? min = null, Vector3? max = null)
        {
            _accessors.Add(w =>
            {
                w.WriteStartObject();
                w.WriteNumber("bufferView", view);
                w.WriteNumber("componentType", componentType);
                w.WriteNumber("count", count);
                w.WriteString("type", type);
                if (min is { } lo && max is { } hi)
                {
                    w.WriteStartArray("min"); w.WriteNumberValue(lo.X); w.WriteNumberValue(lo.Y); w.WriteNumberValue(lo.Z); w.WriteEndArray();
                    w.WriteStartArray("max"); w.WriteNumberValue(hi.X); w.WriteNumberValue(hi.Y); w.WriteNumberValue(hi.Z); w.WriteEndArray();
                }
                w.WriteEndObject();
            });
            return _accessors.Count - 1;
        }

        private static byte[] Floats(IReadOnlyList<float> values)
        {
            var bytes = new byte[values.Count * 4];
            for (int i = 0; i < values.Count; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(4 * i), values[i]);
            return bytes;
        }

        private int Image(byte[] png)
        {
            _images.Add(View(png, null));
            return _images.Count - 1;
        }

        private int Material(DecodedMesh m, bool textures, bool hasUv)
        {
            var alpha = m.TextureCutout ? GltfAlpha.Mask : m.IsTranslucent ? GltfAlpha.Blend : GltfAlpha.Opaque;
            var texture = textures && hasUv ? m.Texture : null;
            var normal = textures && hasUv ? m.NormalMap : null;
            var key = ((object?)texture?.Rgba, (object?)normal?.Rgba, alpha);
            if (_materialKey.TryGetValue(key, out int index)) return index;
            int? image = texture is { Width: > 0 } t ? Image(PngWriter.Write(t.Rgba, t.Width, t.Height)) : null;
            int? normalImage = normal is { Width: > 0 } n ? Image(PngWriter.Write(n.Rgba, n.Width, n.Height)) : null;
            _materials.Add((Gta6Glb.TextureName(m, string.Empty), image, normalImage, alpha, null));
            _materialKey[key] = _materials.Count - 1;
            return _materials.Count - 1;
        }

        public int Mesh(string name, IReadOnlyList<DecodedMesh> meshes, bool textures)
        {
            var primitives = new List<(int, int?, int?, int, int)>();
            foreach (var m in meshes)
            {
                if (m.Positions.Count == 0 || m.Indices.Count < 3) continue;
                var positions = new float[m.Positions.Count * 3];
                var min = new Vector3(float.MaxValue);
                var max = new Vector3(float.MinValue);
                for (int i = 0; i < m.Positions.Count; i++)
                {
                    var p = new Vector3(m.Positions[i].X, m.Positions[i].Y, m.Positions[i].Z);
                    if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) p = Vector3.Zero;
                    positions[3 * i] = p.X; positions[3 * i + 1] = p.Y; positions[3 * i + 2] = p.Z;
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                int pos = Accessor(View(Floats(positions), 34962), 5126, m.Positions.Count, "VEC3", min, max);
                int? nrm = null;
                if (m.Normals is { } normals && normals.Count == m.Positions.Count)
                {
                    var n = new float[normals.Count * 3];
                    for (int i = 0; i < normals.Count; i++)
                    {
                        var v = new Vector3(normals[i].X, normals[i].Y, normals[i].Z);
                        v = v.LengthSquared() > 1e-12f && float.IsFinite(v.X + v.Y + v.Z) ? Vector3.Normalize(v) : Vector3.UnitZ;
                        n[3 * i] = v.X; n[3 * i + 1] = v.Y; n[3 * i + 2] = v.Z;
                    }
                    nrm = Accessor(View(Floats(n), 34962), 5126, normals.Count, "VEC3");
                }
                int? uv = null;
                if (m.Uvs.Count > 0 && m.Uvs[0].Uv.Count == m.Positions.Count)
                {
                    var list = m.Uvs[0].Uv;
                    var t = new float[list.Count * 2];
                    for (int i = 0; i < list.Count; i++) { t[2 * i] = list[i].U; t[2 * i + 1] = list[i].V; }
                    uv = Accessor(View(Floats(t), 34962), 5126, list.Count, "VEC2");
                }
                var indexBytes = new byte[m.Indices.Count * 4];
                for (int i = 0; i < m.Indices.Count; i++) BinaryPrimitives.WriteUInt32LittleEndian(indexBytes.AsSpan(4 * i), m.Indices[i]);
                int idx = Accessor(View(indexBytes, 34963), 5125, m.Indices.Count, "SCALAR");
                primitives.Add((pos, nrm, uv, idx, Material(m, textures, uv is not null)));
            }
            if (primitives.Count == 0) return -1;
            _meshes.Add((name, primitives));
            return _meshes.Count - 1;
        }

        public int Polygon(string name, IReadOnlyList<Vector3> corners, byte[] rgba)
        {
            var positions = corners.SelectMany(c => new[] { c.X, c.Y, c.Z }).ToArray();
            var min = corners.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
            var max = corners.Aggregate(new Vector3(float.MinValue), Vector3.Max);
            int pos = Accessor(View(Floats(positions), 34962), 5126, corners.Count, "VEC3", min, max);
            var indices = new List<uint>();
            for (int k = 1; k + 1 < corners.Count; k++) indices.AddRange([0u, (uint)k, (uint)k + 1, 0u, (uint)k + 1, (uint)k]);
            var indexBytes = new byte[indices.Count * 4];
            for (int i = 0; i < indices.Count; i++) BinaryPrimitives.WriteUInt32LittleEndian(indexBytes.AsSpan(4 * i), indices[i]);
            int idx = Accessor(View(indexBytes, 34963), 5125, indices.Count, "SCALAR");
            int material = _materials.FindIndex(m => m.Colour is { } c && c.AsSpan().SequenceEqual(rgba));
            if (material < 0)
            {
                _materials.Add(("portal", null, null, GltfAlpha.Blend, rgba));
                material = _materials.Count - 1;
            }
            _meshes.Add((name, [(pos, null, null, idx, material)]));
            return _meshes.Count - 1;
        }

        public byte[] Write()
        {
            while (_bin.Length % 4 != 0) _bin.WriteByte(0);
            var json = new MemoryStream();
            using (var w = new Utf8JsonWriter(json))
            {
                w.WriteStartObject();
                w.WriteStartObject("asset");
                w.WriteString("version", "2.0");
                w.WriteString("generator", "RageForge");
                w.WriteEndObject();
                w.WriteNumber("scene", 0);
                w.WriteStartArray("scenes");
                w.WriteStartObject();
                w.WriteStartArray("nodes");
                for (int i = 0; i < _nodes.Count; i++)
                    if (_nodes[i].Parent < 0) w.WriteNumberValue(i);
                w.WriteEndArray();
                w.WriteEndObject();
                w.WriteEndArray();
                var children = _nodes.Select((n, i) => (n.Parent, i)).Where(p => p.Parent >= 0).ToLookup(p => p.Parent, p => p.i);
                w.WriteStartArray("nodes");
                for (int i = 0; i < _nodes.Count; i++)
                {
                    var n = _nodes[i];
                    w.WriteStartObject();
                    w.WriteString("name", n.Name);
                    if (n.Mesh is { } mesh && mesh >= 0) w.WriteNumber("mesh", mesh);
                    if (!n.Matrix.IsIdentity)
                    {
                        var m = n.Matrix;
                        w.WriteStartArray("matrix");
                        foreach (float f in new[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 })
                            w.WriteNumberValue(f);
                        w.WriteEndArray();
                    }
                    if (children[i].Any())
                    {
                        w.WriteStartArray("children");
                        foreach (int c in children[i]) w.WriteNumberValue(c);
                        w.WriteEndArray();
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                if (_meshes.Count > 0)
                {
                    w.WriteStartArray("meshes");
                    foreach (var (name, primitives) in _meshes)
                    {
                        w.WriteStartObject();
                        w.WriteString("name", name);
                        w.WriteStartArray("primitives");
                        foreach (var p in primitives)
                        {
                            w.WriteStartObject();
                            w.WriteStartObject("attributes");
                            w.WriteNumber("POSITION", p.Position);
                            if (p.Normal is { } nn) w.WriteNumber("NORMAL", nn);
                            if (p.Uv is { } uv) w.WriteNumber("TEXCOORD_0", uv);
                            w.WriteEndObject();
                            w.WriteNumber("indices", p.Indices);
                            w.WriteNumber("material", p.Material);
                            w.WriteEndObject();
                        }
                        w.WriteEndArray();
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
                if (_materials.Count > 0)
                {
                    w.WriteStartArray("materials");
                    int texture = 0;
                    foreach (var m in _materials)
                    {
                        w.WriteStartObject();
                        w.WriteString("name", m.Name);
                        w.WriteStartObject("pbrMetallicRoughness");
                        if (m.Image is not null)
                        {
                            w.WriteStartObject("baseColorTexture");
                            w.WriteNumber("index", texture++);
                            w.WriteEndObject();
                        }
                        if (m.Colour is { } c)
                        {
                            w.WriteStartArray("baseColorFactor");
                            foreach (byte b in c) w.WriteNumberValue(b / 255f);
                            w.WriteEndArray();
                        }
                        w.WriteNumber("metallicFactor", 0);
                        w.WriteNumber("roughnessFactor", 0.8);
                        w.WriteEndObject();
                        if (m.Normal is not null)
                        {
                            w.WriteStartObject("normalTexture");
                            w.WriteNumber("index", texture++);
                            w.WriteEndObject();
                        }
                        if (m.Alpha == GltfAlpha.Mask)
                        {
                            w.WriteString("alphaMode", "MASK");
                            w.WriteNumber("alphaCutoff", 0.5);
                        }
                        else if (m.Alpha == GltfAlpha.Blend) w.WriteString("alphaMode", "BLEND");
                        if (m.Colour is not null) w.WriteBoolean("doubleSided", true);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    var sources = _materials.SelectMany(m => new[] { m.Image, m.Normal }).OfType<int>().ToList();
                    if (sources.Count > 0)
                    {
                        w.WriteStartArray("textures");
                        foreach (int s in sources)
                        {
                            w.WriteStartObject();
                            w.WriteNumber("source", s);
                            w.WriteNumber("sampler", 0);
                            w.WriteEndObject();
                        }
                        w.WriteEndArray();
                        w.WriteStartArray("samplers");
                        w.WriteStartObject();
                        w.WriteNumber("magFilter", 9729);
                        w.WriteNumber("minFilter", 9987);
                        w.WriteEndObject();
                        w.WriteEndArray();
                        w.WriteStartArray("images");
                        foreach (int view in _images)
                        {
                            w.WriteStartObject();
                            w.WriteNumber("bufferView", view);
                            w.WriteString("mimeType", "image/png");
                            w.WriteEndObject();
                        }
                        w.WriteEndArray();
                    }
                }
                if (_accessors.Count > 0)
                {
                    w.WriteStartArray("accessors");
                    foreach (var a in _accessors) a(w);
                    w.WriteEndArray();
                }
                if (_views.Count > 0)
                {
                    w.WriteStartArray("bufferViews");
                    foreach (var (offset, length, target) in _views)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("buffer", 0);
                        w.WriteNumber("byteOffset", offset);
                        w.WriteNumber("byteLength", length);
                        if (target is { } tg) w.WriteNumber("target", tg);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteStartArray("buffers");
                    w.WriteStartObject();
                    w.WriteNumber("byteLength", _bin.Length);
                    w.WriteEndObject();
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
            while (json.Length % 4 != 0) json.WriteByte(0x20);
            var bin = _bin.ToArray();
            using var glb = new MemoryStream();
            var word = new byte[4];
            void U32(uint v) { BinaryPrimitives.WriteUInt32LittleEndian(word, v); glb.Write(word); }
            U32(0x46546C67);
            U32(2);
            U32((uint)(12 + 8 + json.Length + (bin.Length > 0 ? 8 + bin.Length : 0)));
            U32((uint)json.Length);
            U32(0x4E4F534A);
            glb.Write(json.GetBuffer(), 0, (int)json.Length);
            if (bin.Length > 0)
            {
                U32((uint)bin.Length);
                U32(0x004E4942);
                glb.Write(bin);
            }
            return glb.ToArray();
        }
    }
}
