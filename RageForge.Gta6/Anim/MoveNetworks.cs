/* RAGEFORGE - Move Networks */

using System.Buffers.Binary;

namespace RageForge.Gta6.Anim;

public sealed record MoveParameter(string Hash, byte Kind, string KindName);

public sealed record MoveOutput(ushort Count, string Node, string Target);

public sealed record MoveState(string Hash, int Target);

public sealed record MoveCondition(ushort Kind, string KindName, ushort Flags, string Hash);

public sealed record MoveEntryRule(int Target, string? TargetHash, ushort Conditions, MoveCondition? First);

public sealed record MoveTransition(string Id, uint Flags, float Duration, int Target, string? TargetHash, int Conditions, MoveCondition? First);

public sealed record MoveClip(string Source, uint? SourceType, string? Dictionary, string? DictionaryName, string? Clip, string? Parameter);

public sealed record MoveFilter(string Dictionary, string Filter);

public sealed record MoveNode(int Offset, ushort Type, string TypeName, ushort Index, string Hash)
{
    public List<int> Children { get; } = [];
    public List<int> Inputs { get; } = [];
    public List<MoveState> States { get; } = [];
    public List<MoveEntryRule> EntryRules { get; set; } = [];
    public List<MoveTransition> Transitions { get; set; } = [];
    public int? SignalBlocks { get; set; }
    public MoveClip? Clip { get; set; }
    public MoveFilter? Filter { get; set; }
    public string? Parameter { get; set; }
}

public sealed record MoveNetwork(int Index, string Crc, uint DefinitionSize, int NodeBytes, uint TailFlag, MoveOutput? Output,
    IReadOnlyList<string> Requests, IReadOnlyList<string> Flags, IReadOnlyList<MoveParameter> Parameters, ushort RootType, string RootTypeName, string RootHash,
    IReadOnlyList<MoveNode> Nodes, int EdgeErrors);

public sealed record MoveFile(int Bytes, IReadOnlyList<MoveNetwork> Networks);

public static class MoveNetworks
{
    public const uint Version = 19;
    public const string SubTag = "45566f4d";

