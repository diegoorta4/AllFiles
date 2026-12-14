using System.ComponentModel;
using AllFiles.Core;

namespace AllFiles.App;

/// <summary>A file of the list and how its conversion is going.</summary>
public sealed class FileItem : INotifyPropertyChanged
{
    private readonly CancellationTokenSource _cancel = new();

    public FileItem(string path)
    {
        FullPath = path;
        Target = FileConverter.TargetFor(path)!;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string FullPath { get; }
    public string Name => Path.GetFileName(FullPath);
    public string Target { get; }
    public string TargetName => Localizer.T(Target == "pdf" ? "ToPdf" : "ToWord");

    public bool IsRunning { get; private set; }
    public double Progress { get; private set; }
    public ConversionResult? Result { get; private set; }

    public bool IsWaiting => !IsRunning && Result is null;
    public bool IsDone => Result?.OutputPath is not null;
    public bool IsError => Result is { OutputPath: null, Outcome: not ConversionOutcome.Cancelled };
    public CancellationToken CancellationToken => _cancel.Token;

    public string Status => Result is { } result
        ? result.Outcome switch
        {
            ConversionOutcome.Done => Localizer.T("Done", Path.GetFileName(result.OutputPath!)),
            ConversionOutcome.DoneWithoutText => Localizer.T("DoneWithoutText", Path.GetFileName(result.OutputPath!)),
            _ => Localizer.T(result.Outcome.ToString()),
        }
        : Localizer.T(IsRunning ? "Converting" : "Waiting");

    /// <summary>What the engine said when it failed, for the tooltip.</summary>
    public string? Detail => Result?.Detail;

    public void Start()
    {
        IsRunning = true;
        Changed();
    }

    public void Report(double progress)
    {
        Progress = progress;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Progress)));
    }

    public void Finish(ConversionResult result)
    {
        IsRunning = false;
        Result = result;
        Changed();
    }

    public void Cancel() => _cancel.Cancel();

    /// <summary>Everything shown changes, also when another language is chosen.</summary>
    public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
