/* RAGEFORGE - Scene File */

using RageForge.Gta6.Carve;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Anim;

public enum SceneObjectKind
{
    Ped,
    Prop,
    Camera,
}

public sealed record SceneObject(uint Key, SceneObjectKind Kind, ulong Model);

public sealed record SceneFile(IReadOnlyList<uint> States, IReadOnlyList<SceneObject> Objects)
{
    public const uint State = 0xdd71c9b4;
    public const uint StateName = 0xe6e17f14;
    public const uint Ped = 0x64d97283;
    public const uint PedModel = 0x8a944233;
    public const uint Prop = 0x1c0668f2;
    public const uint PropModel = 0xfbfa718f;
    public const uint ModelRecord = 0x8a392c8a;
    public const uint ModelName = 0x0b939623;
    public const uint Camera = 0x5287c842;
    public const uint EntryKey = 0x6098a50e;
    public const uint EntryItem = 0x063fa3f2;

    public static bool Probe(RageResource r) => r.Sys.Length > 0x50 && MapPlacement.Blocks(r).Exists(b => b.Hash == State);

    public static SceneFile? Parse(RageResource r)
    {
        if (!Probe(r)) return null;
        var meta = new MetaReader(r);
        var states = meta.Objects(State).Select(o => meta.U32(State, o, StateName) ?? 0).Where(h => h != 0).Distinct().Order().ToList();
        if (states.Count == 0) return null;
        var objects = new List<SceneObject>();
        foreach (var def in meta.Structs)
        {
            if (MetaReader.Member(def, EntryKey) is not { } key || (key.Type & 0xff) != 0x4a) continue;
            if (MetaReader.Member(def, EntryItem) is not { } item || (item.Type & 0xff) is not (0x05 or 0x07)) continue;
            foreach (int o in meta.Objects(def.Name).Concat(def.Name < 0x10000 ? meta.Objects(def.Name, def.Name + 1) : []))
            {
                uint k = r.U32(o + key.Offset);
                if (k == 0) continue;
                (uint Struct, int Offset)? target = (item.Type & 0xff) == 0x05 ? (item.Reference, o + item.Offset)
                    : meta.TypedTarget(r.U64(o + item.Offset)) is { } t ? (t.Struct != 0 ? t.Struct : item.Reference, t.Offset) : null;
                if (target is not var (structName, at)) continue;
                switch (structName)
                {
                    case Ped:
                        objects.Add(new SceneObject(k, SceneObjectKind.Ped, meta.U64(Ped, at, PedModel) ?? 0));
                        break;
                    case Prop:
                        objects.Add(new SceneObject(k, SceneObjectKind.Prop, PropModelOf(meta, at)));
                        break;
                    case Camera:
                        objects.Add(new SceneObject(k, SceneObjectKind.Camera, 0));
                        break;
                }
            }
        }
        return new SceneFile(states, [.. objects.Distinct().OrderBy(o => o.Key)]);
    }

    private static ulong PropModelOf(MetaReader meta, int at)
    {
        if (meta.Struct(Prop) is not { } def || MetaReader.Member(def, PropModel) is not { } m) return 0;
        int? record = (m.Type & 0xff) == 0x05 ? at + m.Offset : meta.TypedTarget(meta.Resource.U64(at + m.Offset))?.Offset;
        return record is { } rec ? meta.U64(ModelRecord, rec, ModelName) ?? 0 : 0;
    }
}
