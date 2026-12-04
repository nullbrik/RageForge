/* RAGEFORGE - Model Viewport Hair Blur */

using Avalonia.OpenGL;

namespace RageForge.Gui.Controls;

public sealed partial class ModelViewport
{
    private const string HairBlurFragment = """
        uniform highp sampler2D uSrc;
        uniform highp sampler2D uMask;
        uniform highp sampler2D uDepth;
        uniform vec4 uBlur;
        out vec4 fragColor;
        void main() {
            ivec2 c = ivec2(gl_FragCoord.xy);
            ivec2 hi = textureSize(uSrc, 0) - 1;
            vec4 centre = texelFetch(uSrc, c, 0);
            int best = 3;
            float depth = 0.0;
            for (int y = -1; y <= 1; y++) {
                for (int x = -1; x <= 1; x++) {
                    int d = abs(x) + abs(y);
                    if (d < best) {
                        ivec2 p = clamp(c + ivec2(x, y), ivec2(0), hi);
                        if (texelFetch(uMask, p, 0).g >= 0.5) {
                            best = d;
                            depth = texelFetch(uDepth, p, 0).r;
                        }
                    }
                }
            }
            if (best > 2) {
                fragColor = centre;
                return;
            }
            float z = uBlur.x / max(depth, 1e-9);
            float s = mix(uBlur.y, uBlur.z, clamp(0.0002 * uBlur.w / max(z, 1e-6), 0.0, 1.0));
            float k = 1.0 / max(s * s, 1e-6);
            float we = exp(-0.5 * k);
            float wc = exp(-k);
            vec3 sum = centre.rgb;
            for (int y = -1; y <= 1; y++) {
                for (int x = -1; x <= 1; x++) {
                    if (x == 0 && y == 0) continue;
                    sum += texelFetch(uSrc, clamp(c + ivec2(x, y), ivec2(0), hi), 0).rgb * (x != 0 && y != 0 ? wc : we);
                }
            }
            fragColor = vec4(sum / (1.0 + 4.0 * we + 4.0 * wc), centre.a);
        }
        """;

    private int _hairBlurProgram, _hairBlurFbo, _hairBlurTex, _hairBlurW, _hairBlurH, _uHairBlur;
    private bool _strandsDrawn;

    private void InitHairBlur(GlInterface gl, string header)
    {
        _hairBlurProgram = Link(gl, header + SkyVertexShader, header + HairBlurFragment);
        if (_hairBlurProgram == 0) return;
        gl.UseProgram(_hairBlurProgram);
        gl.Uniform1i(gl.GetUniformLocationString(_hairBlurProgram, "uSrc"), GBufferUnit);
        gl.Uniform1i(gl.GetUniformLocationString(_hairBlurProgram, "uMask"), GBufferUnit + 1);
        gl.Uniform1i(gl.GetUniformLocationString(_hairBlurProgram, "uDepth"), GBufferUnit + 2);
        _uHairBlur = gl.GetUniformLocationString(_hairBlurProgram, "uBlur");
    }

    private static (float Far, float Near) HairBlurSigmas(float height)
    {
        float near = Math.Clamp(1f, 0.1f, 2f);
        float k = 0.3f + 0.2f * Math.Clamp(height / 720f - 1f, 0f, 1f);
        return (Math.Clamp(k, 0.1f, near), near);
    }

    private void ApplyHairBlur(GlInterface gl, int w, int h)
    {
        if (_hairBlurProgram == 0 || !_strandsDrawn || _lightFbo == 0) return;
        if (_hairBlurTex == 0 || _hairBlurW != w || _hairBlurH != h)
        {
            FreeHairBlur(gl);
            (_hairBlurFbo, _hairBlurTex) = PostTarget(gl, w, h, GL_RGBA16F, GL_RGBA, GL_HALF_FLOAT, false);
            if (gl.CheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
            {
                FreeHairBlur(gl);
                _hairBlurProgram = 0;
                return;
            }
            (_hairBlurW, _hairBlurH) = (w, h);
        }
        gl.BindFramebuffer(GL_READ_FRAMEBUFFER, _lightFbo);
        gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, _hairBlurFbo);
        gl.BlitFramebuffer(0, 0, w, h, 0, 0, w, h, GL_COLOR_BUFFER_BIT, GL_NEAREST);
        gl.BindFramebuffer(GL_FRAMEBUFFER, _lightFbo);
        gl.Viewport(0, 0, w, h);
        gl.UseProgram(_hairBlurProgram);
        var (far, near) = HairBlurSigmas(h);
        _uniform4f?.Invoke(_uHairBlur, CameraNear, far, near, h);
        Input(gl, 0, _hairBlurTex);
        Input(gl, 1, _resolveTex[3]);
        Input(gl, 2, _resolveDepth);
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);
    }

    private void FreeHairBlur(GlInterface gl)
    {
        if (_hairBlurFbo != 0) gl.DeleteFramebuffer(_hairBlurFbo);
        if (_hairBlurTex != 0) gl.DeleteTexture(_hairBlurTex);
        _hairBlurFbo = _hairBlurTex = _hairBlurW = _hairBlurH = 0;
    }
}
