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

    [ObservableProperty] private double _value;

    partial void OnValueChanged(double value) => changed();
}

public sealed partial class PedsViewModel
{
    private Task<FaceNetworkStore?>? _faceNetworks;
    private object? _faceNetworksFrom;
    private ExpressionRig? _expressionRig;
    private List<ExpressionControl> _allExpressions = [];
    private bool _resettingExpressions;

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

    private async Task BuildExpressionsAsync(AssembledPed assembled, IReadOnlyList<Skeleton> rigs)
    {
        _expressionRig = null;
        _allExpressions = [];
        ExpressionControls = [];
        HasExpressions = false;
        ExpressionInfo = string.Empty;
        if (await FaceNetworks() is not { } store) return;
        var rig = await Task.Run(() =>
        {
            try
            {
                var withJaw = rigs.Where(r => r.Bones.Any(b => b.Name.Equals(ExpressionRig.JawBone, StringComparison.OrdinalIgnoreCase))).ToList();
                var head = assembled.Character.Head is { } h ? assembled.Pieces[assembled.Character.Pieces.ToList().IndexOf(h)].MaxBy(m => m.Positions.Count) : null;
                var skeleton = withJaw.FirstOrDefault(r => head is not null && Poser.Skin(head, r) is not null) ?? withJaw.FirstOrDefault();
                return ExpressionRig.Build(assembled, store, skeleton);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
                return null;
            }
        });
        if (!ReferenceEquals(Meshes, assembled.Meshes) || rig is null) return;
        _expressionRig = rig;
        var jaw = rig.Jaw.ToDictionary(k => k.Name, k => k);
        _allExpressions = [.. rig.Controls.Concat(rig.PoseControls).Select(n => new ExpressionControl(n,
            jaw.TryGetValue(n, out var k) ? (k.Motion.Turn ? $"{n}  (jaw {k.Motion.Value.Length() * 180 / MathF.PI:F1}°)" : $"{n}  (jaw shift)") : n, ApplyExpressions))];
        FilterExpressions();
        HasExpressions = _allExpressions.Count > 0;
        ExpressionInfo = $"{rig.Controls.Count} face controls, {rig.PoseControls.Count} pose correctives, {rig.Jaw.Count} jaw keys, {rig.BoundHairMeshes} facial hair meshes bound";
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
        if (_resettingExpressions || _expressionRig is not { } rig) return;
        var weights = _allExpressions.Where(c => c.Value != 0).ToDictionary(c => c.Name, c => (float)c.Value);
        foreach (var (mesh, positions) in rig.Evaluate(weights))
        {
            if (_poser?.Rebase(mesh, positions) == true) continue;
            for (int v = 0; v < positions.Length && v < mesh.Positions.Count; v++) mesh.Positions[v] = positions[v];
        }
        if (_timer is null) _poser?.Apply(-1);
        PoseChanged?.Invoke();
    }
}
