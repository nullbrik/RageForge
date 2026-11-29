/* RAGEFORGE - GUI Entry Point */

using Avalonia;
using System;

namespace RageForge.Gui;

sealed class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (OperatingSystem.IsWindows() && args is [RageForge.Gta6.Rpf9.GameExecutable.HostArgument, var exe])
        {
            Environment.Exit(RageForge.Gta6.Rpf9.GameCipherHost.Run(exe));
            return;
        }
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
