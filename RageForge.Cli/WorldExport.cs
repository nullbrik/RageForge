/* RAGEFORGE - World Export */

using System.Numerics;
using System.Text.Json;
using RageForge.Gta5.Writers;

sealed class WorldLayer : IDisposable
{
    private readonly FileStream _geoStream;
    private readonly FileStream _lineStream;
    private readonly Utf8JsonWriter _geo;
    private readonly Utf8JsonWriter _line;
    private static readonly byte[] NewLine = "\n"u8.ToArray();

    public int Count { get; private set; }

    public string Name { get; }

    public WorldLayer(string folder, string name)
    {
        Name = name;
        Directory.CreateDirectory(folder);
        _geoStream = File.Create(Path.Combine(folder, name + ".geojson"));
        try
        {
            _lineStream = File.Create(Path.Combine(folder, name + ".jsonl"));
        }
        catch
        {
            _geoStream.Dispose();
            throw;
        }
        _geo = new Utf8JsonWriter(_geoStream);
        _line = new Utf8JsonWriter(_lineStream);
        _geo.WriteStartObject();
        _geo.WriteString("type", "FeatureCollection");
        _geo.WriteString("name", name);
        _geo.WriteStartArray("features");
    }

    public void Point(Vector3 at, Action<Utf8JsonWriter> properties) => Feature("Point", w => Coordinate(w, at), properties);

    public void Line(IReadOnlyList<Vector3> points, Action<Utf8JsonWriter> properties) => Feature("LineString", w =>
    {
        w.WriteStartArray();
        foreach (var p in points) Coordinate(w, p);
        w.WriteEndArray();
    }, properties);

    public void Polygon(IReadOnlyList<Vector3> ring, Action<Utf8JsonWriter> properties) => Feature("Polygon", w =>
    {
        w.WriteStartArray();
        w.WriteStartArray();
        foreach (var p in ring) Coordinate(w, p);
        if (ring.Count > 0) Coordinate(w, ring[0]);
        w.WriteEndArray();
        w.WriteEndArray();
    }, properties);

    public void Box(Vector3 min, Vector3 max, Action<Utf8JsonWriter> properties) =>
        Polygon([new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, max.Y, min.Z), new(min.X, max.Y, min.Z)], properties);

    private void Feature(string type, Action<Utf8JsonWriter> geometry, Action<Utf8JsonWriter> properties)
    {
        _geo.WriteStartObject();
        _geo.WriteString("type", "Feature");
        _geo.WriteStartObject("geometry");
        _geo.WriteString("type", type);
        _geo.WritePropertyName("coordinates");
        geometry(_geo);
        _geo.WriteEndObject();
        _geo.WriteStartObject("properties");
        properties(_geo);
        _geo.WriteEndObject();
        _geo.WriteEndObject();

        _line.Reset();
        _line.WriteStartObject();
        _line.WriteString("geometry", type);
        _line.WritePropertyName("coordinates");
        geometry(_line);
        properties(_line);
        _line.WriteEndObject();
        _line.Flush();
        _lineStream.Write(NewLine);
        Count++;
        if ((Count & 1023) == 0) _geo.Flush();
    }

    public static void Coordinate(Utf8JsonWriter w, Vector3 p)
    {
        w.WriteStartArray();
        Component(w, p.X);
        Component(w, p.Y);
        Component(w, p.Z);
        w.WriteEndArray();
    }

    private static void Component(Utf8JsonWriter w, float c) => w.WriteNumberValue(float.IsFinite(c) ? MathF.Round(c, 3) : 0f);

    public static void Vector(Utf8JsonWriter w, string name, Vector3 v)
    {
        w.WritePropertyName(name);
        Coordinate(w, v);
    }

    public static void Number(Utf8JsonWriter w, string name, float value)
    {
        if (float.IsFinite(value)) w.WriteNumber(name, value);
        else w.WriteNull(name);
    }

    public static void Hash(Utf8JsonWriter w, string name, uint hash) => w.WriteString(name, hash.ToString("x8"));

    public void Dispose()
    {
        _geo.WriteEndArray();
        _geo.WriteEndObject();
        _geo.Dispose();
        _line.Dispose();
        _geoStream.Dispose();
        _lineStream.Dispose();
    }
}

sealed class WorldMeshes
{
    private readonly Dictionary<string, (byte R, byte G, byte B, List<Vector3> Positions, List<uint> Indices)> _parts = [];

    public int Triangles => _parts.Values.Sum(p => p.Indices.Count / 3);

    public void Polygon(string material, (byte R, byte G, byte B) colour, IReadOnlyList<Vector3> ring)
    {
        if (ring.Count < 3) return;
        var part = Part(material, colour);
        uint start = (uint)part.Positions.Count;
        part.Positions.AddRange(ring);
        for (int k = 1; k + 1 < ring.Count; k++)
            part.Indices.AddRange([start, start + (uint)k, start + (uint)k + 1]);
    }

    public void Box(string material, (byte R, byte G, byte B) colour, Vector3 min, Vector3 max) => Solid(material, colour, Matrix4x4.Identity, min, max);

    public void Solid(string material, (byte R, byte G, byte B) colour, Matrix4x4 transform, Vector3 min, Vector3 max)
    {
        var part = Part(material, colour);
        uint start = (uint)part.Positions.Count;
        for (int i = 0; i < 8; i++)
            part.Positions.Add(Vector3.Transform(new Vector3((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z), transform));
        uint[] faces = [0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5];
        foreach (uint f in faces) part.Indices.Add(start + f);
    }

    public void Marker(string material, (byte R, byte G, byte B) colour, Vector3 at, float size) =>
        Box(material, colour, at - new Vector3(size), at + new Vector3(size));

    private (byte R, byte G, byte B, List<Vector3> Positions, List<uint> Indices) Part(string material, (byte R, byte G, byte B) colour)
    {
        if (!_parts.TryGetValue(material, out var part))
            _parts[material] = part = (colour.R, colour.G, colour.B, [], []);
        return part;
    }

    public bool Write(string path)
    {
        var meshes = new List<GltfMesh>();
        var materials = new List<GltfMaterial>();
        foreach (var (name, part) in _parts)
        {
            if (part.Indices.Count == 0) continue;
            materials.Add(new GltfMaterial(name, PngWriter.Write([part.R, part.G, part.B, 255], 1, 1), null, GltfAlpha.Opaque));
            meshes.Add(new GltfMesh(name, [.. part.Positions], null, new Vector2[part.Positions.Count], [.. part.Indices], materials.Count - 1));
        }
        if (meshes.Count == 0) return false;
        File.WriteAllBytes(path, GltfWriter.WriteGlb(meshes, materials));
        return true;
    }
}
