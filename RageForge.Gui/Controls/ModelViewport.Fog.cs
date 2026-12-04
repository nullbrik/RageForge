/* RAGEFORGE - Model Viewport Fog */

using Avalonia.OpenGL;

namespace RageForge.Gui.Controls;

public sealed partial class ModelViewport
{
    private const string FogDeclarations = """
        uniform vec4 uFogHeight;
        vec3 sceneFog(vec3 c, float dist);

        """;

    private const string FogDefinitions = """

        float heightFogDepth(float h0, float h1, float len, float base, float falloff) {
            float a = h0 - base;
            float b = h1 - base;
            if (a > b) {
                float t = a;
                a = b;
                b = t;
            }
            float below = 0.0;
            float above = 0.0;
            float span = b - a;
            if (span < 1e-3) {
                return len * exp(-max(a, 0.0) / falloff);
            }
            float k = len / span;
            if (a < 0.0) below = (min(b, 0.0) - a) * k;
            float lo = max(a, 0.0);
            if (b > lo) above = falloff * (exp(-lo / falloff) - exp(-b / falloff)) * k;
            return below + above;
        }

        vec3 sceneFog(vec3 c, float dist) {
            if (uFogHeight.z < 0.5) return applyFog(c, uFog, dist);
            float depth = heightFogDepth(uEye.y, vWorld.y, dist, uFogHeight.x, max(uFogHeight.y, 1.0));
            float amount = 1.0 - exp(-uFog.w * uFogHeight.w * depth);
            return mix(c, uFog.rgb, clamp(amount, 0.0, 1.0));
        }

        """;

    private int _uFogHeight = -1;

    private void LocateFog(GlInterface gl) => _uFogHeight = gl.GetUniformLocationString(_program, "uFogHeight");

    private void PrepareFog(bool world, Atmosphere a)
    {
        bool on = world && a.FogFalloff > 0f;
        _uniform4f?.Invoke(_uFogHeight, a.FogHeight, a.FogFalloff, on ? 1f : 0f, HeightFogScale);
    }

    private const float HeightFogScale = 1f;
}
