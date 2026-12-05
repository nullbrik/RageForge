/* RAGEFORGE - World View */

using System;
using System.Collections.Generic;
using System.Numerics;
using RageForge.Gta5.Maps;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;

namespace RageForge.Gui.Controls;

public interface IWorldView
{
    event Action<Vector3, float>? CameraMoved;
    event Action? SceneLost;
    event Action<string>? StatsUpdated;
    event Action? UploadsDrained;
    event Action<object>? ChunkIncomplete;

    Func<double, Atmosphere>? AtmosphereSource { get; set; }
    Func<ulong, uint, MipChain?>? TextureSource { get; set; }
    Gta5LodTree? LodTree { get; set; }
    (Vector3 Target, float Yaw, float Pitch, float Distance)? StartView { get; set; }
    bool AutoExposure { get; set; }
    bool LinearAlbedo { get; set; }
    int UploadBacklog { get; }

    void AddChunk(object key, Scene scene, int level = 0);
    void RemoveChunk(object key);
    bool IsResident(uint archetype, int tint);
    bool IsNative(TtpfFormat format);
    void SetWater(float[]? zUpTriangles, IReadOnlyList<Vector4> holes);
    void SetLodLights(IReadOnlyList<Gta5LodLight>? lights);
    void SetLights(float[]? zUpLights);
    void BeginStreaming(Vector3 zUpTarget, float viewRadius, float cameraRadius = 0);
}

public sealed partial class ModelViewport : IWorldView;

public sealed partial class D3D12Viewport : IWorldView;
