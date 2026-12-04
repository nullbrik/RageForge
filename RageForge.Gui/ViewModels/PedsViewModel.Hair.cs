/* RAGEFORGE - Peds View Model Hair */

using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;
using RageForge.Gta6.Physics;

namespace RageForge.Gui.ViewModels;

public sealed partial class PedsViewModel
{
    private sealed record LiveHair(DecodedMesh Mesh, HairRig Rig, HairSimulation Simulation, StrandContext Context);

    private Task<HairBodies?>? _hairBodies;
    private object? _hairBodiesFrom;
    private List<LiveHair> _liveHair = [];
    private List<BodyPiece> _hairBody = [];
    private readonly Stopwatch _hairClock = new();
    private readonly HairSimSettings _hairSettings = new();

    public IReadOnlyList<HairContextKind> HairContexts { get; } = Enum.GetValues<HairContextKind>();

    [ObservableProperty] private bool _simulateHair = true;
    [ObservableProperty] private HairContextKind _hairContext = HairContextKind.Dry;
    [ObservableProperty] private double _hairWind;
    [ObservableProperty] private string _hairInfo = string.Empty;

    partial void OnHairContextChanged(HairContextKind value)
    {
        if (_assembled?.Character is { } ped) _ = ShowAsync(ped);
    }

    partial void OnHairWindChanged(double value) => _hairSettings.WindSpeed = (float)value;

    private Task<HairBodies?> HairBodiesAsync()
    {
        var index = _index();
        var root = _gameRoot();
        if (_hairBodies is null || !ReferenceEquals(_hairBodiesFrom, index))
        {
            _hairBodiesFrom = index;
            _hairBodies = Task.Run(() =>
            {
                try { return (HairBodies?)HairBodies.Load(root, index); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return null; }
            });
        }
        return _hairBodies;
    }

    private async Task PrepareHairAsync(AssembledPed assembled, Poser? poser)
    {
        _liveHair = [];
        _hairBody = [];
        HairInfo = string.Empty;
        if (poser is null) return;
        var bodies = await HairBodiesAsync();
        var tables = await StrandTablesAsync();
        var context = HairContext;
        var (live, body) = await Task.Run(() =>
        {
            var list = new List<LiveHair>();
            var pieces = bodies?.For(assembled.Character).Pieces ?? [];
            var bind = HairBodies.BindWorld([poser.Rig]);
            var colliders = pieces.Count > 0 ? HairBodies.Evaluate(pieces, bind) : null;
            foreach (var mesh in assembled.Meshes)
                if (mesh.Strands && HairRig.Of(mesh) is { } rig && HairSimulation.Create(rig.Groom, rig.Guides, poser.Rig, colliders) is { } sim)
                    list.Add(new LiveHair(mesh, rig, sim, StrandContext.Resolve(tables, rig.Groom.ContextPreset, context, assembled.Character.Kind == PedKind.Animal)));
            return (list, pieces);
        });
        if (!ReferenceEquals(_assembled, assembled)) return;
        _liveHair = live;
        _hairBody = body;
        _hairSettings.Context = context;
        _hairClock.Restart();
        HairInfo = live.Count == 0 ? "No simulated hair piece." : $"{live.Count} simulated pieces, {live.Sum(h => h.Simulation.Strands)} guides, {body.Count} body colliders";
    }

    private void StepHair(Poser poser)
    {
        if (!SimulateHair || _liveHair.Count == 0) return;
        float dt = (float)_hairClock.Elapsed.TotalSeconds;
        _hairClock.Restart();
        var skin = poser.Skinning;
        HairColliders? colliders = null;
        if (_hairBody.Count > 0)
        {
            var world = new Dictionary<uint, Matrix4x4>();
            var rig = poser.Rig;
            for (int i = 0; i < rig.Bones.Count && i < poser.Worlds.Count; i++) world.TryAdd(rig.Bones[i].NameHash, poser.Worlds[i]);
            colliders = HairBodies.Evaluate(_hairBody, world);
        }
        foreach (var hair in _liveHair)
        {
            _hairSettings.Setup = hair.Context;
            hair.Simulation.Step(dt, skin, colliders, _hairSettings);
            hair.Rig.Write(hair.Mesh, hair.Rig.Evaluate(hair.Simulation.X, hair.Simulation.GuideRotation, hair.Simulation.RestTangent, hair.Context));
        }
    }
}
