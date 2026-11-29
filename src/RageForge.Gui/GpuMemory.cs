/* RAGEFORGE - GPU Memory */

using System;
using Microsoft.Win32;

namespace RageForge.Gui;

public static class GpuMemory
{
    private const string AdapterClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static long TotalBytes { get; } = Read();

    public static long Budget(double share, long min, long max) =>
        TotalBytes <= 0 ? min : Math.Clamp((long)(TotalBytes * share), min, max);

    private static long Read()
    {
        if (!OperatingSystem.IsWindows()) return 0;
        long best = 0;
        try
        {
            using var adapters = Registry.LocalMachine.OpenSubKey(AdapterClass);
            if (adapters is null) return 0;
            foreach (var name in adapters.GetSubKeyNames())
            {
                if (name.Length != 4 || !char.IsDigit(name[0])) continue;
                try
                {
                    using var adapter = adapters.OpenSubKey(name);
                    long size = adapter?.GetValue("HardwareInformation.qwMemorySize") switch
                    {
                        long l => l,
                        byte[] b when b.Length >= 8 => BitConverter.ToInt64(b),
                        byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b),
                        int i => (uint)i,
                        _ => 0,
                    };
                    best = Math.Max(best, size);
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
        }
        return best;
    }
}
