using DeadlockAnalyser.Core;
using System.ComponentModel;

namespace DeadlockAnalyser;

// Keep live server values separate from the immutable deadlock report.
internal sealed class ResourceGridRow(ResourceDetails item) : INotifyPropertyChanged
{
    public ResourceDetails Item { get; } = item;
    public string? Badge => Item.KeyLabel(KeyValue);
    public string? KeyValue { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    public void UpdateKey(string? value)
    {
        if (KeyValue == value) return;
        KeyValue = value;
        PropertyChanged?.Invoke(this, new(nameof(Badge)));
        PropertyChanged?.Invoke(this, new(nameof(KeyValue)));
    }
}
