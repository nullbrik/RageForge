/* RAGEFORGE - App */

using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using RageForge.Gui.Sources;
using RageForge.Gui.ViewModels;
using RageForge.Gui.Views;

namespace RageForge.Gui;

public sealed partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Exit += (_, _) => RageForge.Gta6.Rpf9.TocCipher.Shutdown();
            var args = desktop.Args ?? [];
            if (Option(args, "--viewport") is { } viewport)
                RageForge.Gui.Controls.ViewportPreference.Force(viewport is "gl" or "opengl");
            if (HasDirectOpen(args))
            {
                CrashLog.Install();
                MemoryLog.Start();
                LegacyFiles.Clean();
                string? game = Option(args, "--game");
                IGameSource source = game == "rdr2"
                    ? new Rdr2Source(GameFolders.Get(GameKind.Rdr2) ?? string.Empty)
                    : Array.IndexOf(args, "--gta5-stream") >= 0 || game == "gta5"
                    ? new Gta5Source(GameFolders.Get(GameKind.Gta5) ?? string.Empty)
                    : new Gta6Source(GameFolders.Get(GameKind.Gta6) ?? string.Empty);
                desktop.MainWindow = CreateMainWindow(source, args);
            }
            else
            {
                var splash = new SplashWindow();
                splash.Opened += async (_, _) => await StartAsync(desktop, splash);
                desktop.MainWindow = splash;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static bool HasDirectOpen(string[] args) =>
        Array.IndexOf(args, "--open") >= 0 || Array.IndexOf(args, "--world") >= 0 || Array.IndexOf(args, "--ped") >= 0 || Array.IndexOf(args, "--time") >= 0
        || Array.IndexOf(args, "--gta5-stream") >= 0 || Array.IndexOf(args, "--stream") >= 0;

    private static async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop, SplashWindow splash)
    {
        await splash.RunAsync(
        [
            ("Starting...", () => { CrashLog.Install(); return Task.CompletedTask; }),
            ("Cleaning temporary files...", () => Task.Run(LegacyFiles.Clean)),
            ("Looking for game folders...", () => Task.Run(() =>
            {
                foreach (var game in Enum.GetValues<GameKind>())
                    GameFolders.Get(game);
            })),
            ("Ready", () => Task.CompletedTask),
        ]);

        SwitchTo(desktop, splash, CreateLauncher(desktop));
    }

    public static void BackToLauncher(Window from)
    {
        if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            SwitchTo(desktop, from, CreateLauncher(desktop));
    }

    private static LauncherWindow CreateLauncher(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var launcher = new LauncherWindow();
        if (Option(Environment.GetCommandLineArgs(), "--window") is { } placement && placement.Split(',') is [var x, var y, ..]
            && int.TryParse(x, out int px) && int.TryParse(y, out int py))
        {
            launcher.WindowStartupLocation = WindowStartupLocation.Manual;
            launcher.Position = new Avalonia.PixelPoint(px, py);
            launcher.ShowActivated = false;
        }
        launcher.GameChosen += (game, folder) => OnGameChosen(desktop, launcher, game, folder);
        return launcher;
    }

    private static void OnGameChosen(IClassicDesktopStyleApplicationLifetime desktop, LauncherWindow launcher, GameKind game, string folder)
    {
        switch (game)
        {
            case GameKind.Gta6:
                SwitchTo(desktop, launcher, CreateMainWindow(new Gta6Source(folder), []));
                break;
            case GameKind.Gta5:
                SwitchTo(desktop, launcher, CreateMainWindow(new Gta5Source(folder), []));
                break;
            case GameKind.Rdr2:
                SwitchTo(desktop, launcher, CreateMainWindow(new Rdr2Source(folder), []));
                break;
        }
    }

    private static void SwitchTo(IClassicDesktopStyleApplicationLifetime desktop, Window from, Window to)
    {
        desktop.MainWindow = to;
        to.Topmost = true;
        to.Show();
        to.Activate();
        from.Close();
        to.Topmost = false;
    }

    private static MainWindow CreateMainWindow(IGameSource source, string[] args)
    {
        var vm = new MainViewModel(source);
        CrashLog.Report = message => Avalonia.Threading.Dispatcher.UIThread.Post(() => vm.Status = message);
        var window = new MainWindow { DataContext = vm };
        if (Option(args, "--window") is { } placement && placement.Split(',') is [var x, var y, var w, var h]
            && int.TryParse(x, out int px) && int.TryParse(y, out int py) && int.TryParse(w, out int pw) && int.TryParse(h, out int ph))
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = new Avalonia.PixelPoint(px, py);
            window.Width = pw;
            window.Height = ph;
            window.ShowActivated = false;
        }
        if (Option(args, "--look") is { } look && look.Split(',') is [var lx, var ly, var lz, var lyaw, var lpitch, var ldist]
            && new[] { lx, ly, lz, lyaw, lpitch, ldist }.Select(s => float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : float.NaN).ToArray() is var l
            && !l.Any(float.IsNaN))
            window.StartView = (new System.Numerics.Vector3(l[0], l[1], l[2]), l[3], l[4], l[5]);
        if (Option(args, "--exposure") is { } exposure)
            window.WorldExposureMode = exposure;
        if (double.TryParse(Option(args, "--wear"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double startWear))
            RageForge.Gui.ViewModels.VehicleGarage.StartWear = startWear;
        if (double.TryParse(Option(args, "--primer"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double startPrimer))
            RageForge.Gui.ViewModels.VehicleGarage.StartPrimer = startPrimer;
        if (int.TryParse(Option(args, "--configuration"), System.Globalization.CultureInfo.InvariantCulture, out int startConfiguration))
            RageForge.Gui.ViewModels.VehicleGarage.StartConfiguration = startConfiguration;
        int at = Array.IndexOf(args, "--open");
        string? open = at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        window.Opened += async (_, _) =>
        {
            _ = vm.CheckForUpdateAsync();
            await vm.InitializeAsync();
            if (open is not null)
                vm.OpenByName(open);
            int t = Array.IndexOf(args, "--time");
            if (t >= 0 && t + 1 < args.Length && double.TryParse(args[t + 1], System.Globalization.CultureInfo.InvariantCulture, out var hours))
            {
                vm.World.TimeOfDay = Math.Clamp(hours, 0, 23.99);
                vm.GameWorld.TimeOfDay = Math.Clamp(hours, 0, 23.99);
            }
            if (Option(args, "--weather") is { } weather)
            {
                vm.World.Weather = weather;
                vm.GameWorld.Weather = weather;
            }
            if (Option(args, "--ped") is { } ped)
            {
                vm.IsPedsMode = true;
                await vm.Peds.ShowByNameAsync(ped, Option(args, "--anim"));
                var target = window.PedViewports.Active;
                if (Option(args, "--shading") is { } shading && Enum.TryParse<RageForge.Gui.Controls.ViewportView>(shading, true, out var mode))
                    target.ViewMode = mode;
                if (int.TryParse(Option(args, "--slot"), out int slot))
                    target.Slot = slot;
                if (Option(args, "--occlusion") is { } occlusion)
                    target.ScreenOcclusion = occlusion != "0";
                target.RequestNextFrameRendering();
            }
            int w = Array.IndexOf(args, "--world");
            if (w >= 0 && w + 1 < args.Length)
                vm.OpenWorldByName(args[w + 1]);
            if ((Option(args, "--stream") ?? Option(args, "--gta5-stream")) is { } ymap)
            {
                vm.GameWorld.EnableDlc = Array.IndexOf(args, "--dlc") >= 0;
                float view = float.TryParse(Option(args, "--view"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0f;
                vm.StreamFrom(ymap, view);
            }
        };
        return window;
    }

    private static string? Option(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
