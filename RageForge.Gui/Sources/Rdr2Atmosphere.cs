/* RAGEFORGE - RDR2 Atmosphere */

using RageForge.Gui.Controls;

namespace RageForge.Gui.Sources;

public static class Rdr2Atmosphere
{
    public static Atmosphere From(RageForge.Core.Lighting.Timecycle cycle, double hours) => Atmosphere.At(hours) with { HdrScale = 1f };
}
