/* RAGEFORGE - Hair Glb */

using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace RageForge.Gta6.Export;

public static class HairGlb
{
    private const int ArrayBuffer = 34962;
    private const int ElementArrayBuffer = 34963;
    private const int Float = 5126;
    private const int UnsignedInt = 5125;
    private const int Lines = 1;

    public static Vector3 YUp(Vector3 p) => new(p.X, p.Z, -p.Y);

    private static float[] Flatten(Vector3[] points)
    {
        var values = new float[points.Length * 3];
        for (int i = 0; i < points.Length; i++)
        {
            var p = YUp(points[i]);
            values[i * 3] = p.X;
            values[i * 3 + 1] = p.Y;
            values[i * 3 + 2] = p.Z;
        }
        return values;
    }

    private static float[] Flatten(Vector2[] uvs)
    {
        var values = new float[uvs.Length * 2];
        for (int i = 0; i < uvs.Length; i++)
        {
            values[i * 2] = uvs[i].X;
            values[i * 2 + 1] = uvs[i].Y;
        }
        return values;
    }

    private static float[] Rgba(Vector3[] colours)
    {
        var values = new float[colours.Length * 4];
        for (int i = 0; i < colours.Length; i++)
        {
            values[i * 4] = colours[i].X;
            values[i * 4 + 1] = colours[i].Y;
            values[i * 4 + 2] = colours[i].Z;
            values[i * 4 + 3] = 1f;
        }
        return values;
    }

    private static JsonObject Scene(string name, int nodes, JsonObject? extras)
    {
        var scene = new JsonObject { ["name"] = name, ["nodes"] = new JsonArray([.. Enumerable.Range(0, nodes).Select(i => (JsonNode)i)]) };
        if (extras is not null) scene["extras"] = extras;
        return scene;
    }

    public static byte[] Build(string name, IReadOnlyList<HairStrandSet> sets, JsonObject? extras = null)
    {
        var bin = new MemoryStream();
        var views = new JsonArray();
        var accessors = new JsonArray();
        var meshes = new JsonArray();
        var nodes = new JsonArray();
        int View(ReadOnlySpan<byte> data, int target)
        {
            while (bin.Length % 4 != 0) bin.WriteByte(0);
            long offset = bin.Length;
            bin.Write(data);
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = data.Length, ["target"] = target });
            return views.Count - 1;
        }
        int Accessor(int view, int componentType, int count, string type, JsonArray? min = null, JsonArray? max = null)
        {
            var a = new JsonObject { ["bufferView"] = view, ["componentType"] = componentType, ["count"] = count, ["type"] = type };
            if (min is not null) a["min"] = min;
            if (max is not null) a["max"] = max;
            accessors.Add(a);
            return accessors.Count - 1;
        }
        int Floats(float[] values, int width, string type, bool bounds = false)
        {
            var bytes = new byte[values.Length * 4];
            for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(4 * i), values[i]);
            JsonArray? min = null, max = null;
            if (bounds && values.Length >= width)
            {
                min = [];
                max = [];
                for (int c = 0; c < width; c++)
                {
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (int i = c; i < values.Length; i += width)
                    {
                        lo = MathF.Min(lo, values[i]);
                        hi = MathF.Max(hi, values[i]);
                    }
                    min.Add(JsonValue.Create(lo));
                    max.Add(JsonValue.Create(hi));
                }
            }
            return Accessor(View(bytes, ArrayBuffer), Float, values.Length / width, type, min, max);
        }
        foreach (var set in sets.Where(s => s.K >= 2 && s.Positions.Length > 0 && s.Positions.Length % s.K == 0))
        {
            int n = set.Positions.Length, k = set.K;
            var attributes = new JsonObject
            {
                ["POSITION"] = Floats(Flatten(set.Positions), 3, "VEC3", bounds: true),
            };
            if (set.RootUv.Length == n)
            {
                attributes["TEXCOORD_0"] = Floats(Flatten(set.RootUv), 2, "VEC2");
                attributes["_ROOT_U"] = Floats([.. set.RootUv.Select(v => v.X)], 1, "SCALAR");
                attributes["_ROOT_V"] = Floats([.. set.RootUv.Select(v => v.Y)], 1, "SCALAR");
            }
            if (set.Colour.Length == n) attributes["COLOR_0"] = Floats(Rgba(set.Colour), 4, "VEC4");
            if (set.Width.Length == n) attributes["_WIDTH"] = Floats(set.Width, 1, "SCALAR");
            if (set.Clump.Length == n) attributes["_CLUMP"] = Floats(set.Clump, 1, "SCALAR");
            if (set.Variant.Length == n) attributes["_VARIANT"] = Floats(set.Variant, 1, "SCALAR");
            var indices = new byte[set.Strands * (k - 1) * 8];
            int at = 0;
            for (int s = 0; s < set.Strands; s++)
                for (int j = 0; j + 1 < k; j++)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(indices.AsSpan(at), (uint)(s * k + j));
                    BinaryPrimitives.WriteUInt32LittleEndian(indices.AsSpan(at + 4), (uint)(s * k + j + 1));
                    at += 8;
                }
            int index = Accessor(View(indices, ElementArrayBuffer), UnsignedInt, indices.Length / 4, "SCALAR");
            meshes.Add(new JsonObject
            {
                ["name"] = set.Name,
                ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = index, ["mode"] = Lines }),
            });
            nodes.Add(new JsonObject
            {
                ["name"] = set.Name,
                ["mesh"] = meshes.Count - 1,
                ["extras"] = new JsonObject
                {
                    ["points_per_strand"] = k,
                    ["strands"] = set.Strands,
                    ["stored"] = set.Stored,
                    ["share"] = set.Share,
                    ["slot"] = set.Slot,
                    ["placeholder"] = set.Placeholder,
                    ["guides"] = set.Guides,
                    ["bone"] = set.Bone.ToString("x8"),
                },
            });
        }
        while (bin.Length % 4 != 0) bin.WriteByte(0);
        var doc = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "RageForge" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(Scene(name, nodes.Count, extras)),
            ["nodes"] = nodes,
            ["meshes"] = meshes,
            ["accessors"] = accessors,
            ["bufferViews"] = views,
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bin.Length }),
        };
        var json = Encoding.UTF8.GetBytes(doc.ToJsonString());
        int jsonLength = (json.Length + 3) & ~3;
        var output = new byte[12 + 8 + jsonLength + 8 + bin.Length];
        var span = output.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0x46546C67);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], (uint)output.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], (uint)jsonLength);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 0x4E4F534A);
        json.CopyTo(span[20..]);
        for (int i = json.Length; i < jsonLength; i++) span[20 + i] = 0x20;
        int binAt = 20 + jsonLength;
        BinaryPrimitives.WriteUInt32LittleEndian(span[binAt..], (uint)bin.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[(binAt + 4)..], 0x004E4942);
        bin.ToArray().CopyTo(span[(binAt + 8)..]);
        return output;
    }
}
