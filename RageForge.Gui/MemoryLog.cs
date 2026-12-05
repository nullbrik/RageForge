/* RAGEFORGE - Memory Log */

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia.Threading;

namespace RageForge.Gui;

public static class MemoryLog
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Func<string>> Sources = new();

    public static bool Enabled { get; private set; }

    private static string? _path;
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly object Gate = new();

    public static void Event(string text)
    {
        if (_path is not { } path) return;
        lock (Gate)
        {
            try { File.AppendAllText(path, $"{Clock.Elapsed.TotalSeconds:F2}s {text}{Environment.NewLine}"); }
            catch (IOException) { }
        }
    }

    public static void Report(string key, Func<string> text)
    {
        if (Enabled) Sources[key] = text;
    }

    public static void Start()
    {
        if (Environment.GetEnvironmentVariable("RAGEFORGE_MEMLOG") is not { Length: > 0 } path) return;
        Enabled = true;
        _path = path;
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timer.Tick += (_, _) =>
        {
            using var self = Process.GetCurrentProcess();
            var gc = GC.GetGCMemoryInfo();
            string line = $"{clock.Elapsed.TotalSeconds:F0}s working set {self.WorkingSet64 >> 20} MB, private {self.PrivateMemorySize64 >> 20} MB, gc heap {gc.HeapSizeBytes >> 20} MB, gc committed {gc.TotalCommittedBytes >> 20} MB; {string.Join(" || ", Sources.Select(s => s.Key + ": " + s.Value()))}";
            try { File.AppendAllText(path, line + Environment.NewLine); }
            catch (IOException) { }
        };
        timer.Start();
    }
}
