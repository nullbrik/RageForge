/* RAGEFORGE - Splash Window */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace RageForge.Gui.Views;

public partial class SplashWindow : Window
{
#if DEBUG
    private const int MinStepMs = 2500;
#else
    private const int MinStepMs = 350;
#endif
    private const int FrameMs = 16;

    private double _shown;

    public SplashWindow()
    {
        InitializeComponent();
        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        VersionText.Text = version is null ? "" : "v" + version.Split('+')[0];
    }

    public async Task RunAsync(IReadOnlyList<(string Label, Func<Task> Work)> steps)
    {
        for (int i = 0; i < steps.Count; i++)
        {
            StatusText.Text = steps[i].Label;
            var sw = Stopwatch.StartNew();
            await steps[i].Work();
            int rest = MinStepMs - (int)sw.ElapsedMilliseconds;
            await AnimateTo((i + 1) / (double)steps.Count, Math.Max(rest, 120));
        }
    }

    private async Task AnimateTo(double target, int durationMs)
    {
        double from = _shown;
        var sw = Stopwatch.StartNew();
        while (true)
        {
            double t = Math.Min(1, sw.ElapsedMilliseconds / (double)durationMs);
            double eased = 1 - Math.Pow(1 - t, 3);
            SetProgress(from + (target - from) * eased);
            if (t >= 1)
                break;
            await Task.Delay(FrameMs);
        }
    }

    private void SetProgress(double value)
    {
        _shown = value;
        BarFill.Width = BarTrack.Bounds.Width * Math.Clamp(value, 0, 1);
    }
}
