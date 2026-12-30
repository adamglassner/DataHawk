using System.ComponentModel;

namespace DataHawk.Models;

/// <summary>One section of the sidebar.</summary>
public sealed class ModuleInfo : INotifyPropertyChanged
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    /// <summary>Icon glyph from <see cref="Ic"/>.</summary>
    public required string Glyph { get; init; }
    public string Tagline { get; init; } = "";
    /// <summary>Pages that only make sense with a database open.</summary>
    public bool NeedsDatabase { get; init; } = true;
    /// <summary>For object pages (Queries, Forms…), the kind they list.</summary>
    public ObjectKind? Kind { get; init; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
