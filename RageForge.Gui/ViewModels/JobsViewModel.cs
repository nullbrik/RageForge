/* RAGEFORGE - Jobs View Model */

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RageForge.Gui.ViewModels;

public enum JobState
{
    Queued,
    Running,
    Done,
    Failed,
    Cancelled,
}

public sealed partial class JobItem : ObservableObject
{
    private const int MaxLog = 400;
    private readonly List<string> _lines = [];
    private readonly CancellationTokenSource _cts = new();

    public JobItem(string title, string? commandLine, Func<JobItem, CancellationToken, Task<string>> work)
    {
        Title = title;
        CommandLine = commandLine;
        Work = work;
    }

    public string Title { get; }

    public string? CommandLine { get; }

    internal Func<JobItem, CancellationToken, Task<string>> Work { get; }

    internal CancellationToken Token => _cts.Token;

    internal TaskCompletionSource<string?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(IsActive), nameof(IsRunning))]
    private JobState _state;

    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isIndeterminate = true;
    [ObservableProperty] private string _progressText = string.Empty;
    [ObservableProperty] private string _log = string.Empty;
    [ObservableProperty] private string _result = string.Empty;
    [ObservableProperty] private string _elapsed = string.Empty;

    public DateTime? Started { get; internal set; }

    public bool IsActive => State is JobState.Queued or JobState.Running;

    public bool IsRunning => State == JobState.Running;

    public string StateText => State switch
    {
        JobState.Queued => "queued",
        JobState.Running => "running",
        JobState.Done => "done",
        JobState.Failed => "failed",
        _ => "cancelled",
    };

    [RelayCommand]
    private void Cancel()
    {
        if (!IsActive) return;
        _cts.Cancel();
        if (State == JobState.Queued)
        {
            State = JobState.Cancelled;
            Completion.TrySetResult(null);
        }
    }

    public void Report(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        Dispatcher.UIThread.Post(() =>
        {
            ProgressText = line.Trim();
            if (JobsViewModel.ParseFraction(line) is { } f)
            {
                IsIndeterminate = false;
                Progress = f * 100;
            }
            Append(line);
        });
    }

    public void Fraction(double value)
    {
        Dispatcher.UIThread.Post(() =>
        {
            IsIndeterminate = false;
            Progress = Math.Clamp(value, 0, 1) * 100;
        });
    }

    internal void Append(string line)
    {
        _lines.Add(line.TrimEnd());
        if (_lines.Count > MaxLog) _lines.RemoveRange(0, _lines.Count - MaxLog);
        Log = string.Join(Environment.NewLine, _lines);
    }

    internal void Tick()
    {
        if (Started is { } s && IsRunning)
            Elapsed = FormatSpan(DateTime.Now - s);
    }

    internal static string FormatSpan(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
}

public sealed partial class JobField : ObservableObject
{
    public required string Label { get; init; }
    public required string Flag { get; init; }
    public required bool Optional { get; init; }
    public required bool IsSwitch { get; init; }
    public string Hint { get; init; } = string.Empty;
    [ObservableProperty] private string _value = string.Empty;
    [ObservableProperty] private bool _isOn;

    public bool IsText => !IsSwitch;
}

public sealed record JobCommand(string Section, string Name, string Template, string Description)
{
    public string Display => $"{Name}  {Template}";
}

public sealed partial class JobsViewModel : ViewModelBase, IDisposable
{
    private static readonly Regex UsageLine = new(@"^\s+rageforge\s+(.+?)\s{2,}(\S.*)$", RegexOptions.Compiled);
    private static readonly Regex FractionText = new(@"(\d[\d,  ]*)\s*(?:/|of)\s*(\d[\d,  ]*)", RegexOptions.Compiled);
    private static readonly Regex PercentText = new(@"(\d{1,3}(?:\.\d+)?)\s*%", RegexOptions.Compiled);
    private static readonly Regex Placeholder = new(@"<[^>]+>|\[[^\]]+\]|\S+", RegexOptions.Compiled);

    private readonly Func<string> _gameRoot;
    private readonly Queue<JobItem> _queue = new();
    private readonly DispatcherTimer _timer;
    private bool _running;
    private List<JobCommand> _allCommands = [];

