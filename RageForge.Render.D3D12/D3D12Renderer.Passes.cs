/* RAGEFORGE - D3D12 Renderer Passes */

using System.Numerics;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.Mathematics;

namespace RageForge.Render.D3D12;

public sealed partial class D3D12Renderer
{
    private static float Halton(int index, int radix)
    {
        float result = 0f, f = 1f;
        while (index > 0)
        {
            f /= radix;
            result += f * (index % radix);
            index /= radix;
        }
        return result;
    }

    private static float Untonemapped(float display)
    {
        float target = display <= 0.04045f ? display / 12.92f : MathF.Pow((display + 0.055f) / 1.055f, 2.4f);
        float lo = 0f, hi = 16f;
        for (int i = 0; i < 40; i++)
        {
            float mid = (lo + hi) * 0.5f;
            float v = mid * 1.65f;
            float curve = (v * (v + 0.0245786f) - 0.000090537f) / (v * (0.983729f * v + 0.4329510f) + 0.238081f);
            if (curve < target) lo = mid;
            else hi = mid;
        }
        return (lo + hi) * 0.5f;
    }

    private static Vector4 V4(Vector3 v, float w = 0f) => new(v, w);

    private FrameConstants BuildConstants(FrameRequest frame, ScreenTargets t, out bool shadowed)
    {
        var scene = _scene;
        var model = scene?.ModelToWorld ?? Matrix4x4.Identity;
        if (!Matrix4x4.Invert(model, out var toModel)) toModel = Matrix4x4.Identity;
        float aspect = t.Width / (float)t.Height;
        var jitter = Vector2.Zero;
        if (frame.View.Accumulate && _accumCount > 0)
            jitter = new Vector2((Halton(_accumCount + 1, 2) - 0.5f) * 2f / t.Width, (Halton(_accumCount + 1, 3) - 0.5f) * 2f / t.Height);
        var camera = frame.Camera;
        var view = camera.View;
        var viewProj = view * camera.Projection(aspect, jitter);
        if (!Matrix4x4.Invert(viewProj, out var inverse)) inverse = Matrix4x4.Identity;
        var sky = frame.Sky;
        var light = sky.KeyDirection == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(sky.KeyDirection);
        var center = scene?.Center ?? Vector3.Zero;
        float radius = MathF.Max(scene?.Radius ?? 1f, 0.01f);
        float r = MathF.Max(2f * radius * 0.55f + 0.7f, 1f);
        var up = MathF.Abs(light.Y) > 0.95f ? Vector3.UnitX : Vector3.UnitY;
        var shadowVp = Matrix4x4.CreateLookAt(center + light * (r + 1f), center, up) * Matrix4x4.CreateOrthographicOffCenter(-r, r, -r, r, 0.1f, 2f * r + 2f);
        shadowed = frame.View.Shadows && scene is not null && _meshes.Count > 0;
        var eyeModel = Vector3.Transform(camera.Eye, toModel);
        var centreModel = Vector3.Transform(center, toModel);
        var toEye = eyeModel - centreModel;
        var viewDirModel = toEye.LengthSquared() > 1e-12f ? Vector3.Normalize(toEye) : Vector3.UnitZ;
        var lightModel = Vector3.Normalize(Vector3.TransformNormal(light, toModel));
        float occlusionRadius = Math.Clamp(radius * 0.08f, 0.04f, 1.5f);
        bool hairReady = Array.TrueForAll(_hair, h => h is not null);
        var physical = sky.Physical;
        bool skyLight = physical is not null && _transmittance is not null && _multi is not null;
        var flags = FrameFlags.None;
        if (sky.Studio) flags |= FrameFlags.Studio;
        if (skyLight) flags |= FrameFlags.SkyLight;
        if (hairReady) flags |= FrameFlags.HairTables;
        if (frame.View.GameMaterials) flags |= FrameFlags.Look;
        if (frame.View.ScreenOcclusion) flags |= FrameFlags.Occlusion;
        if (shadowed) flags |= FrameFlags.Shadows;
        var c = new FrameConstants
        {
            ViewProj = viewProj,
            InvViewProj = inverse,
            ModelMatrix = model,
            ShadowViewProj = shadowVp,
            OcclusionViewProj = viewProj,
            EyePos = V4(camera.Eye, (float)(frame.Time % 100000.0)),
            EyeModel = V4(eyeModel, camera.PixelAngle(t.Height)),
            LightDir = V4(light),
            LightModel = V4(lightModel),
            LightColour = V4(sky.KeyColour),
            FillDir = V4(sky.FillDirection == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(sky.FillDirection), sky.FillStrength),
            SkyAmbient = V4(sky.SkyAmbient),
            GroundAmbient = V4(sky.GroundAmbient),
            FogColour = V4(sky.FogColour, sky.FogDensity),
            FogShape = new Vector4(sky.FogHeight, sky.FogFalloff, sky.FogFalloff > 0f ? 1f : 0f, 1f),
            ScreenSize = new Vector4(t.Width, t.Height, occlusionRadius * 0.5f * t.Height / MathF.Tan(camera.FieldOfView * 0.5f), _frameIndex % 64),
            ShadowParams = new Vector4(1f / ShadowSize, ShadowBias, shadowed ? 1f : 0f, 0f),
            Bindings0 = new UInt4((uint)_shadowMap.Srv, (uint)t.Occlusion.Srv, (uint)(_hair[0]?.Srv ?? 0), (uint)(_hair[1]?.Srv ?? 0)),
            Bindings1 = new UInt4((uint)(_hair[2]?.Srv ?? 0), (uint)(_hair[3]?.Srv ?? 0), (uint)_skyView.Srv, (uint)(_transmittance?.Srv ?? 0)),
            Bindings2 = new UInt4((uint)(_multi?.Srv ?? 0), (uint)frame.View.View, (uint)flags, _frameIndex % 64),
            Misc = new Vector4(frame.View.AlphaReference, frame.View.Wetness, occlusionRadius, 0f),
            Background = new Vector4(Untonemapped(sky.Background.X), Untonemapped(sky.Background.Y), Untonemapped(sky.Background.Z), 1f),
            ViewDirModel = V4(viewDirModel),
            HairBlur = HairBlurParams(frame, t),
            ExposureParams = ExposureParameters(frame),
            PaintLampSettings = new Vector4(frame.Lamps is not null ? 1f : 0f, 0f, 0f, 0f),
        };
        if (sky.Gradient is { } gradient && !skyLight)
        {
            c.GradientZenith = V4(gradient.Zenith, gradient.Night);
            c.GradientHorizon = V4(gradient.Horizon, gradient.CloudCover);
            c.GradientSun = V4(gradient.Sun == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(gradient.Sun), (float)(frame.Time % 100000.0));
            c.GradientSunColour = V4(gradient.SunColour, 1f);
            c.Bindings2.Z |= (uint)FrameFlags.GradientSky;
        }
        if (physical is not null)
        {
            for (int k = 0; k < 9; k++)
                c.SkySh[k] = V4(k < physical.Sh.Length ? physical.Sh[k] : Vector3.Zero);
            var sun = physical.SunDirection == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(physical.SunDirection);
            c.SkySunDir = V4(sun, 1f);
            c.SkySunColour = V4(physical.SunGlow);
            var m = physical.Medium;
            c.Rayleigh = m.Rayleigh;
            c.Mie = m.Mie;
            c.MieExtra = m.MieExtra;
            c.Ozone = m.Ozone;
            c.OzoneShape = m.OzoneShape;
            c.Planet = m.Planet;
            c.SunDirW = V4(sun, 1f);
            c.MoonDirW = V4(physical.MoonDirection, physical.MoonWeight);
            c.SkyDraw = new Vector4(physical.Norm, physical.Night, physical.CloudCover, (float)(frame.Time % 100000.0));
        }
        if (frame.Lamps is { } lamps)
            for (int k = 0; k < Math.Min(lamps.Length, 16); k++)
                c.PaintLamps[k] = new Vector4(lamps[k], 0f);
        return c;
    }

