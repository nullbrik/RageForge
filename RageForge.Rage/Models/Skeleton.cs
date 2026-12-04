/* RAGEFORGE - Skeleton */

using System.Numerics;

namespace RageForge.Rage.Models;

public sealed record Bone(int Index, string? Name, uint Tag, int Parent, Vector3 Translation, Quaternion Rotation, Vector3 Scale)
{
    public Matrix4x4 Local =>
        Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Translation);
}

public sealed class Skeleton
{
    private readonly Dictionary<uint, int> _byTag = [];

    public Skeleton(IReadOnlyList<Bone> bones)
    {
        for (int i = 0; i < bones.Count; i++)
        {
            var b = bones[i];
            if (b.Index != i)
                throw new InvalidDataException($"bone {i} carries index {b.Index}.");
            if (b.Parent < -1 || b.Parent >= bones.Count || b.Parent == i)
                throw new InvalidDataException($"bone {i} has parent {b.Parent} out of {bones.Count} bones.");
            _byTag.TryAdd(b.Tag, i);
        }
        Bones = bones;
    }

    public IReadOnlyList<Bone> Bones { get; }

    public int? IndexOf(uint tag) => _byTag.TryGetValue(tag, out int i) ? i : null;

    public Matrix4x4[] WorldTransforms()
    {
        var world = new Matrix4x4[Bones.Count];
        var state = new byte[Bones.Count];
        var chain = new Stack<int>();
        for (int i = 0; i < Bones.Count; i++)
        {
            int at = i;
            while (at >= 0 && state[at] != 2)
            {
                if (state[at] == 1)
                    throw new InvalidDataException($"bone {at} is its own ancestor.");
                state[at] = 1;
                chain.Push(at);
                at = Bones[at].Parent;
            }
            while (chain.TryPop(out int b))
            {
                int parent = Bones[b].Parent;
                world[b] = parent >= 0 ? Bones[b].Local * world[parent] : Bones[b].Local;
                state[b] = 2;
            }
        }
        return world;
    }
}
