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

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            if (HasDirectOpen(args))
            {
                CrashLog.Install();
                LegacyFiles.Clean();
                desktop.MainWindow = CreateGta6Window(args);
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
        Array.IndexOf(args, "--open") >= 0 || Array.IndexOf(args, "--world") >= 0 || Array.IndexOf(args, "--time") >= 0;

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

        var launcher = new LauncherWindow();
        launcher.GameChosen += (game, _) => OnGameChosen(desktop, launcher, game);
        SwitchTo(desktop, splash, launcher);
    }

    private static void OnGameChosen(IClassicDesktopStyleApplicationLifetime desktop, LauncherWindow launcher, GameKind game)
    {
        switch (game)
        {
            case GameKind.Gta6:
                SwitchTo(desktop, launcher, CreateGta6Window([]));
                break;
            case GameKind.Gta5:
                launcher.ShowStatus("GTA V keys loaded. The GTA V explorer is not in the GUI yet: use 'rageforge gtav' in the meantime.");
                break;
            default:
                launcher.ShowStatus("Red Dead Redemption 2 folder saved. RDR2 support is not available yet.");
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

    private static MainWindow CreateGta6Window(string[] args)
    {
        var vm = new MainViewModel(new Gta6Source(GameFolders.Get(GameKind.Gta6) ?? string.Empty));
        CrashLog.Report = message => Avalonia.Threading.Dispatcher.UIThread.Post(() => vm.Status = message);
        var window = new MainWindow { DataContext = vm };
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
                vm.World.TimeOfDay = Math.Clamp(hours, 0, 23.99);
            int w = Array.IndexOf(args, "--world");
            if (w >= 0 && w + 1 < args.Length)
                vm.OpenWorldByName(args[w + 1]);
        };
        return window;
    }
}
