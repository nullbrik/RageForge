/* RAGEFORGE - Model Viewport Accumulate */

using System.Numerics;
using Avalonia.OpenGL;

namespace RageForge.Gui.Controls;

public sealed partial class ModelViewport
{
    private const int AccumulateCap = 32;

    private const string AccumulateFragment = """
        uniform highp sampler2D uFrame;
        uniform float uWeight;
        out vec4 fragColor;
        void main() {
            fragColor = vec4(texelFetch(uFrame, ivec2(gl_FragCoord.xy), 0).rgb, uWeight);
        }
        """;

    private int _accumProgram, _accumFbo, _accumTex, _accumW, _accumH, _accumCount, _uAccumFrame, _uAccumWeight, _uFrameIndex;
    private int _accumVersion = -1;
    private Matrix4x4 _accumView;
    private uint _frameIndex;

    private void InitAccumulate(GlInterface gl, string header)
    {
        _accumProgram = Link(gl, header + SkyVertexShader, header + AccumulateFragment);
        _uAccumFrame = gl.GetUniformLocationString(_accumProgram, "uFrame");
        _uAccumWeight = gl.GetUniformLocationString(_accumProgram, "uWeight");
        _uFrameIndex = gl.GetUniformLocationString(_program, "uFrameIndex");
    }

    private void SetFrameIndex(GlInterface gl) => gl.Uniform1f(_uFrameIndex, _frameIndex % 64);

    private unsafe int Accumulate(GlInterface gl, bool world, Matrix4x4 view, int frame, int w, int h)
    {
        _frameIndex++;
        if (world || _accumProgram == 0 || _blendFunc is not { } blendFunc) return frame;
        if (_accumTex == 0 || _accumW != w || _accumH != h)
        {
            FreeAccumulate(gl);
            _accumTex = gl.GenTexture();
            gl.BindTexture(GL_TEXTURE_2D, _accumTex);
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA16F, w, h, 0, GL_RGBA, GL_HALF_FLOAT, IntPtr.Zero);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
            gl.BindTexture(GL_TEXTURE_2D, 0);
            _accumFbo = gl.GenFramebuffer();
            gl.BindFramebuffer(GL_FRAMEBUFFER, _accumFbo);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, _accumTex, 0);
            if (gl.CheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
            {
                FreeAccumulate(gl);
                _accumProgram = 0;
                return frame;
            }
            (_accumW, _accumH) = (w, h);
            _accumCount = 0;
        }
        if (_accumVersion != _chunkVersion || view != _accumView)
        {
            _accumVersion = _chunkVersion;
            _accumView = view;
            _accumCount = 0;
        }
        gl.BindFramebuffer(GL_FRAMEBUFFER, _accumFbo);
        gl.Viewport(0, 0, w, h);
        gl.UseProgram(_accumProgram);
        gl.Uniform1i(_uAccumFrame, GBufferUnit);
        gl.ActiveTexture(GL_TEXTURE0 + GBufferUnit);
        gl.BindTexture(GL_TEXTURE_2D, frame);
        float weight = 1f / Math.Min(_accumCount + 1, AccumulateCap);
        gl.Uniform1f(_uAccumWeight, weight);
        if (_accumCount > 0)
        {
            gl.Enable(GL_BLEND);
            blendFunc(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);
        }
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);
        gl.Disable(GL_BLEND);
        _accumCount++;
        if (_accumCount < AccumulateCap) RequestNextFrameRendering();
        return _accumTex;
    }

    private void FreeAccumulate(GlInterface gl)
    {
        if (_accumFbo != 0) gl.DeleteFramebuffer(_accumFbo);
        if (_accumTex != 0) gl.DeleteTexture(_accumTex);
        _accumFbo = _accumTex = 0;
        _accumW = _accumH = 0;
    }
}
