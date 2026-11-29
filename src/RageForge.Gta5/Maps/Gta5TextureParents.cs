/* RAGEFORGE - GTA V Texture Parents */

using System.Buffers.Binary;
using System.Text;
using System.Xml.Linq;
using RageForge.Core.Hashing;

namespace RageForge.Gta5.Maps;

public static class Gta5TextureParents
{
    public const uint RbfMagic = 0x30464252;
    private const int MaxDepth = 64;

    public static bool IsParentList(string fileName) =>
        fileName.Equals("gtxd.ymt", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("gtxd.meta", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("mph4_gtxd.ymt", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("vehicles.meta", StringComparison.OrdinalIgnoreCase);

    public static List<(string Child, string Parent)> Read(byte[] data) =>
        data.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(data) == RbfMagic ? ReadRbf(data) : ReadXml(data);

    public static void AddTo(Dictionary<uint, uint> parents, IEnumerable<(string Child, string Parent)> pairs)
    {
        foreach (var (child, parent) in pairs)
            if (child.Length > 0 && parent.Length > 0)
                parents.TryAdd(Joaat.Hash(child.ToLowerInvariant()), Joaat.Hash(parent.ToLowerInvariant()));
    }

    public static IEnumerable<uint> Chain(IReadOnlyDictionary<uint, uint> parents, uint dictionary)
    {
        var seen = new HashSet<uint>();
        for (uint current = dictionary; current != 0 && seen.Add(current) && seen.Count <= MaxDepth; current = parents.GetValueOrDefault(current))
            yield return current;
    }

    private static List<(string Child, string Parent)> ReadXml(byte[] data)
    {
        var pairs = new List<(string, string)>();
        var doc = XDocument.Parse(Encoding.UTF8.GetString(data).TrimStart('﻿'));
        foreach (var item in doc.Descendants().Where(e => e.Element("parent") is not null && e.Element("child") is not null))
            pairs.Add((item.Element("child")!.Value.Trim(), item.Element("parent")!.Value.Trim()));
        return pairs;
    }

    private static List<(string Child, string Parent)> ReadRbf(byte[] data)
    {
        var pairs = new List<(string, string)>();
        var names = new List<string>();
        var stack = new Stack<string>();
        string? field = null, child = null, parent = null;
        int at = 4;
        while (at < data.Length)
        {
            byte descriptor = data[at++];
            if (descriptor == 0xFF)
            {
                Expect(data, ref at);
                if (stack.Count == 0) break;
                string closed = stack.Pop();
                if (closed == "item" && child is not null && parent is not null)
                    pairs.Add((child, parent));
                if (closed == "item") child = parent = null;
                field = null;
                continue;
            }
            if (descriptor == 0xFD)
            {
                Expect(data, ref at);
                int length = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at));
                at += 4;
                string value = Encoding.ASCII.GetString(data, at, length).TrimEnd('\0');
                at += length;
                if (field == "child") child = value;
                else if (field == "parent") parent = value;
                continue;
            }
            byte type = data[at++];
            if (descriptor == names.Count)
            {
                int nameLength = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(at));
                at += 2;
                names.Add(Encoding.ASCII.GetString(data, at, nameLength));
                at += nameLength;
            }
            else if (descriptor > names.Count)
                throw new InvalidDataException($"rbf descriptor {descriptor} out of range.");
            string name = names[descriptor];
            switch (type)
            {
                case 0x00:
                    stack.Push(name);
                    field = name;
                    at += 6;
                    break;
                case 0x10:
                case 0x40:
                    at += 4;
                    break;
                case 0x20:
                case 0x30:
                    break;
                case 0x50:
                    at += 12;
                    break;
                case 0x60:
                    int length = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(at));
                    at += 2 + length;
                    break;
                default:
                    throw new InvalidDataException($"rbf data type 0x{type:x2} not supported.");
            }
        }
        return pairs;
    }

    private static void Expect(byte[] data, ref int at)
    {
        if (data[at++] != 0xFF)
            throw new InvalidDataException("rbf marker 0xFF expected.");
    }
}
