/* RAGEFORGE - Splash Window */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace RageForge.Gui.Views;

public sealed partial class SplashWindow : Window
{
    private const int StepAnimationMs = 120;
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
            await steps[i].Work();
            await AnimateTo((i + 1) / (double)steps.Count, StepAnimationMs);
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
