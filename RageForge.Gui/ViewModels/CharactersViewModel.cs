/* RAGEFORGE - Characters Full Set View Model */

using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RageForge.Gta6.Index;
using RageForge.Gta6.Peds;
using RageForge.Gui.Sources;

namespace RageForge.Gui.ViewModels;

public sealed record OutfitChip(int Index, string Label, bool IsCurrent);

public sealed record PartVariant(string Label, string Tip, IReadOnlyList<OutfitChip> Outfits);

public sealed record SetPart(string Kind, string Drawable, IReadOnlyList<PartVariant> Variants)
{
    public string VariantsText => Variants.Count > 1 ? $"{Variants.Count} variants" : string.Empty;
}

public sealed record SetGroup(string Kind, IReadOnlyList<SetPart> Parts)
{
    public string Header => $"{Kind} ({Parts.Count})";
}

public sealed partial class CharactersViewModel : ViewModelBase
{
    private static readonly string[] Kinds = ["body", "hair", "clothing", "accessory"];
    private static readonly string[] HairWords = ["hair", "brow", "lash", "beard", "stubble", "moustache", "mustache", "sideburn"];
    private static readonly string[] AccessoryWords = ["watch", "ring", "necklace", "earring", "glasses", "sunglass", "hat_", "_hat", "cap_", "_cap", "helmet", "bracelet", "nail", "jewel", "bag_", "_bag", "chain", "piercing", "badge", "holster", "belt"];

    private readonly MainViewModel _main;
    private Task<ModelWardrobes?>? _wardrobes;
    private IReadOnlyList<IndexEntry>? _wardrobesFrom;
    private CancellationTokenSource? _cts;
    private List<SetPart> _parts = [];

