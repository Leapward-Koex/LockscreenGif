using CommunityToolkit.Mvvm.ComponentModel;
using LockscreenGif.Localization;
using LockscreenGif.Models.Diagnostics;
using Microsoft.UI.Xaml;

namespace LockscreenGif.ViewModels;

/// <summary>WinUI status and expansion state, kept separate from persisted diagnostic evidence.</summary>
public sealed class DiagnosticFindingViewModel : ObservableObject
{
    private bool _isExpanded;

    public DiagnosticFindingViewModel(DiagnosticFinding finding, bool isFile = false)
    {
        var display = finding.Presentation;
        StableKey = display?.TitleKey ?? finding.Title;
        Title =
            isFile ? Loc.Isolate(FileLabel(finding.Title))
            : display?.TitleKey is { } key ? Loc.Get(key)
            : finding.Title;
        Detail = display is null ? finding.Detail : string.Join(Environment.NewLine, display.Messages.Select(Render));
        Children = finding.Children.Select(child => new DiagnosticFindingViewModel(child, isFile: true)).ToArray();
        var warning = finding.Severity is "Warning" or "Error" || Children.Any(child => child.WarningVisibility == Visibility.Visible);
        SuccessVisibility = !warning && finding.Severity == "Success" ? Visibility.Visible : Visibility.Collapsed;
        WarningVisibility = warning ? Visibility.Visible : Visibility.Collapsed;
        InformationVisibility = !warning && finding.Severity != "Success" ? Visibility.Visible : Visibility.Collapsed;
        var status =
            warning ? Loc.Get("Diag_NeedsAttention")
            : finding.Severity == "Success" ? Loc.Get("Diag_Passed")
            : Loc.Get("Diag_Information");
        var confidence = finding.Confidence switch
        {
            "User reported" => Loc.Get("Diag_UserReported"),
            "Experimental" => Loc.Get("Diag_Experimental"),
            "Inconclusive" => Loc.Get("Diag_Inconclusive"),
            "Unverified timing" => Loc.Get("Diag_UnverifiedTiming"),
            "Not observed" => Loc.Get("Diag_NotObserved"),
            "Configuration evidence" => Loc.Get("Diag_Configuration"),
            _ => null,
        };
        StatusDescription = confidence is null ? status : Loc.Get("Diag_StatusConfidence", status, confidence);
        AccessibleStatus = Loc.Get("Diag_StatusTitle", status, Title);
    }

    internal string StableKey { get; }

    internal static string Render(DiagnosticMessage message) => Loc.Get(message.Key, message.Arguments.Select(FormatArgument).ToArray());

    private static object? FormatArgument(object? value) =>
        value switch
        {
            DiagnosticMessage message => Render(message),
            string data => Loc.Isolate(data),
            DateTimeOffset timestamp => Loc.Isolate(timestamp.ToString("G") + timestamp.ToString(" zzz")),
            _ => value,
        };

    public string Title { get; }
    public string Detail { get; }
    public string StatusDescription { get; }
    public string AccessibleStatus { get; }
    public IReadOnlyList<DiagnosticFindingViewModel> Children { get; }
    public Visibility SuccessVisibility { get; }
    public Visibility WarningVisibility { get; }
    public Visibility InformationVisibility { get; }
    public Visibility GroupVisibility => Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LeafVisibility => Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    private static string FileLabel(string path)
    {
        var directory = Path.GetFileName(Path.GetDirectoryName(path));
        return string.IsNullOrWhiteSpace(directory) ? Path.GetFileName(path) : $"{directory} / {Path.GetFileName(path)}";
    }
}