    public JobsViewModel(Func<string> gameRoot)
    {
        _gameRoot = gameRoot;
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            foreach (var j in Jobs)
                j.Tick();
        });
        _timer.Start();
    }

    public ObservableCollection<JobItem> Jobs { get; } = [];

    public ObservableCollection<JobCommand> Commands { get; } = [];

    public ObservableCollection<JobField> Fields { get; } = [];

    [ObservableProperty] private JobItem? _selectedJob;
    [ObservableProperty] private JobCommand? _selectedCommand;
    [ObservableProperty] private string _commandSearch = string.Empty;
    [ObservableProperty] private string _catalogInfo = "Commands are listed from the command-line tool the first time this page opens.";
    [ObservableProperty] private int _activeCount;

    public string? CliPath { get; private set; } = FindCli();

    private string? ResolveCli()
    {
        if (CliPath is { } known && File.Exists(known)) return known;
        CliPath = FindCli();
        OnPropertyChanged(nameof(CliPath));
        OnPropertyChanged(nameof(HasCli));
        return CliPath;
    }

    public bool HasCli => CliPath is not null;

    public string Summary => ActiveCount == 0 ? "No job running" : $"{ActiveCount} job{(ActiveCount == 1 ? "" : "s")} queued or running";

    partial void OnActiveCountChanged(int value) => OnPropertyChanged(nameof(Summary));

    partial void OnCommandSearchChanged(string value) => FilterCommands();

    partial void OnSelectedCommandChanged(JobCommand? value)
    {
        Fields.Clear();
        if (value is null) return;
        foreach (Match m in Placeholder.Matches(value.Template))
        {
            string token = m.Value;
            if (token.StartsWith('<'))
            {
                string name = token[1..^1];
                Fields.Add(new JobField
                {
                    Label = name,
                    Flag = string.Empty,
                    Optional = false,
                    IsSwitch = false,
                    Hint = name,
                    Value = name.Equals("gameRoot", StringComparison.OrdinalIgnoreCase) ? _gameRoot() : string.Empty,
                });
            }
            else if (token.StartsWith('['))
            {
                var parts = token[1..^1].Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                bool flag = parts[0].StartsWith("--", StringComparison.Ordinal);
                Fields.Add(new JobField
                {
                    Label = token[1..^1],
                    Flag = flag ? parts[0] : string.Empty,
                    Optional = true,
                    IsSwitch = flag && parts.Length == 1,
                    Hint = parts.Length > 1 ? parts[1] : parts[0],
                });
            }
        }
    }

    public async Task LoadCommandsAsync()
    {
        if (_allCommands.Count > 0) return;
        if (ResolveCli() is not { } cli)
        {
            CatalogInfo = "The command-line tool (rageforge.exe) was not found next to RageForge; only the jobs started from the app run here.";
            return;
        }
        try
        {
            var (code, output) = await CaptureAsync(cli, []);
            _allCommands = ParseCommands(output);
            CatalogInfo = _allCommands.Count == 0 ? $"No command found in the help of {cli} (exit code {code})." : $"{_allCommands.Count} commands from {cli}";
            FilterCommands();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            CatalogInfo = $"Cannot list the commands: {ex.Message}";
        }
    }

    public static List<JobCommand> ParseCommands(string help)
    {
        var list = new List<JobCommand>();
        string section = "Commands";
        foreach (var raw in help.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length > 0 && !char.IsWhiteSpace(line[0]) && line.EndsWith(':'))
            {
                section = line[..^1].Trim();
                continue;
            }
            if (UsageLine.Match(line) is not { Success: true } m) continue;
            var words = m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int split = Array.FindIndex(words, w => w.StartsWith('<') || w.StartsWith('[') || w.StartsWith('-'));
            if (split < 0) split = words.Length;
            if (split == 0) continue;
            list.Add(new JobCommand(section, string.Join(' ', words[..split]), string.Join(' ', words[split..]), m.Groups[2].Value.Trim()));
        }
        return list;
    }

    private void FilterCommands()
    {
        var q = CommandSearch.Trim();
        Commands.Clear();
        foreach (var c in _allCommands.Where(c => q.Length == 0 || c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                     || c.Description.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Section.Contains(q, StringComparison.OrdinalIgnoreCase)))
            Commands.Add(c);
    }

    [RelayCommand]
    private void RunCommand()
    {
        if (SelectedCommand is not { } c || ResolveCli() is null) return;
        var args = new List<string>(c.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        foreach (var f in Fields)
        {
            if (f.IsSwitch)
            {
                if (f.IsOn) args.Add(f.Flag);
                continue;
            }
            string v = f.Value.Trim();
            if (v.Length == 0)
            {
                if (!f.Optional)
                {
                    CatalogInfo = $"Fill in '{f.Label}' first.";
                    return;
                }
                continue;
            }
            if (f.Flag.Length > 0) args.Add(f.Flag);
            args.AddRange(SplitArgs(v));
        }
        EnqueueCli(c.Name, args);
    }

    public static IEnumerable<string> SplitArgs(string text)
    {
        var sb = new StringBuilder();
        bool quoted = false, any = false;
        foreach (char ch in text)
        {
            if (ch == '"')
            {
                quoted = !quoted;
                any = true;
                continue;
            }
            if (char.IsWhiteSpace(ch) && !quoted)
            {
                if (any) yield return sb.ToString();
                sb.Clear();
                any = false;
                continue;
            }
            sb.Append(ch);
            any = true;
        }
        if (any) yield return sb.ToString();
    }

    public JobItem EnqueueCli(string title, IReadOnlyList<string> args)
    {
        string cli = ResolveCli() ?? "rageforge";
        string line = "rageforge " + string.Join(' ', args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
        return Enqueue(new JobItem(title, line, async (job, ct) =>
        {
            var (code, _) = await CaptureAsync(cli, args, job, ct);
            if (code != 0) throw new InvalidOperationException($"exit code {code}");
            return job.ProgressText.Length > 0 ? job.ProgressText : "finished";
        }));
    }

    public JobItem Enqueue(string title, Func<JobItem, CancellationToken, string> work) =>
        Enqueue(new JobItem(title, null, (job, ct) => Task.Run(() => work(job, ct), ct)));

    public async Task<string?> RunAsync(string title, Func<JobItem, CancellationToken, string> work)
    {
        var job = Enqueue(title, work);
        var result = await job.Completion.Task;
        if (job.State == JobState.Failed) throw new InvalidOperationException(job.Result);
        return result;
    }

    private JobItem Enqueue(JobItem job)
    {
        Jobs.Insert(0, job);
        _queue.Enqueue(job);
        SelectedJob ??= job;
        UpdateCount();
        _ = PumpAsync();
        return job;
    }

    private async Task PumpAsync()
    {
        if (_running) return;
        _running = true;
        try
        {
            while (_queue.TryDequeue(out var job))
            {
                if (job.State != JobState.Queued) continue;
                job.State = JobState.Running;
                job.Started = DateTime.Now;
                UpdateCount();
                string? result = null;
                try
                {
                    result = await job.Work(job, job.Token);
                    job.State = JobState.Done;
                    job.Result = result;
                    job.Progress = 100;
                    job.IsIndeterminate = false;
                }
                catch (OperationCanceledException)
                {
                    job.State = JobState.Cancelled;
                    job.Result = "Cancelled.";
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                                               or ArgumentException or IndexOutOfRangeException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    job.State = JobState.Failed;
                    job.Result = ex.Message;
                    job.Append($"failed: {ex.Message}");
                }
                job.Tick();
                if (job.Started is { } s) job.Elapsed = JobItem.FormatSpan(DateTime.Now - s);
                job.Completion.TrySetResult(job.State == JobState.Done ? result : null);
                UpdateCount();
            }
        }
        finally
        {
            _running = false;
        }
    }

    private void UpdateCount() => ActiveCount = Jobs.Count(j => j.IsActive);

    [RelayCommand]
    private void ClearFinished()
    {
        foreach (var j in Jobs.Where(j => !j.IsActive).ToList())
            Jobs.Remove(j);
        if (SelectedJob is { IsActive: false }) SelectedJob = Jobs.FirstOrDefault();
    }

    public static double? ParseFraction(string line)
    {
        var fractions = FractionText.Matches(line);
        if (fractions.Count > 0)
        {
            var m = fractions[^1];
            if (long.TryParse(Digits(m.Groups[1].Value), NumberStyles.None, CultureInfo.InvariantCulture, out long done)
                && long.TryParse(Digits(m.Groups[2].Value), NumberStyles.None, CultureInfo.InvariantCulture, out long total) && total > 0 && done <= total)
                return (double)done / total;
        }
        var percents = PercentText.Matches(line);
        if (percents.Count > 0 && double.TryParse(percents[^1].Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double p) && p <= 100)
            return p / 100;
        return null;
    }

    private static string Digits(string s) => new([.. s.Where(char.IsAsciiDigit)]);

    private static string? FindCli()
    {
        string exe = OperatingSystem.IsWindows() ? "rageforge.exe" : "rageforge";
        string here = Path.Combine(AppContext.BaseDirectory, exe);
        if (File.Exists(here)) return here;
        try
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                var bin = Path.Combine(dir.FullName, "RageForge.Cli", "bin");
                if (!Directory.Exists(bin)) continue;
                if (new DirectoryInfo(bin).EnumerateFiles(exe, SearchOption.AllDirectories)
                        .Where(f => File.Exists(Path.ChangeExtension(f.FullName, ".dll")))
                        .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName is { } found)
                    return found;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                string candidate = Path.Combine(folder, exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }

    private static async Task<(int Code, string Output)> CaptureAsync(string cli, IReadOnlyList<string> args, JobItem? job = null, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(cli)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException($"Cannot start {cli}");
        var all = new StringBuilder();
        var gate = new Lock();
        async Task Pump(StreamReader reader)
        {
            var buffer = new char[4096];
            var line = new StringBuilder();
            int n;
            while ((n = await reader.ReadAsync(buffer, CancellationToken.None)) > 0)
                for (int i = 0; i < n; i++)
                {
                    char ch = buffer[i];
                    if (ch is '\r' or '\n')
                    {
                        if (line.Length > 0)
                        {
                            string text = line.ToString();
                            lock (gate) all.AppendLine(text);
                            job?.Report(text);
                            line.Clear();
                        }
                        continue;
                    }
                    line.Append(ch);
                }
            if (line.Length > 0)
            {
                lock (gate) all.AppendLine(line.ToString());
                job?.Report(line.ToString());
            }
        }
        var outTask = Pump(process.StandardOutput);
        var errTask = Pump(process.StandardError);
        using (ct.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
        }))
        {
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(outTask, errTask);
        }
        ct.ThrowIfCancellationRequested();
        return (process.ExitCode, all.ToString());
    }

    public void Dispose()
    {
        _timer.Stop();
        foreach (var j in Jobs.Where(j => j.IsActive).ToList())
            j.CancelCommand.Execute(null);
    }
}
