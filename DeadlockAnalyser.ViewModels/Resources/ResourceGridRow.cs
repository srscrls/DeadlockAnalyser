using System.ComponentModel;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.ViewModels.Resources;

// Keep live server values separate from the immutable deadlock report.
public sealed class ResourceGridRow(ResourceDetails item) : INotifyPropertyChanged
{
    public ResourceDetails Item { get; } = item;
    private KeyCandidate? candidate;
    public string? Badge => candidate?.Note is { } note ? $"{KeyValue}\n{note}" : Item.KeyLabel(KeyValue);
    public string? KeyValue { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    public void UpdateKey(KeyCandidate? value)
    {
        if (candidate == value) return;
        candidate = value;
        KeyValue = value?.Value;
        PropertyChanged?.Invoke(this, new(nameof(Badge)));
        PropertyChanged?.Invoke(this, new(nameof(KeyValue)));
    }
}
