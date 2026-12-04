/* RAGEFORGE - Model Viewport Occlusion */

using System.Numerics;
using Avalonia;
using Avalonia.OpenGL;

namespace RageForge.Gui.Controls;

public sealed partial class ModelViewport
{
    public static readonly StyledProperty<bool> ScreenOcclusionProperty =
        AvaloniaProperty.Register<ModelViewport, bool>(nameof(ScreenOcclusion), true);

    public bool ScreenOcclusion
    {
        get => GetValue(ScreenOcclusionProperty);
        set => SetValue(ScreenOcclusionProperty, value);
    }

    private const int OcclusionUnit = 11;

    private const string OcclusionDeclarations = """
        uniform int uOcclusionOn;
        uniform highp sampler2D uSceneDepth;
        uniform mat4 uViewProj;
        uniform mat4 uInvViewProj;
        uniform vec4 uScreen;
        uniform float uOcclusionRadius;

        """;

    private const string OcclusionDefinitions = """

        float sceneNearness(ivec2 p) {
            ivec2 lim = ivec2(uScreen.xy) - 1;
            float d = texelFetch(uSceneDepth, clamp(p, ivec2(0), lim), 0).r;
            return uScreen.w > 0.5 ? d : 1.0 - d;
        }

        vec3 scenePoint(vec2 pixel, float depth) {
            float z = uScreen.w > 0.5 ? depth : depth * 2.0 - 1.0;
            vec4 w = uInvViewProj * vec4(pixel / uScreen.xy * 2.0 - 1.0, z, 1.0);
            return w.xyz / w.w;
        }

        float strandOpenness() {
            if (uOcclusionOn == 0) return 1.0;
            ivec2 p = ivec2(gl_FragCoord.xy);
            float z = (uScreen.w > 0.5 ? gl_FragCoord.z : 1.0 - gl_FragCoord.z) + 1e-5;
            float open = 0.0;
            float total = 0.0;
            for (int y = -2; y <= 2; y++) {
                for (int x = -2; x <= 2; x++) {
                    if (x == 0 || y == 0) continue;
                    float w = 1.0 / float(abs(x) + abs(y));
                    total += w;
                    if (sceneNearness(p + ivec2(x, y)) <= z) open += w;
                }
            }
            return open / total;
        }

        float screenOcclusion(vec3 n) {
            if (uOcclusionOn == 0) return 1.0;
            vec4 c = uViewProj * vec4(vWorld, 1.0);
            if (c.w <= 1e-4) return 1.0;
            float radius = clamp(uScreen.z / c.w, 2.0, 64.0);
            float noise = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
            float sum = 0.0;
            for (int i = 0; i < 6; i++) {
                float a = (float(i) + noise) * 1.0471976;
                vec2 dir = vec2(cos(a), sin(a));
                float best = 0.0;
                for (int k = 0; k < 3; k++) {
                    float t = (float(k) + 0.5 + 0.5 * noise) / 3.0;
                    vec2 q = floor(gl_FragCoord.xy + dir * radius * t) + 0.5;
                    if (q.x < 0.0 || q.y < 0.0 || q.x >= uScreen.x || q.y >= uScreen.y) continue;
                    float dep = texelFetch(uSceneDepth, ivec2(q), 0).r;
                    float near = uScreen.w > 0.5 ? dep : 1.0 - dep;
                    if (near <= 0.0) continue;
                    vec3 dv = scenePoint(q, dep) - vWorld;
                    float len = length(dv);
                    if (len < 1e-5) continue;
                    best = max(best, max(dot(n, dv / len) - 0.1, 0.0) * clamp(1.0 - len / uOcclusionRadius, 0.0, 1.0));
                }
                sum += best;
            }
            return clamp(1.0 - sum / 6.0, 0.0, 1.0);
        }

        """;

    private int _occlusionFbo, _occlusionDepth, _occlusionW, _occlusionH;
    private bool _occlusionReady;
    private int _uOcclusionOn, _uSceneDepth, _uViewProj, _uInvViewProj, _uScreen, _uOcclusionRadius;

    private void LocateOcclusion(GlInterface gl)
    {
        _uOcclusionOn = gl.GetUniformLocationString(_program, "uOcclusionOn");
        _uSceneDepth = gl.GetUniformLocationString(_program, "uSceneDepth");
        _uViewProj = gl.GetUniformLocationString(_program, "uViewProj");
        _uInvViewProj = gl.GetUniformLocationString(_program, "uInvViewProj");
        _uScreen = gl.GetUniformLocationString(_program, "uScreen");
        _uOcclusionRadius = gl.GetUniformLocationString(_program, "uOcclusionRadius");
    }

