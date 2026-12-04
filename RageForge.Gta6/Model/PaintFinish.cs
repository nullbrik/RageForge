/* RAGEFORGE - Paint Finish */

namespace RageForge.Gta6.Model;

public sealed record PaintFinish
{
    public float Metal { get; init; }
    public float Roughness { get; init; } = 0.3f;
    public float ClearCoat { get; init; }
    public float ClearCoatRoughness { get; init; }
    public float FlakeCoverage { get; init; }
    public float FlakeSize { get; init; }
    public float FlakeOrientation { get; init; }
    public float FilmThickness { get; init; }
    public float FilmIor { get; init; } = 1f;
    public float Sheen { get; init; }
    public uint Pearl { get; init; }
    public float PearlAmount { get; init; }
    public float Wear { get; init; }
    public string Label { get; init; } = "";
}