    private void SetPass(ID3D12GraphicsCommandList list, uint x, uint y = 0, uint z = 0, uint w = 0)
    {
        Span<uint> pass = [x, y, z, w];
        list.SetGraphicsRoot32BitConstants(1, pass);
    }

    private enum StrandCut
    {
        None,
        Main,
        Shadow,
        Depth,
    }

    private void Draw(ID3D12GraphicsCommandList list, GpuMesh mesh, float alphaReference, ref int draws, ref long triangles, StrandCut cut = StrandCut.None)
    {
        var constants = mesh.Draw;
        constants.AlphaReference = alphaReference;
        uint count = mesh.IndexCount;
        var material = mesh.Source.Material;
        if (cut != StrandCut.None && material.Strand is { } strand
            && (cut switch { StrandCut.Main => strand.Indices, StrandCut.Shadow => strand.ShadowIndices, _ => strand.DepthIndices }) is { } indices)
        {
            int drawn = Math.Clamp(indices(Vector3.Distance(_eye, mesh.Center), (int)count), 0, (int)count);
            constants.StrandPiece.X = cut == StrandCut.Main ? Math.Clamp(count / (float)Math.Max(drawn, 1), 1f, 50f) : 1f;
            count = (uint)drawn;
            if (count == 0) return;
        }
        if (material.Paint is { } own) ApplyPaint(ref constants, own, _paint);
        if (material.Wear is { } wear) constants.WearSettings = new Vector4(PartWearLook.Code(wear, _paint), 0f, 0f, 0f);
        list.SetGraphicsRootConstantBufferView(2, _ring.Constants(constants));
        list.IASetIndexBuffer(mesh.Indices.GPUVirtualAddress, mesh.IndexCount * sizeof(uint), true);
        list.DrawIndexedInstanced(count, 1, 0, 0, 0);
        draws++;
        triangles += count / 3;
    }

