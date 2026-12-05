/* RAGEFORGE - Culling Math */

using System.Numerics;

namespace RageForge.Render;

public static class CullingMath
{
    public const float ScenePadding = 100f;

    private static readonly Vector3[] AabbCorners =
    [
        new(1f, 1f, -1f), new(-1f, 1f, -1f), new(1f, -1f, -1f), new(-1f, -1f, -1f),
        new(1f, 1f, 1f), new(-1f, 1f, 1f), new(1f, -1f, 1f), new(-1f, -1f, 1f),
    ];

    private static readonly int[] AabbTriangles = [0, 1, 2, 1, 2, 3, 4, 5, 6, 5, 6, 7, 0, 2, 4, 2, 4, 6, 1, 3, 5, 3, 5, 7, 0, 1, 4, 1, 4, 5, 2, 3, 6, 3, 6, 7];

    private static readonly Vector2[] SliceSigns = [new(-1f, -1f), new(1f, -1f), new(1f, 1f), new(-1f, 1f)];

    public static Vector4[] FrustumPlanes(Matrix4x4 m)
    {
        var planes = new Vector4[6];
        FrustumPlanes(m, planes);
        return planes;
    }

    public static void FrustumPlanes(Matrix4x4 m, Span<Vector4> planes)
    {
        var c1 = new Vector4(m.M11, m.M21, m.M31, m.M41);
        var c2 = new Vector4(m.M12, m.M22, m.M32, m.M42);
        var c3 = new Vector4(m.M13, m.M23, m.M33, m.M43);
        var c4 = new Vector4(m.M14, m.M24, m.M34, m.M44);
        planes[0] = c4 + c1;
        planes[1] = c4 - c1;
        planes[2] = c4 + c2;
        planes[3] = c4 - c2;
        planes[4] = c3;
        planes[5] = c4 - c3;
        for (int i = 0; i < 6; i++)
        {
            float len = new Vector3(planes[i].X, planes[i].Y, planes[i].Z).Length();
            if (len > 0) planes[i] /= len;
        }
    }

    public static bool InView(ReadOnlySpan<Vector4> planes, Vector3 eye, Vector3 c, float radius, bool small, float smallDistance, int count)
    {
        if (float.IsInfinity(radius)) return true;
        if (small && Vector3.Distance(c, eye) - radius > smallDistance) return false;
        for (int i = 0; i < count; i++)
        {
            var pl = planes[i];
            if (pl.X * c.X + pl.Y * c.Y + pl.Z * c.Z + pl.W < -radius) return false;
        }
        return true;
    }

    public static Vector3[] SliceCorners(Matrix4x4 viewInverse, float aspect, float near, float far, float fieldOfView)
    {
        float t = MathF.Tan(fieldOfView * 0.5f);
        var corners = new Vector3[8];
        int k = 0;
        for (int slice = 0; slice < 2; slice++)
        {
            float d = slice == 0 ? near : far;
            foreach (var s in SliceSigns)
                corners[k++] = Vector3.Transform(new Vector3(s.X * t * aspect * d, s.Y * t * d, -d), viewInverse);
        }
        return corners;
    }

    public static Vector3[]? BoxCorners(Vector3 min, Vector3 max, Matrix4x4 lightView)
    {
        if (min.X > max.X) return null;
        min -= new Vector3(ScenePadding);
        max += new Vector3(ScenePadding);
        var centre = (min + max) * 0.5f;
        var extent = (max - min) * 0.5f;
        var corners = new Vector3[AabbCorners.Length];
        for (int i = 0; i < corners.Length; i++)
            corners[i] = Vector3.Transform(AabbCorners[i] * extent + centre, lightView);
        return corners;
    }

    public static (float Near, float Far)? NearAndFar(Vector3[]? points, float minX, float maxX, float minY, float maxY)
    {
        if (points is null) return null;
        float near = float.MaxValue, far = float.MinValue;
        Span<Triangle> triangles = stackalloc Triangle[16];
        Span<int> pass = stackalloc int[3];
        Span<Vector3> pts = stackalloc Vector3[3];
        for (int t = 0; t < 12; t++)
        {
            triangles[0] = new Triangle(points[AabbTriangles[t * 3]], points[AabbTriangles[t * 3 + 1]], points[AabbTriangles[t * 3 + 2]], false);
            int count = 1;
            for (int plane = 0; plane < 4; plane++)
            {
                float edge = plane switch { 0 => minX, 1 => maxX, 2 => minY, _ => maxY };
                int axis = plane < 2 ? 0 : 1;
                for (int i = 0; i < count; i++)
                {
                    if (triangles[i].Culled) continue;
                    var tri = triangles[i];
                    pts[0] = tri.A;
                    pts[1] = tri.B;
                    pts[2] = tri.C;
                    int inside = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        float v = axis == 0 ? pts[k].X : pts[k].Y;
                        pass[k] = plane % 2 == 0 ? (v > edge ? 1 : 0) : (v < edge ? 1 : 0);
                        inside += pass[k];
                    }
                    if (pass[1] != 0 && pass[0] == 0) { (pts[0], pts[1]) = (pts[1], pts[0]); pass[0] = 1; pass[1] = 0; }
                    if (pass[2] != 0 && pass[1] == 0) { (pts[1], pts[2]) = (pts[2], pts[1]); pass[1] = 1; pass[2] = 0; }
                    if (pass[1] != 0 && pass[0] == 0) { (pts[0], pts[1]) = (pts[1], pts[0]); pass[0] = 1; pass[1] = 0; }
                    if (inside == 0)
                        triangles[i] = new Triangle(pts[0], pts[1], pts[2], true);
                    else if (inside == 1)
                    {
                        var d01 = pts[1] - pts[0];
                        var d02 = pts[2] - pts[0];
                        float hit = edge - Axis(pts[0], axis);
                        var p01 = pts[0] + d01 * (hit / Axis(d01, axis));
                        var p02 = pts[0] + d02 * (hit / Axis(d02, axis));
                        triangles[i] = new Triangle(pts[0], p02, p01, false);
                    }
                    else if (inside == 2)
                    {
                        if (count >= triangles.Length) continue;
                        triangles[count] = triangles[i + 1];
                        var d20 = pts[0] - pts[2];
                        var d21 = pts[1] - pts[2];
                        float hit = edge - Axis(pts[2], axis);
                        var p20 = pts[2] + d20 * (hit / Axis(d20, axis));
                        var p21 = pts[2] + d21 * (hit / Axis(d21, axis));
                        triangles[i + 1] = new Triangle(pts[0], pts[1], p20, false);
                        triangles[i] = new Triangle(pts[1], p20, p21, false);
                        count++;
                        i++;
                    }
                    else
                        triangles[i] = new Triangle(pts[0], pts[1], pts[2], false);
                }
            }
            for (int i = 0; i < count; i++)
            {
                if (triangles[i].Culled) continue;
                near = MathF.Min(near, triangles[i].A.Z);
                far = MathF.Max(far, triangles[i].A.Z);
                near = MathF.Min(near, triangles[i].B.Z);
                far = MathF.Max(far, triangles[i].B.Z);
                near = MathF.Min(near, triangles[i].C.Z);
                far = MathF.Max(far, triangles[i].C.Z);
            }
        }
        return near <= far ? (near, far) : null;
    }

    private static float Axis(Vector3 v, int axis) => axis == 0 ? v.X : v.Y;

    private readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C, bool Culled);
}
