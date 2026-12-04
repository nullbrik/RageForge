/* RAGEFORGE - View Settings */

namespace RageForge.Render;

public enum DebugView
{
    Shaded,
    Albedo,
    Normals,
    UvChecker,
    TextureGaps,
    Wireframe,
    Roughness,
    Overdraw,
}

public sealed record ViewSettings
{
    public DebugView View { get; init; }
    public bool Shadows { get; init; } = true;
    public bool ScreenOcclusion { get; init; } = true;
    public bool GameMaterials { get; init; } = true;
    public bool Accumulate { get; init; } = true;
    public bool Grid { get; init; } = true;
    public float AlphaReference { get; init; } = 0.5f;
    public float Wetness { get; init; }
    public bool LinearAlbedo { get; init; }
    public bool AutoExposure { get; init; }
    public float Exposure { get; init; } = 1f;
    public bool Bloom { get; init; }
    public int Slot { get; init; } = -1;
}