    private static void ApplyPaint(ref DrawConstants c, PaintLook own, PaintOverrideLook? over)
    {
        var f = over?.Finish ?? own;
        c.PaintBase = new Vector4(own.Painted ? 1f : 0f, own.Metal, f.Roughness >= 0 ? f.Roughness : own.Roughness, over?.Wear ?? f.Wear);
        c.PaintCoat = new Vector4(f.ClearCoat, f.ClearCoatRoughness, f.FlakeCoverage, f.FlakeSize);
        c.PaintFilm = new Vector4(f.FilmThickness, f.FilmIor, f.Sheen, f.FlakeOrientation);
        c.PaintColour = over?.Colour is { } colour ? new Vector4(colour, 1f) : Vector4.Zero;
    }

    private void ShadowPass(ID3D12GraphicsCommandList list, FrameRequest frame)
    {
        _shadowMap.Transition(list, ResourceStates.DepthWrite);
        var dsv = _device.Depths.Cpu(_shadowMap.Dsv);
        list.OMSetRenderTargets(0, Array.Empty<CpuDescriptorHandle>().AsSpan(), false, dsv);
        list.ClearDepthStencilView(dsv, ClearFlags.Depth, 1f, 0);
        list.RSSetViewport(0, 0, ShadowSize, ShadowSize);
        list.RSSetScissorRect(ShadowSize, ShadowSize);
        list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        list.SetPipelineState(_pipelines.Shadow);
        SetPass(list, 0);
        int draws = 0;
        long triangles = 0;
        foreach (var mesh in _drawn)
        {
            if (mesh.Pass is MeshPass.Blend or MeshPass.Decal or MeshPass.Coverage) continue;
            Draw(list, mesh, frame.View.AlphaReference, ref draws, ref triangles, StrandCut.Shadow);
        }
        _shadowMap.Transition(list, ShaderRead);
    }