    private bool EnsureOcclusionTarget(GlInterface gl, int w, int h)
    {
        if (_occlusionFbo != 0 && w == _occlusionW && h == _occlusionH) return true;
        FreeOcclusion(gl);
        _occlusionDepth = gl.GenTexture();
        gl.BindTexture(GL_TEXTURE_2D, _occlusionDepth);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_DEPTH_COMPONENT32F, w, h, 0, GL_DEPTH_COMPONENT, GL_FLOAT, IntPtr.Zero);
        gl.BindTexture(GL_TEXTURE_2D, 0);
        _occlusionFbo = gl.GenFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, _occlusionFbo);
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_TEXTURE_2D, _occlusionDepth, 0);
        if (gl.CheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
        {
            FreeOcclusion(gl);
            return false;
        }
        _occlusionW = w;
        _occlusionH = h;
        return true;
    }

    private void FreeOcclusion(GlInterface gl)
    {
        if (_occlusionFbo != 0) gl.DeleteFramebuffer(_occlusionFbo);
        if (_occlusionDepth != 0) gl.DeleteTexture(_occlusionDepth);
        _occlusionFbo = _occlusionDepth = _occlusionW = _occlusionH = 0;
        _occlusionReady = false;
    }

    private unsafe void RenderOcclusionDepth(GlInterface gl, bool world, Matrix4x4 model, Matrix4x4 mvp, Vector3 eyeModel, int w, int h, bool reversed, int target)
    {
        _frameW = w;
        _frameH = h;
        _occlusionReady = false;
        UpdateSolo(world);
        if (world || !ScreenOcclusion || _shadowProgram == 0 || _chunks.Count == 0 || !EnsureOcclusionTarget(gl, w, h)) return;
        gl.BindFramebuffer(GL_FRAMEBUFFER, _occlusionFbo);
        gl.Viewport(0, 0, w, h);
        gl.ClearDepth(reversed ? 0f : 1f);
        gl.Clear(GL_DEPTH_BUFFER_BIT);
        gl.Enable(GL_DEPTH_TEST);
        gl.DepthFunc(reversed ? GL_GEQUAL : GL_LEQUAL);
        gl.Disable(GL_CULL_FACE);
        gl.UseProgram(_shadowProgram);
        gl.Uniform1i(_sLodOn, 0);
        gl.Uniform1i(_sInstanced, 0);
        gl.Uniform1i(_sUseArray, 0);
        gl.UniformMatrix4fv(_sMvp, 1, false, &mvp);
        var centre = EyeModelOf(model, _center);
        var toEye = eyeModel - centre;
        var viewDir = toEye.LengthSquared() > 1e-12f ? Vector3.Normalize(toEye) : Vector3.UnitZ;
        _uniform3f?.Invoke(_sLightModel, viewDir.X, viewDir.Y, viewDir.Z);
        gl.ActiveTexture(GL_TEXTURE0);
        int strandState = -1, cutoutState = -1, bound = -1;
        float alphaRef = -1f;
        foreach (var chunk in _chunks.Values)
            foreach (var b in chunk.Batches)
            {
                var m = b.Mesh;
                if (m.Blend || !SlotShown(m) || m.IsArray) continue;
                int strand = m.Strand ? 1 : 0;
                if (strand != strandState) { gl.Uniform1i(_sStrand, strand); strandState = strand; }
                int cutout = (m.Cutout || m.Coverage) && !m.Strand && m.Texture is not null ? 1 : 0;
                if (cutout != cutoutState) { gl.Uniform1i(_sCutout, cutout); cutoutState = cutout; }
                if (cutout == 1)
                {
                    float r = m.Coverage && !m.Cutout ? CoverageShadowAlpha : (float)AlphaReference;
                    if (r != alphaRef) { gl.Uniform1f(_sAlphaRef, r); alphaRef = r; }
                    if (m.Texture!.Name != bound) { gl.BindTexture(GL_TEXTURE_2D, m.Texture.Name); bound = m.Texture.Name; }
                }
                gl.BindVertexArray(m.Vao);
                gl.DrawElements(GL_TRIANGLES, StrandDepthCount(m), m.IndexType, IntPtr.Zero);
            }
        gl.BindVertexArray(0);
        gl.Uniform1i(_sStrand, 0);
        gl.Uniform1i(_sCutout, 0);
        gl.BindFramebuffer(GL_FRAMEBUFFER, target);
        gl.Viewport(0, 0, w, h);
        gl.DepthFunc(reversed ? GL_GEQUAL : GL_LEQUAL);
        _occlusionReady = true;
    }

    private unsafe void PrepareOcclusion(GlInterface gl, bool world, Matrix4x4 vp, Vector3 eye, int w, int h, bool reversed)
    {
        bool on = !world && _occlusionReady;
        gl.Uniform1i(_uOcclusionOn, on ? 1 : 0);
        gl.Uniform1i(_uSceneDepth, OcclusionUnit);
        if (!on) return;
        gl.ActiveTexture(GL_TEXTURE0 + OcclusionUnit);
        gl.BindTexture(GL_TEXTURE_2D, _occlusionDepth);
        gl.ActiveTexture(GL_TEXTURE0);
        gl.UniformMatrix4fv(_uViewProj, 1, false, &vp);
        var inverse = Matrix4x4.Invert(vp, out var inv) ? inv : Matrix4x4.Identity;
        gl.UniformMatrix4fv(_uInvViewProj, 1, false, &inverse);
        float radius = Math.Clamp(_radius * 0.08f, 0.04f, 1.5f);
        gl.Uniform1f(_uOcclusionRadius, radius);
        _uniform4f?.Invoke(_uScreen, w, h, radius * 0.5f * h / MathF.Tan(0.4f), reversed ? 1f : 0f);
    }
}
