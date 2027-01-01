using System.Windows;

namespace FamilyScreensaver;

/// <summary>Small WPF helpers shared across windows, layouts and controls.</summary>
internal static class WpfHelpers
{
    public static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