    private bool OcclusionPass(ID3D12GraphicsCommandList list, FrameRequest frame, ScreenTargets t)
    {
        if (_meshes.Count == 0) return false;
        t.Occlusion.Transition(list, ResourceStates.DepthWrite);
        var dsv = _device.Depths.Cpu(t.Occlusion.Dsv);
        list.OMSetRenderTargets(0, Array.Empty<CpuDescriptorHandle>().AsSpan(), false, dsv);
        list.ClearDepthStencilView(dsv, ClearFlags.Depth, 0f, 0);
        list.RSSetViewport(0, 0, t.Width, t.Height);
        list.RSSetScissorRect(t.Width, t.Height);
        list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        SetPass(list, 1);
        int draws = 0;
        long triangles = 0;
        ID3D12PipelineState? bound = null;
        foreach (var mesh in _drawn)
        {
            if (mesh.Pass is MeshPass.Blend or MeshPass.Decal) continue;
            bool masked = mesh.Pass is MeshPass.Cutout or MeshPass.Coverage && (mesh.Draw.Flags & DrawFlags.Albedo) != 0;
            var pso = masked ? _pipelines.OcclusionMasked : _pipelines.OcclusionOpaque;
            if (!ReferenceEquals(pso, bound))
            {
                list.SetPipelineState(pso);
                bound = pso;
            }
            float alpha = mesh.Pass == MeshPass.Coverage ? CoverageShadowAlpha : frame.View.AlphaReference;
            Draw(list, mesh, alpha, ref draws, ref triangles, StrandCut.Depth);
        }
        t.Occlusion.Transition(list, ShaderRead);
        return true;
    }

    private void MainPass(ID3D12GraphicsCommandList list, FrameRequest frame, ScreenTargets t, bool skyLight, ref int draws, ref long triangles)
    {
        t.Scene.Transition(list, ResourceStates.RenderTarget);
        t.StrandMask.Transition(list, ResourceStates.RenderTarget);
        t.SceneDepth.Transition(list, ResourceStates.DepthWrite);
        var rtv = _device.Targets.Cpu(t.Scene.Rtv);
        var mask = _device.Targets.Cpu(t.StrandMask.Rtv);
        var dsv = _device.Depths.Cpu(t.SceneDepth.Dsv);
        Span<CpuDescriptorHandle> targets = [rtv, mask];
        list.OMSetRenderTargets(2, targets, false, dsv);
        var bg = frame.Sky.Background;
        list.ClearRenderTargetView(rtv, new Color4(Untonemapped(bg.X), Untonemapped(bg.Y), Untonemapped(bg.Z), 1f));
        list.ClearRenderTargetView(mask, new Color4(0f, 0f, 0f, 0f));
        list.ClearDepthStencilView(dsv, ClearFlags.Depth, 0f, 0);
        list.RSSetViewport(0, 0, t.Width, t.Height);
        list.RSSetScissorRect(t.Width, t.Height);
        list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        SetPass(list, 0, (uint)Math.Max(_gridView, 0));
        float alphaRef = frame.View.AlphaReference;

        if (frame.View.View == DebugView.Overdraw)
        {
            list.SetPipelineState(_pipelines.Overdraw);
            foreach (var mesh in _drawn) Draw(list, mesh, alphaRef, ref draws, ref triangles);
            return;
        }

        list.SetPipelineState(_pipelines.PrepassOpaque);
        foreach (var mesh in _drawn)
            if (mesh.Pass == MeshPass.Opaque) Draw(list, mesh, alphaRef, ref draws, ref triangles);
        list.SetPipelineState(_pipelines.PrepassMasked);
        foreach (var mesh in _drawn)
            if (mesh.Pass == MeshPass.Cutout) Draw(list, mesh, alphaRef, ref draws, ref triangles);

        list.SetPipelineState(_pipelines.Opaque);
        foreach (var mesh in _drawn)
            if (mesh.Pass is MeshPass.Opaque or MeshPass.Cutout) Draw(list, mesh, alphaRef, ref draws, ref triangles);
        list.SetPipelineState(_pipelines.Coverage);
        foreach (var mesh in _drawn)
            if (mesh.Pass == MeshPass.Coverage) Draw(list, mesh, alphaRef, ref draws, ref triangles);
        list.SetPipelineState(_pipelines.Strand);
        _strandsDrawn = false;
        foreach (var mesh in _drawn)
            if (mesh.Pass == MeshPass.Strand)
            {
                Draw(list, mesh, alphaRef, ref draws, ref triangles, StrandCut.Main);
                _strandsDrawn = true;
            }

        if (skyLight && frame.Sky.Physical is { DrawBackground: true })
        {
            list.SetPipelineState(_pipelines.Sky);
            list.DrawInstanced(3, 1, 0, 0);
        }
        else if (frame.Sky.Gradient is not null)
        {
            list.SetPipelineState(_pipelines.GradientSky);
            list.DrawInstanced(3, 1, 0, 0);
        }
        else if (frame.View.Grid && _gridCount > 0)
        {
            list.SetPipelineState(_pipelines.Grid);
            list.IASetPrimitiveTopology(PrimitiveTopology.LineList);
            list.DrawInstanced(_gridCount, 1, 0, 0);
            list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        }

        list.SetPipelineState(_pipelines.Decal);
        foreach (var mesh in _drawn)
            if (mesh.Pass == MeshPass.Decal) Draw(list, mesh, alphaRef, ref draws, ref triangles);
        var eye = frame.Camera.Eye;
        var blended = _blended;
        blended.Clear();
        for (int i = 0; i < _drawn.Count; i++)
            if (_drawn[i].Pass == MeshPass.Blend) blended.Add((_drawn[i], Vector3.DistanceSquared(_drawn[i].Center, eye), i));
        if (blended.Count > 0)
        {
            blended.Sort(static (a, b) => b.Distance.CompareTo(a.Distance) is var order and not 0 ? order : a.Order.CompareTo(b.Order));
            list.SetPipelineState(_pipelines.Blend);
            foreach (var (mesh, _, _) in blended) Draw(list, mesh, alphaRef, ref draws, ref triangles);
        }

        if (frame.View.View == DebugView.Wireframe)
        {
            list.SetPipelineState(_pipelines.Wire);
            foreach (var mesh in _drawn)
                if (mesh.Pass != MeshPass.Strand) Draw(list, mesh, alphaRef, ref draws, ref triangles);
        }
    }

