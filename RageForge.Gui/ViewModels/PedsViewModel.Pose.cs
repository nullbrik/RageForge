/* RAGEFORGE - Peds View Model Pose */

using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

namespace RageForge.Gui.ViewModels;

public sealed partial class PedsViewModel
{
    public IReadOnlyList<string> PosePresets => PedPose.Presets;

    [ObservableProperty] private string _selectedPose = "Rest";
    [ObservableProperty] private string _poseInfo = string.Empty;

    partial void OnSelectedPoseChanged(string value) => ApplyPose();

    private void ApplyPose()
    {
        if (_poser is not { } poser || PedPose.Preset(SelectedPose ?? "Rest") is not { } pose) return;
        poser.Turn(pose.Turns(poser.Rig));
        if (_timer is null) poser.Apply(-1);
        PoseChanged?.Invoke();
    }

    private async Task FitHeelsAsync(AssembledPed assembled)
    {
        PoseInfo = string.Empty;
        var character = assembled.Character;
        var shoeIndex = character.Pieces.Select((p, i) => (p, i)).Where(x => x.p.Slot == PedSlot.Clothing && Heels.IsHeeled(x.p.Name)).Select(x => x.i).ToList();
        if (shoeIndex.Count == 0 || _poser is not { } poser) { ApplyPose(); return; }
        var shoes = shoeIndex.SelectMany(i => assembled.Pieces[i]).ToList();
        var skin = character.Pieces.Select((p, i) => (p, i)).Where(x => x.p.Slot == PedSlot.Skin && x.p.Name.StartsWith("feet_", StringComparison.OrdinalIgnoreCase))
            .SelectMany(x => assembled.Pieces[x.i]).ToList();
        var others = assembled.Meshes.Where(m => !m.Strands && !shoes.Contains(m) && !skin.Contains(m)).ToList();
        var rig = poser.Rig;
        var fit = await Task.Run(() =>
        {
            try { return Heels.Fit(skin, shoes, others, rig); }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IndexOutOfRangeException) { return null; }
        });
        if (!ReferenceEquals(Meshes, assembled.Meshes) || !ReferenceEquals(_poser, poser)) return;
        if (fit is null)
        {
            PoseInfo = "Heeled shoes: no foot turn fits";
            ApplyPose();
            return;
        }
        foreach (var (mesh, positions) in fit.Positions)
        {
            if (poser.Rebase(mesh, positions)) continue;
            for (int v = 0; v < positions.Length && v < mesh.Positions.Count; v++) mesh.Positions[v] = positions[v];
        }
        PoseInfo = $"Feet posed into heels: {fit.Foot:0}° at the ankle, toes {fit.Toes:0}° back";
        ApplyPose();
    }
}
