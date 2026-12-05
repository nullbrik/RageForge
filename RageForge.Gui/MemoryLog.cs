/* RAGEFORGE - Memory Log */

using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Threading;

namespace RageForge.Gui;

public static class MemoryLog
{
    public static Func<string>? Renderer { get; set; }

    public static void Start()
    {
        if (Environment.GetEnvironmentVariable("RAGEFORGE_MEMLOG") is not { Length: > 0 } path) return;
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timer.Tick += (_, _) =>
        {
            using var self = Process.GetCurrentProcess();
            var gc = GC.GetGCMemoryInfo();
            string line = $"{clock.Elapsed.TotalSeconds:F0}s working set {self.WorkingSet64 >> 20} MB, private {self.PrivateMemorySize64 >> 20} MB, gc heap {gc.HeapSizeBytes >> 20} MB, gc committed {gc.TotalCommittedBytes >> 20} MB; {Renderer?.Invoke() ?? "no d3d12 renderer"}";
            try { File.AppendAllText(path, line + Environment.NewLine); }
            catch (IOException) { }
        };
        timer.Start();
    }
}