    private TargetTexture ResolveScene(ID3D12GraphicsCommandList list, ScreenTargets t)
    {
        t.Scene.Transition(list, ResourceStates.ResolveSource);
        t.Resolved.Transition(list, ResourceStates.ResolveDest);
        list.ResolveSubresource(t.Resolved.Resource, 0, t.Scene.Resource, 0, Pipelines.SceneFormat);
        t.Scene.Transition(list, ResourceStates.RenderTarget);
        if (!_strandsDrawn) return t.Resolved;
        _profiler.Push(list, "Hair blur");
        t.StrandMask.Transition(list, ResourceStates.ResolveSource);
        t.StrandResolved.Transition(list, ResourceStates.ResolveDest);
        list.ResolveSubresource(t.StrandResolved.Resource, 0, t.StrandMask.Resource, 0, Pipelines.StrandMaskFormat);
        t.StrandMask.Transition(list, ResourceStates.RenderTarget);
        t.StrandResolved.Transition(list, ResourceStates.NonPixelShaderResource);
        t.Resolved.Transition(list, ResourceStates.NonPixelShaderResource);
        t.SceneDepth.Transition(list, ResourceStates.NonPixelShaderResource);
        t.Blurred.Transition(list, ResourceStates.UnorderedAccess);
        list.SetPipelineState(_pipelines.HairBlur);
        Span<uint> pass = [(uint)t.Resolved.Srv, (uint)t.StrandResolved.Srv, (uint)t.SceneDepth.Srv, (uint)t.Blurred.Uav];
        list.SetComputeRoot32BitConstants(1, pass);
        list.Dispatch((uint)(t.Width + 7) / 8, (uint)(t.Height + 7) / 8, 1);
        t.SceneDepth.Transition(list, ResourceStates.DepthWrite);
        _profiler.Pop(list);
        return t.Blurred;
    }

