/* RAGEFORGE - Streamed World */

using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using RageForge.Gta5.Maps;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;

namespace RageForge.Gui.Sources;

public sealed record ChunkBuild(Scene? Scene, bool Timed, List<Gta5LodNode> Nodes);

public interface IStreamedWorld
{
    string Title { get; }
    Vector3 DefaultCenter { get; }
    int EntityCount { get; }
    Func<TtpfFormat, bool> NativeFormats { set; }
    float[] WaterTriangles { get; }
    IReadOnlyList<Vector4> WaterHoles { get; }
    float[] Lights { get; }

    List<int> MapsAt(Vector2 p);
    List<int> MapsAt(Vector3 eye) => MapsAt(new Vector2(eye.X, eye.Y));
    int LevelOfMap(int map);
    int ParentMapOf(int map);
    Vector2 CenterOfMap(int map);
    bool HasLodLights(int map);
    IEnumerable<Gta5LodLight> LodLightsOf(int map);
    RageForge.Core.Lighting.Timecycle? Weather(string name);
    ChunkBuild Build(int map, int level, int hour, CancellationToken ct);
}