    public static bool IsMove(ReadOnlySpan<byte> data) => data.Length >= 0x36 && data[..4].SequenceEqual("MoVE"u8) && BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) == Version;

    public static string ParameterKind(byte kind) => kind switch
    {
        0 => "real", 1 => "bool", 2 => "clip", 3 => "animation", 4 => "expressions", 5 => "parameterized_motion", 6 => "frame", 7 => "filter", 8 => "node_id",
        _ => "unknown",
    };

    public static string NodeType(ushort type) => type switch
    {
        1 => "StateMachine", 2 => "Input", 3 => "InlineStateMachine", 4 => "Blend2", 5 => "Add2", 6 => "Filter", 8 => "Frame", 9 => "IK", 10 => "BlendN",
        11 => "Clip", 12 => "ParameterizedMotion", 13 => "Expression", 15 => "Capture", 16 => "Proxy", 17 => "AddN", 18 => "Identity", 19 => "Merge2",
        20 => "Pose", 21 => "MergeN", 22 => "MotionTree", 23 => "Invalid", 25 => "SubNetwork", 27 => "SubNetworkInput", 28 => "Reference",
        31 => "SecondaryMotion", 32 => "PoseModifier", 34 => "FilterModifier", 39 => "ExternalSubNetwork", 40 => "Layers",
        _ => $"Node{type}",
    };

    public static string ConditionKind(ushort kind) => kind switch
    {
        0 => "InRange", 1 => "OutOfRange", 2 => "OnRequest", 3 => "OnFlag", 4 => "AtEvent", 5 => "GreaterThan", 6 => "GreaterThanEqual", 7 => "LessThan",
        8 => "LessThanEqual", 9 => "LifetimeGreaterThan", 10 => "LifetimeLessThan", 11 => "OnMoveEvent", 12 => "BoolEqual", 13 => "NotEqual", 14 => "TagEvent",
        _ => "Unknown",
    };

    private static ushort U16(ReadOnlySpan<byte> b, int o) => o >= 0 && o + 2 <= b.Length ? BinaryPrimitives.ReadUInt16LittleEndian(b[o..]) : (ushort)0;
    private static uint U32(ReadOnlySpan<byte> b, int o) => o >= 0 && o + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b[o..]) : 0;
    private static int I32(ReadOnlySpan<byte> b, int o) => (int)U32(b, o);
    private static float F32(ReadOnlySpan<byte> b, int o) => BitConverter.UInt32BitsToSingle(U32(b, o));

    private static int? Relative(ReadOnlySpan<byte> nd, int field)
    {
        int rel = I32(nd, field);
        if (rel == 0) return null;
        long target = (long)field + rel;
        return target >= 0 && target + 8 <= nd.Length ? (int)target : null;
    }

    private static (int Offset, string? Hash) Target(ReadOnlySpan<byte> nd, int field)
    {
        long target = (long)field + I32(nd, field);
        return target >= 0 && target + 8 <= nd.Length ? ((int)target, U32(nd, (int)target + 4).ToString("x8")) : (0, null);
    }

    private static List<MoveTransition> Transitions(ReadOnlySpan<byte> nd, int at, int end, int count)
    {
        var list = new List<MoveTransition>(count);
        for (int i = 0; i < count; i++)
        {
            if (at + 0x4c > end || at + 0x4c > nd.Length) break;
            uint flags = U32(nd, at);
            int size = (int)U32(nd, at + 0x10);
            if (size < 0x4c || at + size > end || at + size > nd.Length) break;
            var (target, hash) = Target(nd, at + 0x48);
            MoveCondition? first = size >= 0x54 ? new MoveCondition(U16(nd, at + 0x4c), ConditionKind(U16(nd, at + 0x4c)), U16(nd, at + 0x4e), U32(nd, at + 0x50).ToString("x8")) : null;
            list.Add(new MoveTransition(U32(nd, at + 0x0c).ToString("x8"), flags, F32(nd, at + 0x1c), target, hash, (int)((flags >> 6) & 0x3f), first));
            at += size;
        }
        return list;
    }

    private static List<MoveEntryRule> EntryRules(ReadOnlySpan<byte> nd, int at, int count)
    {
        var list = new List<MoveEntryRule>(Math.Clamp(count, 0, nd.Length / 8));
        for (int i = 0; i < count; i++)
        {
            if (at + 8 > nd.Length) break;
            int size = U16(nd, at);
            if (size < 8 || at + size > nd.Length) break;
            var (target, hash) = Target(nd, at + 4);
            MoveCondition? first = size >= 16 ? new MoveCondition(U16(nd, at + 8), ConditionKind(U16(nd, at + 8)), U16(nd, at + 10), U32(nd, at + 12).ToString("x8")) : null;
            list.Add(new MoveEntryRule(target, hash, U16(nd, at + 2), first));
            at += size;
        }
        return list;
    }

    private static void Child(ReadOnlySpan<byte> nd, MoveNode node, ref int errors, int field, bool input = false)
    {
        if (field + 4 > nd.Length) return;
        if (Relative(nd, field) is { } t)
        {
            node.Children.Add(t);
            if (input) node.Inputs.Add(t);
        }
        else if (I32(nd, field) != 0) errors++;
    }

    private static List<string> Hashes(ReadOnlySpan<byte> data, ref int p)
    {
        int n = (int)U32(data, p);
        p += 4;
        if (n < 0 || p + 4L * n > data.Length) throw new InvalidDataException($"truncated hash table at 0x{p:x}");
        var list = new List<string>(n);
        for (int i = 0; i < n; i++, p += 4) list.Add(U32(data, p).ToString("x8"));
        return list;
    }

    private static (List<MoveNode> Nodes, int Errors) Graph(ReadOnlySpan<byte> nd, IReadOnlyDictionary<uint, string>? dictionaries)
    {
        var visited = new HashSet<int>();
        var stack = new Stack<int>([0]);
        var nodes = new List<MoveNode>();
        int errors = 0;
        while (stack.TryPop(out int pos))
        {
            if (!visited.Add(pos)) continue;
            if (pos + 8 > nd.Length) { errors++; continue; }
            ushort type = U16(nd, pos);
            if (type is 0 or > 64) { errors++; continue; }
            var node = new MoveNode(pos, type, NodeType(type), U16(nd, pos + 2), U32(nd, pos + 4).ToString("x8"));
            switch (type)
            {
                case 1 or 3:
                    {
                        int header = type == 1 ? 0x58 : 0x5c;
                        if (pos + header > nd.Length) break;
                        int states = nd[pos + 0x12], transitions = nd[pos + 0x13];
                        int inputs = type == 3 ? (int)U32(nd, pos + 0x58) : 0;
                        int table = type == 1 ? 0x58 : 0x5c + 4 * inputs;
                        for (int i = 0; i < inputs && i < 64; i++) Child(nd, node, ref errors, pos + 0x5c + 4 * i, true);
                        for (int s = 0; s < states; s++)
                        {
                            int e = pos + table + 8 * s;
                            if (e + 8 > nd.Length) break;
                            if (Relative(nd, e + 4) is { } t)
                            {
                                node.States.Add(new MoveState(U32(nd, e).ToString("x8"), t));
                                node.Children.Add(t);
                            }
                            else errors++;
                        }
                        int entries = pos + 0x54 + (int)U32(nd, pos + 0x54);
                        if (transitions > 0) node.Transitions = Transitions(nd, pos + 0x24 + (int)U32(nd, pos + 0x24), Math.Min(entries, nd.Length), transitions);
                        int entryCount = (int)U32(nd, pos + 0x50);
                        if (entryCount > 0 && entries < nd.Length) node.EntryRules = EntryRules(nd, entries, entryCount);
                        break;
                    }
                case 22:
                    {
                        if (pos + 0x30 > nd.Length) break;
                        int transitions = nd[pos + 0x13];
                        int signals = pos + 0x28 + (int)U32(nd, pos + 0x28);
                        if (transitions > 0) node.Transitions = Transitions(nd, pos + 0x24 + (int)U32(nd, pos + 0x24), Math.Min(signals, nd.Length), transitions);
                        int valid = 0, sp = signals;
                        for (int i = 0; i < (int)U32(nd, pos + 0x2c); i++)
                        {
                            if (sp + 4 > nd.Length) break;
                            int size = (int)U32(nd, sp);
                            if (size < 4 || sp + size > nd.Length) break;
                            sp += size;
                            valid++;
                        }
                        node.SignalBlocks = valid;
                        int root = pos + 8 + (int)U32(nd, pos + 8);
                        if (root + 8 <= nd.Length) node.Children.Add(root);
                        else errors++;
                        break;
                    }
                case 4 or 5:
                    Child(nd, node, ref errors, pos + 0x10);
                    Child(nd, node, ref errors, pos + 0x14);
                    break;
                case 19:
                    Child(nd, node, ref errors, pos + 0x0c);
                    Child(nd, node, ref errors, pos + 0x10);
                    break;
                case 6 or 13 or 15 or 26 or 31 or 33 or 34 or 35 or 36 or 37 or 39 or 43:
                    if (pos + 0x10 <= nd.Length) Child(nd, node, ref errors, pos + 0x0c);
                    if (type == 6 && pos + 0x18 <= nd.Length)
                    {
                        uint mode = U32(nd, pos + 8);
                        if (mode == 1) node.Filter = new MoveFilter(U32(nd, pos + 0x10).ToString("x8"), U32(nd, pos + 0x14).ToString("x8"));
                        else if (mode == 2) node.Parameter = U32(nd, pos + 0x10).ToString("x8");
                    }
                    else if (type == 15 && pos + 0x14 <= nd.Length) node.Parameter = U32(nd, pos + 0x10).ToString("x8");
                    break;
                case 9:
                    if (pos + 0x20 <= nd.Length)
                        for (int i = 0; i < Math.Min((int)U32(nd, pos + 0x1c), 64); i++) Child(nd, node, ref errors, pos + 0x20 + 4 * i);
                    break;
                case 10 or 17 or 21:
                    if (pos + 0x18 <= nd.Length)
                    {
                        uint flags = U32(nd, pos + 8);
                        int extra = (flags & 0x0c) switch { 0x08 => 4, 0x04 => 8, _ => 0 };
                        for (int i = 0; i < (int)((flags >> 25) & 0x7f); i++) Child(nd, node, ref errors, pos + 0x18 + extra + 4 * i);
                    }
                    break;
                case 27:
                    if (pos + 0x18 <= nd.Length) Child(nd, node, ref errors, pos + 0x14);
                    break;
                case 28:
                    if (pos + 0x14 <= nd.Length && U32(nd, pos + 0x10) != 0) Child(nd, node, ref errors, pos + 0x0c);
                    break;
                case 30:
                    if (pos + 0x0c <= nd.Length) Child(nd, node, ref errors, pos + 0x08);
                    break;
                case 32:
                    if (pos + 0x14 <= nd.Length) Child(nd, node, ref errors, pos + 0x10);
                    break;
                case 40:
                    if (pos + 0x14 <= nd.Length)
                        for (int i = 0; i < Math.Min((int)U32(nd, pos + 0x10), 64); i++) Child(nd, node, ref errors, pos + 0x14 + 4 * i);
                    break;
                case 11:
                    if (pos + 0x10 > nd.Length) break;
                    switch (U32(nd, pos + 8) & 3)
                    {
                        case 1 when pos + 0x18 <= nd.Length:
                            {
                                uint source = U32(nd, pos + 0x0c), dict = U32(nd, pos + 0x10);
                                string kind = source switch { 0 => "clipset", 1 => "clipdict", 2 => "var_clipset", _ => "static_other" };
                                string? name = source == 1 && dictionaries is not null && dictionaries.TryGetValue(dict, out var n) ? n : null;
                                node.Clip = new MoveClip(kind, source, dict.ToString("x8"), name, U32(nd, pos + 0x14).ToString("x8"), null);
                                break;
                            }
                        case 2:
                            node.Clip = new MoveClip("param", null, null, null, null, U32(nd, pos + 0x0c).ToString("x8"));
                            break;
                    }
                    break;
                case 8 or 25:
                    if (pos + 0x10 <= nd.Length) node.Parameter = U32(nd, pos + 0x0c).ToString("x8");
                    break;
            }
            foreach (int c in node.Children)
                if (!visited.Contains(c)) stack.Push(c);
            nodes.Add(node);
        }
        nodes.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        return (nodes, errors);
    }

    public static MoveFile Parse(ReadOnlySpan<byte> data, IReadOnlyDictionary<uint, string>? dictionaries = null)
    {
        if (!IsMove(data)) throw new InvalidDataException("not a version 19 move network");
        var networks = new List<MoveNetwork>();
        int pos = 0;
        while (pos < data.Length)
        {
            if (pos + 0x20 > data.Length || !data.Slice(pos, 4).SequenceEqual("MoVE"u8)) throw new InvalidDataException($"missing network magic at 0x{pos:x}");
            if (U32(data, pos + 4) != Version) throw new InvalidDataException($"unsupported network version at 0x{pos:x}");
            uint crc = U32(data, pos + 0x14), size = U32(data, pos + 0x18);
            int p = pos + 0x20;
            var requests = Hashes(data, ref p);
            var flags = Hashes(data, ref p);
            uint tail = U32(data, p);
            int parameterCount = (int)U32(data, p + 4);
            p += 8;
            if (parameterCount < 0 || p + 5L * parameterCount + 10 > data.Length) throw new InvalidDataException($"truncated parameter table at 0x{p:x}");
            var parameters = new List<MoveParameter>(parameterCount);
            for (int i = 0; i < parameterCount; i++, p += 5) parameters.Add(new MoveParameter(U32(data, p).ToString("x8"), data[p + 4], ParameterKind(data[p + 4])));
            MoveOutput? output = tail == 2 ? new MoveOutput(U16(data, p), U32(data, p + 2).ToString("x8"), U32(data, p + 6).ToString("x8")) : null;
            p += 10;
            long overhead = 12 + 4L * requests.Count + 4L * flags.Count;
            long nodeBytes = size - overhead;
            if (nodeBytes < 8 || p + nodeBytes > data.Length) throw new InvalidDataException($"bad node data size at 0x{pos:x}");
            var nd = data.Slice(p, (int)nodeBytes);
            p += (int)nodeBytes;
            var (nodes, errors) = Graph(nd, dictionaries);
            ushort rootType = U16(nd, 0);
            networks.Add(new MoveNetwork(networks.Count, crc.ToString("x8"), size, nd.Length, tail, output, requests, flags, parameters, rootType, NodeType(rootType), U32(nd, 4).ToString("x8"), nodes, errors));
            pos = p;
        }
        return new MoveFile(data.Length, networks);
    }
}