    private int ResolveAndAccumulate(ID3D12GraphicsCommandList list, FrameRequest frame, ScreenTargets t)
    {
        var resolved = ResolveScene(list, t);
        if (frame.View.AutoExposure)
        {
            resolved.Transition(list, ShaderRead);
            return -1 - resolved.Srv;
        }
        if (!frame.View.Accumulate)
        {
            resolved.Transition(list, ShaderRead);
            return resolved.Srv;
        }
        resolved.Transition(list, ResourceStates.NonPixelShaderResource);
        t.History.Transition(list, ResourceStates.UnorderedAccess);
        float weight = 1f / Math.Min(_accumCount + 1, AccumulateCap);
        list.SetPipelineState(_pipelines.Accumulate);
        Span<uint> pass = [(uint)resolved.Srv, (uint)t.History.Uav, BitConverter.SingleToUInt32Bits(weight), 0];
        list.SetComputeRoot32BitConstants(1, pass);
        list.Dispatch((uint)(t.Width + 7) / 8, (uint)(t.Height + 7) / 8, 1);
        t.History.Transition(list, ShaderRead);
        _accumCount++;
        return t.History.Srv;
    }

    private void Present(ID3D12GraphicsCommandList list, int slot, int source)
    {
        var back = _backBuffers[slot];
        list.ResourceBarrierTransition(back, ResourceStates.Present, ResourceStates.RenderTarget);
        var rtv = _device.Targets.Cpu(_backRtv[slot]);
        list.OMSetRenderTargets(rtv, null);
        list.RSSetViewport(0, 0, _targets!.Width, _targets.Height);
        list.RSSetScissorRect(_targets.Width, _targets.Height);
        list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        if (source < 0)
        {
            list.SetPipelineState(_pipelines.Exposure);
            SetPass(list, (uint)(-1 - source), (uint)_targets.Bloom[0].Srv, (uint)_lumAdapted.Srv, _encodeOutput ? 1u : 0u);
        }
        else
        {
            list.SetPipelineState(_pipelines.Tonemap);
            SetPass(list, (uint)source, BitConverter.SingleToUInt32Bits(1f));
        }
        list.DrawInstanced(3, 1, 0, 0);
        DrawOverlays(list, _targets.Width, _targets.Height);
        if (_captureRequested)
        {
            list.ResourceBarrierTransition(back, ResourceStates.RenderTarget, ResourceStates.CopySource);
            var desc = back.Description;
            var layouts = new PlacedSubresourceFootPrint[1];
            var rows = new uint[1];
            var sizes = new ulong[1];
            _device.Device.GetCopyableFootprints(desc, 0, 1, 0, layouts, rows, sizes, out ulong total);
            _captureBuffer?.Dispose();
            _captureBuffer = _device.CreateBuffer(total, HeapType.Readback, ResourceStates.CopyDest);
            _captureLayout = layouts[0];
            list.CopyTextureRegion(new TextureCopyLocation(_captureBuffer, layouts[0]), 0, 0, 0, new TextureCopyLocation(back, 0), null);
            list.ResourceBarrierTransition(back, ResourceStates.CopySource, ResourceStates.Present);
            return;
        }
        list.ResourceBarrierTransition(back, ResourceStates.RenderTarget, ResourceStates.Present);
    }

    private readonly List<(GpuMesh Mesh, float Distance, int Order)> _blended = [];
    private bool _captureRequested;
    private ID3D12Resource? _captureBuffer;
    private PlacedSubresourceFootPrint _captureLayout;

    public IReadOnlyList<string> DebugMessages() => _device.DrainMessages();

    public unsafe (byte[] Rgba, int Width, int Height)? Capture(FrameRequest frame)
    {
        if (_targets is not { } t) return null;
        _captureRequested = true;
        try
        {
            Render(frame);
        }
        finally
        {
            _captureRequested = false;
        }
        _device.WaitIdle();
        if (_captureBuffer is not { } buffer) return null;
        var footprint = _captureLayout.Footprint;
        var pixels = new byte[t.Width * t.Height * 4];
        void* mapped;
        buffer.Map(0, null, &mapped).CheckError();
        for (int y = 0; y < t.Height; y++)
            new ReadOnlySpan<byte>((byte*)mapped + (long)y * footprint.RowPitch, t.Width * 4).CopyTo(pixels.AsSpan(y * t.Width * 4));
        buffer.Unmap(0);
        buffer.Dispose();
        _captureBuffer = null;
        return (pixels, t.Width, t.Height);
    }
}
