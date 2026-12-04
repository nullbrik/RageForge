/* RAGEFORGE - Ped Poses */

using System.Numerics;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Peds;

public sealed record PedPose(
    (float Raise, float Swing) LeftArm = default, (float Raise, float Swing) RightArm = default,
    float LeftElbow = 0, float RightElbow = 0,
    (float Lift, float Spread) LeftLeg = default, (float Lift, float Spread) RightLeg = default,
    float LeftKnee = 0, float RightKnee = 0,
    Vector3 Spine = default, Vector3 Head = default)
{
    public static IReadOnlyList<string> Presets { get; } = ["Rest", "Arms down", "Walk", "Sit", "Wave"];

    public static PedPose? Preset(string name)
    {
        var down = (-52f, -12f);
        return name.Trim().ToLowerInvariant() switch
        {
            "rest" => new PedPose(),
            "arms down" => new PedPose(down, down, 8, 8),
            "walk" => new PedPose((-52, 16), (-52, -36), 22, 12, (-18, 0), (26, 0), 28, 8, new Vector3(3, 0, 0)),
            "sit" => new PedPose((-48, 6), (-48, 6), 48, 48, (86, 6), (86, 6), 88, 88),
            "wave" => new PedPose(down, (38, 10), 8, 96, Head: new Vector3(0, -8, 0)),
            _ => null,
        };
    }

    public List<(string Bone, Vector3 Degrees)> Bones()
    {
        var v = new List<(string, Vector3)>();
        for (int i = 0; i < 2; i++)
        {
            string s = i == 0 ? "L" : "R";
            float sg = i == 0 ? 1 : -1;
            var arm = i == 0 ? LeftArm : RightArm;
            var leg = i == 0 ? LeftLeg : RightLeg;
            v.Add(($"SKEL_{s}_UpperArm", new Vector3(0, -sg * arm.Swing, sg * arm.Raise)));
            v.Add(($"SKEL_{s}_Forearm", new Vector3(0, -sg * (i == 0 ? LeftElbow : RightElbow), 0)));
            v.Add(($"SKEL_{s}_Thigh", new Vector3(-leg.Lift, 0, sg * leg.Spread)));
            v.Add(($"SKEL_{s}_Calf", new Vector3(i == 0 ? LeftKnee : RightKnee, 0, 0)));
        }
        foreach (var b in new[] { "SKEL_Spine1", "SKEL_Spine2", "SKEL_Spine3", "SKEL_Spine4" })
            v.Add((b, new Vector3(Spine.X / 4, Spine.Y / 4, -Spine.Z / 4)));
        foreach (var b in new[] { "SKEL_Neck1", "SKEL_Head" })
            v.Add((b, new Vector3(Head.X / 2, Head.Y / 2, -Head.Z / 2)));
        v.RemoveAll(x => x.Item2 == Vector3.Zero);
        return v;
    }

    public static Quaternion ModelTurn(Vector3 degrees)
    {
        const float k = MathF.PI / 180;
        var x = Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees.X * k);
        var up = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees.Y * k);
        var forward = Quaternion.CreateFromAxisAngle(-Vector3.UnitY, degrees.Z * k);
        return RigProgram.Mul(RigProgram.Mul(up, forward), x);
    }

    public static Quaternion LocalTurn(Bone bone, Quaternion model)
    {
        Matrix4x4.Decompose(bone.Bind, out _, out var world, out _);
        world = Quaternion.Normalize(new Quaternion(world.X, world.Y, world.Z, world.W));
        return Quaternion.Normalize(RigProgram.Mul(RigProgram.Mul(Quaternion.Conjugate(world), model), world));
    }

    public Dictionary<int, Quaternion> Turns(Skeleton rig)
    {
        var turns = new Dictionary<int, Quaternion>();
        foreach (var (name, deg) in Bones())
        {
            int index = -1;
            for (int i = 0; i < rig.Bones.Count; i++)
                if (rig.Bones[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { index = i; break; }
            if (index < 0) continue;
            var q = LocalTurn(rig.Bones[index], ModelTurn(deg));
            turns[index] = turns.TryGetValue(index, out var prev) ? Quaternion.Normalize(RigProgram.Mul(prev, q)) : q;
        }
        return turns;
    }
}
