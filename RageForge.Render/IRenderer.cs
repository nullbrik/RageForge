/* RAGEFORGE - Renderer Contract */

namespace RageForge.Render;

public sealed record HairTable(float[] Values, int Channels, int Width, int Height, int Depth);

public sealed record HairTables(HairTable Fibre, HairTable Azimuth, HairTable Reflectance, HairTable Colour);

public sealed record FrameRequest
{
    public required Camera Camera { get; init; }
    public required ViewSettings View { get; init; }
    public required SkySettings Sky { get; init; }
    public HairTables? Hair { get; init; }
    public bool Moving { get; init; }
    public double Time { get; init; }
    public PaintOverrideLook? Paint { get; init; }
    public System.Numerics.Vector3[]? Lamps { get; init; }
    public double DeltaTime { get; init; }
    public WorldFrame? World { get; init; }
}

public readonly record struct RenderStats(double CpuMs, double GpuMs, int Draws, long Triangles, long TextureBytes, int AccumulatedFrames, string Adapter);

public interface IRenderer : IDisposable
{
    string Name { get; }

    RenderStats Stats { get; }

    void Attach(nint window, int width, int height);

    void Resize(int width, int height);

    void SetScene(RenderScene? scene);

    void UpdateVertices(RenderMesh mesh);

    bool Render(FrameRequest frame);
}
