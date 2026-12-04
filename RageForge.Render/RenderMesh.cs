/* RAGEFORGE - Render Mesh */

using System.Numerics;
using System.Runtime.InteropServices;

namespace RageForge.Render;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RenderVertex
{
    public const int Size = 40;

    public Vector3 Position;
    public uint Normal;
    public Vector2 Uv0;
    public Vector2 Uv1;
    public uint Colour;
    public float Extra;

    public static uint PackNormal(Vector3 n, float alpha)
    {
        static uint Snorm(float v) => (byte)(sbyte)Math.Clamp(MathF.Round(v * 127f), -127f, 127f);
        return Snorm(n.X) | Snorm(n.Y) << 8 | Snorm(n.Z) << 16 | (uint)Math.Clamp(MathF.Round(alpha * 127f), 0f, 127f) << 24;
    }
}

public sealed class RenderMesh
{
    public required RenderVertex[] Vertices { get; set; }
    public required uint[] Indices { get; init; }
    public required RenderMaterial Material { get; init; }
    public object? Source { get; init; }
    public int Version { get; set; }

    public (Vector3 Min, Vector3 Max) Bounds()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in Vertices)
        {
            if (!float.IsFinite(v.Position.X) || !float.IsFinite(v.Position.Y) || !float.IsFinite(v.Position.Z)) continue;
            min = Vector3.Min(min, v.Position);
            max = Vector3.Max(max, v.Position);
        }
        return (min, max);
    }
}

public sealed class RenderScene
{
    public required IReadOnlyList<RenderMesh> Meshes { get; init; }
    public Matrix4x4 ModelToWorld { get; init; } = Matrix4x4.Identity;
    public Vector3 Center { get; init; }
    public float Radius { get; init; } = 1f;
}
