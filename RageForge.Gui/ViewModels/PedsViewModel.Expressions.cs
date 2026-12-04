/* RAGEFORGE - Peds View Model Expressions */

using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

namespace RageForge.Gui.ViewModels;

public sealed partial class ExpressionControl(string name, string label, Action changed) : ObservableObject
{
    public string Name { get; } = name;
    public string Label { get; } = label;
    public uint Control { get; init; }
    public int Axis { get; init; } = -1;

    [ObservableProperty] private double _value;

    partial void OnValueChanged(double value) => changed();
}

public sealed record FaceRigs(RigProgram? Mouth, RigProgram? Teeth, RigProgram? FemaleFace, RigProgram? MaleFace);

public sealed partial class PedsViewModel
{
    private Task<FaceNetworkStore?>? _faceNetworks;
    private object? _faceNetworksFrom;
    private ExpressionRig? _expressionRig;
    private List<ExpressionControl> _allExpressions = [];
    private bool _resettingExpressions;
    private Task<FaceRigs?>? _faceRigs;
    private object? _faceRigsFrom;
    private bool _faceRigsApplied;
    private Dictionary<uint, float> _faceRigFloats = [];
    private List<FacialTrack> _clipFace = [];
    private Dictionary<uint, System.Numerics.Vector2> _clipControls = [];

    [ObservableProperty] private ObservableCollection<ExpressionControl> _expressionControls = [];
    [ObservableProperty] private bool _hasExpressions;
    [ObservableProperty] private string _expressionSearch = string.Empty;
    [ObservableProperty] private string _expressionInfo = string.Empty;

    public ExpressionRig? Expressions => _expressionRig;

    partial void OnExpressionSearchChanged(string value) => FilterExpressions();

    private Task<FaceNetworkStore?> FaceNetworks()
    {
        var index = _index();
        var root = _gameRoot();
        if (_faceNetworks is null || !ReferenceEquals(_faceNetworksFrom, index))
        {
            _faceNetworksFrom = index;
            _faceNetworks = Task.Run(() =>
            {
                try
                {
                    var archives = index.Select(e => e.Archive).Distinct().ToList();
                    return (FaceNetworkStore?)FaceNetworkStore.Load(root, archives, RageForge.Gta6.Index.GameIndexer.DefaultIndexDir);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    return null;
                }
            });
        }
        return _faceNetworks;
    }

