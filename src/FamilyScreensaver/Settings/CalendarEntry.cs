using System.ComponentModel;
using System.Runtime.CompilerServices;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Settings;

/// <summary>A calendar being edited in the settings window.</summary>
public sealed class CalendarEntry : INotifyPropertyChanged
{
    private string _name;
    private string _link;
    private string _color;

    public CalendarEntry(CalendarSource source)
    {
        _name = source.Name;
        _link = source.Link;
        _color = source.Color;
    }

    public string Name { get => _name; set => Set(ref _name, value); }

    public string Link { get => _link; set => Set(ref _link, value); }

    public string Color { get => _color; set => Set(ref _color, value); }

    public CalendarSource ToSource() => new() { Name = Name.Trim(), Link = Link.Trim(), Color = Color };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set(ref string field, string value, [CallerMemberName] string? property = null)
    {
        if (field == value)
            return;
        field = value ?? "";
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }
}
