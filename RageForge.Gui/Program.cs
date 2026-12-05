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
        if (OperatingSystem.IsWindows() && args is [RageForge.Gui.Update.Updater.FinishArgument, var pid, var from, var appDir])
        {
            Environment.Exit(RageForge.Gui.Update.Updater.Finish(pid, from, appDir));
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
