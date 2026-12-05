/* RAGEFORGE - Light Volumes */

using System.Numerics;

namespace RageForge.Render;

public static class LightVolumes
{
    public static (float[] Vertices, ushort[] Indices) Sphere(int detail)
    {
        var vertices = new List<Vector3> { -Vector3.UnitX, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitY, -Vector3.UnitZ, Vector3.UnitZ };
        var triangles = new List<(int, int, int)> { (0, 4, 2), (4, 1, 2), (1, 5, 2), (5, 0, 2), (4, 0, 3), (1, 4, 3), (5, 1, 3), (0, 5, 3) };
        var lookup = new Dictionary<Vector3, int>();
        for (int i = 0; i < vertices.Count; i++) lookup[vertices[i]] = i;
        int Mid(int a, int b)
        {
            var m = Vector3.Normalize(vertices[a] + vertices[b]);
            if (!lookup.TryGetValue(m, out int i))
            {
                i = vertices.Count;
                vertices.Add(m);
                lookup[m] = i;
            }
            return i;
        }
        for (int d = 0; d < detail; d++)
        {
            var next = new List<(int, int, int)>(triangles.Count * 4);
            foreach (var (a, b, c) in triangles)
            {
                int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                next.AddRange([(a, ab, ca), (b, bc, ab), (c, ca, bc), (ab, bc, ca)]);
            }
            triangles = next;
        }
        return Oriented(vertices, triangles, Vector3.Zero);
    }

    public static (float[] Vertices, ushort[] Indices) Cone(int segments)
    {
        float k = 1f / MathF.Cos(MathF.PI / segments);
        var vertices = new List<Vector3> { Vector3.Zero, Vector3.UnitZ };
        var triangles = new List<(int, int, int)>();
        for (int i = 0; i < segments; i++)
        {
            float a = i * MathF.Tau / segments;
            vertices.Add(new Vector3(MathF.Cos(a) * k, MathF.Sin(a) * k, 1f));
        }
        for (int i = 0; i < segments; i++)
        {
            int r0 = 2 + i, r1 = 2 + (i + 1) % segments;
            triangles.Add((0, r0, r1));
            triangles.Add((1, r1, r0));
        }
        return Oriented(vertices, triangles, new Vector3(0f, 0f, 0.66f));
    }

    private static (float[] Vertices, ushort[] Indices) Oriented(List<Vector3> vertices, List<(int A, int B, int C)> triangles, Vector3 inside)
    {
        var indices = new ushort[triangles.Count * 3];
        int n = 0;
        foreach (var (a, b, c) in triangles)
        {
            var normal = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
            var centre = (vertices[a] + vertices[b] + vertices[c]) / 3f;
            bool outward = Vector3.Dot(normal, centre - inside) > 0f;
            indices[n++] = (ushort)a;
            indices[n++] = (ushort)(outward ? b : c);
            indices[n++] = (ushort)(outward ? c : b);
        }
        var flat = new float[vertices.Count * 3];
        for (int i = 0; i < vertices.Count; i++)
        {
            flat[i * 3] = vertices[i].X;
            flat[i * 3 + 1] = vertices[i].Y;
            flat[i * 3 + 2] = vertices[i].Z;
        }
        return (flat, indices);
    }
}
