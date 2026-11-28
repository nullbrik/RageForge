/* RAGEFORGE - GTA V Water */

using System.Globalization;
using System.Numerics;
using System.Xml;

namespace RageForge.Gta5.Maps;

public readonly record struct Gta5WaterQuad(float MinX, float MaxX, float MinY, float MaxY, float Z, int Type, bool IsInvisible);

public sealed record Gta5WaterArea(IReadOnlyList<Gta5WaterQuad> Quads)
{
    public Vector4 Bounds => Quads.Count == 0
        ? new Vector4(1, 1, 0, 0)
        : new Vector4(Quads.Min(q => q.MinX), Quads.Min(q => q.MinY), Quads.Max(q => q.MaxX), Quads.Max(q => q.MaxY));
}

public static class Gta5Water
{
    public const string MainFile = "water.xml";
    public const string IslandFile = "water_heistisland.xml";

    private static readonly int[][] Corners =
    [
        [0, 2, 1, 1, 2, 3],
        [0, 1, 2],
        [0, 3, 2],
        [1, 3, 2],
        [0, 1, 3],
    ];

    public static bool IsWaterFile(string name) =>
        name.Equals(MainFile, StringComparison.OrdinalIgnoreCase) || name.Equals(IslandFile, StringComparison.OrdinalIgnoreCase);

    public static Gta5WaterArea Read(byte[] xml)
    {
        var doc = new XmlDocument();
        using (var stream = new MemoryStream(xml))
            doc.Load(stream);
        var quads = new List<Gta5WaterQuad>();
        if (doc.DocumentElement?["WaterQuads"] is { } list)
            foreach (var item in list.ChildNodes.OfType<XmlElement>())
                quads.Add(new Gta5WaterQuad(
                    Float(item, "minX"), Float(item, "maxX"), Float(item, "minY"), Float(item, "maxY"), Float(item, "z"),
                    (int)Float(item, "Type"), item["IsInvisible"]?.GetAttribute("value") == "true"));
        return new Gta5WaterArea(quads);
    }

    public static float[] Triangles(IEnumerable<Gta5WaterQuad> quads)
    {
        var result = new List<float>();
        Span<Vector3> v = stackalloc Vector3[4];
        foreach (var q in quads)
        {
            if (q.IsInvisible || q.Type < 0 || q.Type >= Corners.Length || q.MaxX <= q.MinX || q.MaxY <= q.MinY) continue;
            v[0] = new Vector3(q.MinX, q.MinY, q.Z);
            v[1] = new Vector3(q.MaxX, q.MinY, q.Z);
            v[2] = new Vector3(q.MinX, q.MaxY, q.Z);
            v[3] = new Vector3(q.MaxX, q.MaxY, q.Z);
            foreach (int c in Corners[q.Type])
            {
                result.Add(v[c].X);
                result.Add(v[c].Y);
                result.Add(v[c].Z);
            }
        }
        return [.. result];
    }

    private static float Float(XmlElement item, string name) =>
        float.TryParse(item[name]?.GetAttribute("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f;
}