    public CharactersViewModel(MainViewModel main)
    {
        _main = main;
        main.Peds.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PedsViewModel.SelectedPed) or nameof(PedsViewModel.SelectedOutfit) && IsExpanded) _ = RefreshAsync();
        };
    }

    public ObservableCollection<SetGroup> Groups { get; } = [];

    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private string _summary = "Full set";
    [ObservableProperty] private string _info = "Pick a character.";
    [ObservableProperty] private string _missing = string.Empty;

    partial void OnIsExpandedChanged(bool value)
    {
        if (value) _ = RefreshAsync();
    }

    public static string KindOf(string name)
    {
        if (ModelWardrobes.IsHead(name) || ModelWardrobes.IsEyes(name) || ModelWardrobes.IsSkin(name) || ModelWardrobes.IsHeadTemplate(name)
            || name.Contains("teeth", StringComparison.OrdinalIgnoreCase) || name.Contains("eyecaps", StringComparison.OrdinalIgnoreCase)
            || name.Contains("bodyhair", StringComparison.OrdinalIgnoreCase) || name.Contains("genitals", StringComparison.OrdinalIgnoreCase)
            || name.Contains("nipples", StringComparison.OrdinalIgnoreCase))
            return "body";
        if (HairWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))) return "hair";
        if (AccessoryWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))) return "accessory";
        return ModelWardrobes.IsGarment(name) ? "clothing" : "body";
    }

    private Task<ModelWardrobes?> Wardrobes()
    {
        var index = _main.Source is Gta6Source g ? g.All : [];
        string root = _main.FolderPath;
        if (_wardrobes is null || !ReferenceEquals(index, _wardrobesFrom))
        {
            _wardrobesFrom = index;
            _wardrobes = Task.Run(() =>
            {
                try { return (ModelWardrobes?)ModelWardrobes.Load(root, index, GameIndexer.DefaultIndexDir); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { return null; }
            });
        }
        return _wardrobes;
    }

    public async Task RefreshAsync()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var ped = _main.Peds.SelectedPed?.Character;
        int current = _main.Peds.SelectedOutfit;
        Groups.Clear();
        Missing = string.Empty;
        if (ped is null)
        {
            Summary = "Full set";
            Info = "Pick a character.";
            return;
        }
        Info = ped.WardrobeId != 0 ? "Reading the wardrobe..." : string.Empty;
        var wardrobes = ped.WardrobeId != 0 ? Wardrobes() : null;
        try
        {
            var (parts, outfits, unresolved) = ped.WardrobeId == 0
                ? FromPieces(ped)
                : await Task.Run(async () => FromWardrobe(await wardrobes!, ped, Math.Max(0, current), cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            _parts = parts;
            foreach (var kind in Kinds)
            {
                var list = parts.Where(p => p.Kind == kind).ToList();
                if (list.Count > 0) Groups.Add(new SetGroup(kind, list));
            }
            int variants = parts.Sum(p => p.Variants.Count);
            Summary = $"Full set: {parts.Count} parts, {variants} variants";
            Info = ped.WardrobeId == 0
                ? "The parts this character is put together from."
                : $"Every drawable of the {outfits} outfit{(outfits == 1 ? "" : "s")}, with each texture and colour variant. The numbers are the outfits that wear it; click one to show that outfit.";
            Missing = unresolved == 0 ? (ped.WardrobeId == 0 ? string.Empty : "Complete: every outfit resolved to models.") : $"{unresolved} outfit{(unresolved == 1 ? "" : "s")} resolved to no model.";
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static (List<SetPart>, int, int) FromPieces(PedCharacter ped)
    {
        var parts = ped.Pieces.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SetPart(KindOf(g.Key), g.Key, [.. g.Select((p, i) => new PartVariant($"v{i + 1}", Tip(p.Preset, p.Tone, p.Albedo), []))]))
            .ToList();
        return (parts, 0, 0);
    }

    private static (List<SetPart>, int, int) FromWardrobe(ModelWardrobes? wardrobes, PedCharacter ped, int current, CancellationToken ct)
    {
        if (wardrobes is null) return ([], 0, 0);
        var outfits = wardrobes.Outfits(ped.WardrobeId);
        var lists = new List<List<WardrobePart>?>();
        if (outfits.Count == 0)
            lists.Add(wardrobes.Dressed(ped.WardrobeId));
        else
            foreach (uint v in outfits)
            {
                ct.ThrowIfCancellationRequested();
                lists.Add(wardrobes.Dressed(ped.WardrobeId, v));
            }
        var byName = new Dictionary<string, List<(ulong Albedo, uint Preset, uint Tone, ulong Material, List<int> Outfits)>>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        for (int o = 0; o < lists.Count; o++)
        {
            if (lists[o] is not { } parts) continue;
            foreach (var p in parts)
            {
                string name = p.Entry.Name;
                if (!byName.TryGetValue(name, out var variants))
                {
                    byName[name] = variants = [];
                    order.Add(name);
                }
                int at = variants.FindIndex(x => x.Albedo == p.Albedo && x.Preset == p.Preset && x.Tone == p.Tone && x.Material == p.Material);
                if (at < 0) variants.Add((p.Albedo, p.Preset, p.Tone, p.Material, [o]));
                else if (!variants[at].Outfits.Contains(o)) variants[at].Outfits.Add(o);
            }
        }
        bool listed = outfits.Count > 0;
        var result = order.Select(name => new SetPart(KindOf(name), name, [.. byName[name].Select((v, i) => new PartVariant(
            $"v{i + 1}", Tip(v.Preset, v.Tone, v.Albedo),
            listed ? [.. v.Outfits.Select(o => new OutfitChip(o, (o + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), o == current))] : []))]))
            .OrderBy(p => Array.IndexOf(Kinds, p.Kind)).ThenBy(p => p.Drawable, StringComparer.OrdinalIgnoreCase).ToList();
        return (result, Math.Max(1, lists.Count), lists.Count(l => l is null or { Count: 0 }));
    }

    private static string Tip(uint preset, uint tone, ulong albedo)
    {
        var bits = new List<string>();
        if (albedo != 0) bits.Add($"albedo {albedo:x16}");
        if (preset != 0) bits.Add($"preset {preset:x8}");
        if (tone != 0) bits.Add($"tone {tone}");
        return bits.Count == 0 ? "default textures" : string.Join(", ", bits);
    }

    [RelayCommand]
    private void ShowOutfit(OutfitChip? chip)
    {
        if (chip is null) return;
        if (_main.Peds.SelectedOutfit == chip.Index) _ = RefreshAsync();
        _main.Peds.SelectedOutfit = chip.Index;
    }

    public string NamesText => string.Join(Environment.NewLine, _parts.Select(p => p.Drawable));

    public string JsonText => JsonSerializer.Serialize(new
    {
        character = _main.Peds.SelectedPed?.Name,
        parts = _parts.Select(p => new
        {
            kind = p.Kind,
            drawable = p.Drawable,
            variants = p.Variants.Select(v => new { label = v.Label, about = v.Tip, outfits = v.Outfits.Select(o => o.Index + 1) }),
        }),
    }, new JsonSerializerOptions { WriteIndented = true });
}
