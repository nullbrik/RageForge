/* RAGEFORGE - Camera */

using System.Numerics;

namespace RageForge.Render;

public readonly record struct Camera(Vector3 Eye, Vector3 Target, float FieldOfView = 0.8f, float Near = 0.01f)
{
    public Matrix4x4 View => Matrix4x4.CreateLookAt(Eye, Target, MathF.Abs(Vector3.Normalize(Target - Eye).Y) > 0.9999f ? Vector3.UnitZ : Vector3.UnitY);

    public Matrix4x4 Projection(float aspect, Vector2 jitter = default)
    {
        float y = 1f / MathF.Tan(FieldOfView * 0.5f);
        return new Matrix4x4(
            y / aspect, 0, 0, 0,
            0, y, 0, 0,
            jitter.X, jitter.Y, 0, -1,
            0, 0, Near, 0);
    }

    public float PixelAngle(int height) => 2f * MathF.Tan(FieldOfView * 0.5f) / Math.Max(1, height);

    public static Camera Orbit(Vector3 target, float yaw, float pitch, float distance, float fieldOfView = 0.8f, float near = 0.01f)
    {
        var eye = target + new Vector3(MathF.Cos(pitch) * MathF.Sin(yaw), MathF.Sin(pitch), MathF.Cos(pitch) * MathF.Cos(yaw)) * distance;
        return new Camera(eye, target, fieldOfView, near);
    }
}