    private Task<FaceRigs?> FaceRigsAsync()
    {
        var index = _index();
        var root = _gameRoot();
        if (_faceRigs is null || !ReferenceEquals(_faceRigsFrom, index))
        {
            _faceRigsFrom = index;
            _faceRigs = Task.Run(() =>
            {
                try
                {
                    var dict = BodyShapes.FaceRigDictionary(root, index, RageForge.Gta6.Index.GameIndexer.DefaultIndexDir);
                    RigProgram? Rig(string path) => dict is not null && BodyShapes.DictionaryRig(dict, path) is { } b ? RigProgram.Parse(b) : null;
                    return dict is null ? null : (FaceRigs?)new FaceRigs(Rig(BodyShapes.MouthRig), Rig(BodyShapes.TeethRig), Rig(BodyShapes.FemaleFaceRig), Rig(BodyShapes.MaleFaceRig));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
                {
                    return null;
                }
            });
        }
        return _faceRigs;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(object, bool), BaseHeadTemplate?> _baseHeads = new();

    private BaseHeadTemplate? BaseHead(FaceNetworkStore store, bool female) => _baseHeads.GetOrAdd((store, female), _ =>
    {
        string name = BaseHeadTemplate.HeadOf(female);
        var root = _gameRoot();
        var meshes = new List<DecodedMesh>();
        foreach (var e in _index().Where(e => e.Tag == "dr" && e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                meshes.AddRange(Drawable.ExtractMeshes(e.Load(Path.Combine(root, e.Archive))));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        }
        return BaseHeadTemplate.Build(meshes, store.ForHead(name));
    });

    private void SetFaceRigFloats(Dictionary<uint, float> floats)
    {
        _faceRigFloats = floats;
        if (_expressionRig is not null) ApplyExpressions();
    }

    private void DriveFaceRigs(IReadOnlyDictionary<uint, System.Numerics.Vector2> controls)
    {
        if (_poser is not { } poser || _faceRigs is not { IsCompleted: true } task || task.Result is not { } rigs) return;
        if (controls.Count == 0 && _faceRigFloats.Count == 0)
        {
            if (_faceRigsApplied) poser.Face(new Dictionary<int, BoneLocal>());
            _faceRigsApplied = false;
            return;
        }
        var programs = new[] { rigs.Mouth, rigs.Teeth, _female ? rigs.FemaleFace : rigs.MaleFace }.OfType<RigProgram>().ToList();
        poser.Face(BodyShapes.Shape(poser.Rig, programs, _faceRigFloats, controls, poser.Locals()));
        _faceRigsApplied = true;
    }

    private async Task BuildExpressionsAsync(AssembledPed assembled, IReadOnlyList<Skeleton> rigs)
    {
        _expressionRig = null;
        _allExpressions = [];
        ExpressionControls = [];
        HasExpressions = false;
        ExpressionInfo = string.Empty;
        _ = FaceRigsAsync();
        if (await FaceNetworks() is not { } store) return;
        var rig = await Task.Run(() =>
        {
            try
            {
                var withJaw = rigs.Where(r => r.Bones.Any(b => b.Name.Equals(ExpressionRig.JawBone, StringComparison.OrdinalIgnoreCase))).ToList();
                var head = assembled.Character.Head is { } h ? assembled.Pieces[assembled.Character.Pieces.ToList().IndexOf(h)].MaxBy(m => m.Positions.Count) : null;
                var skeleton = withJaw.FirstOrDefault(r => head is not null && Poser.Skin(head, r) is not null) ?? withJaw.FirstOrDefault();
                return ExpressionRig.Build(assembled, store, skeleton, female => BaseHead(store, female));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
                return null;
            }
        });
        if (!ReferenceEquals(Meshes, assembled.Meshes) || rig is null) return;
        _expressionRig = rig;
        var jaw = rig.Jaw.ToDictionary(k => k.Name, k => k);
        var labels = rig.Solver?.OutputLabels() ?? [];
        string KeyLabel(string n)
        {
            string label = jaw.TryGetValue(n, out var k) ? (k.Motion.Turn ? $"{n}  (jaw {k.Motion.Value.Length() * 180 / MathF.PI:F1}°)" : $"{n}  (jaw shift)") : n;
            return n.StartsWith("face_", StringComparison.Ordinal) && int.TryParse(n.AsSpan(5), out int i) && i < labels.Length && labels[i] is { } l ? $"{label}  [{l}]" : label;
        }
        var controls = rig.FacialControlAxes.OrderBy(c => FacialControls.Label(c.Control), StringComparer.Ordinal)
            .SelectMany(c => Enumerable.Range(0, Math.Min(c.Axes, 2)).Select(axis =>
            {
                string label = FacialControls.Label(c.Control) + (c.Axes > 1 ? axis == 0 ? ".x" : ".y" : string.Empty);
                return new ExpressionControl("control:" + label, "control " + label, ApplyExpressions) { Control = c.Control, Axis = axis };
            }));
        _allExpressions = [.. controls, .. rig.Controls.Concat(rig.PoseControls).Select(n => new ExpressionControl(n, KeyLabel(n), ApplyExpressions))];
        FilterExpressions();
        HasExpressions = _allExpressions.Count > 0;
        string solver = rig.Solver is { } s ? $", solver {s.Scheme.Id:x8} ({s.Formula.Inputs} in, {s.Formula.Outputs} out)" : string.Empty;
        string neural = rig.Neural is { } m ? $", neural deformer {m.Scheme.Id:x8} ({m.Mlp.Inputs} controls, {m.Mlp.Vertices} vertices)" : string.Empty;
        ExpressionInfo = $"{rig.FacialControlAxes.Count} facial controls, {rig.Controls.Count} face shape keys, {rig.PoseControls.Count} pose correctives, {rig.Jaw.Count} jaw keys, {rig.BoundHairMeshes} facial hair meshes bound{solver}{neural}";
    }

    private void FilterExpressions()
    {
        var search = ExpressionSearch.Trim();
        ExpressionControls = new ObservableCollection<ExpressionControl>(search.Length == 0 ? _allExpressions
            : _allExpressions.Where(c => c.Label.Contains(search, StringComparison.OrdinalIgnoreCase)));
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ResetExpressions()
    {
        _resettingExpressions = true;
        foreach (var c in _allExpressions) c.Value = 0;
        _resettingExpressions = false;
        ApplyExpressions();
    }

    private void ApplyExpressions()
    {
        if (_resettingExpressions) return;
        RebaseFace();
        if (_timer is null) _poser?.Apply(-1);
        PoseChanged?.Invoke();
    }

    private void RebaseFace()
    {
        if (_expressionRig is not { } rig) return;
        var weights = _allExpressions.Where(c => c.Value != 0 && c.Axis < 0).ToDictionary(c => c.Name, c => (float)c.Value);
        var controls = new Dictionary<uint, System.Numerics.Vector2>(_clipControls);
        foreach (var c in _allExpressions.Where(c => c.Value != 0 && c.Axis >= 0))
        {
            var v = controls.GetValueOrDefault(c.Control);
            controls[c.Control] = c.Axis == 0 ? v with { X = v.X + (float)c.Value } : v with { Y = v.Y + (float)c.Value };
        }
        DriveFaceRigs(controls);
        foreach (var (mesh, positions) in rig.Evaluate(weights, controls))
        {
            if (_poser?.Rebase(mesh, positions) == true) continue;
            for (int v = 0; v < positions.Length && v < mesh.Positions.Count; v++) mesh.Positions[v] = positions[v];
        }
    }

    private string ClipFaceInfo => _clipFace.Count > 0 ? $", {_clipFace.Count} facial control tracks" : string.Empty;

    private float SetClipFace(Clip? clip)
    {
        _clipFace = clip is null ? [] : FacialControls.Sample(clip);
        _clipControls = [];
        if (_expressionRig is { } rig)
        {
            var read = rig.ControlHashes.ToHashSet();
            if (_faceRigs is { IsCompleted: true } task && task.Result is { } rigs)
                read.UnionWith(new[] { rigs.Mouth, rigs.FemaleFace, rigs.MaleFace }.OfType<RigProgram>().SelectMany(r => r.FacialControls));
            _clipFace = [.. _clipFace.Where(t => read.Contains(t.Control))];
            RebaseFace();
        }
        return _clipFace.Count == 0 ? 0 : _clipFace.Max(t => t.Times[^1]);
    }

    private void DriveFace(float time)
    {
        if (_clipFace.Count == 0) return;
        _clipControls = FacialControls.At(_clipFace, time);
        RebaseFace();
    }
}
