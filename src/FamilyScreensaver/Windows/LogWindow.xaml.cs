using System.Windows;
using FamilyScreensaver.Core.Diagnostics;

namespace FamilyScreensaver.Windows;

public partial class LogWindow : Window
{
    public LogWindow()
    {
        InitializeComponent();
        LoadLog();
    }

    private void LoadLog()
    {
        string text = Log.ReadTail();
        LogText.Text = text.Length == 0 ? "(The log is empty.)" : text;
        LogText.ScrollToEnd();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => LoadLog();

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Clear the log? This can't be undone.", "Family Screensaver",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        if (!Log.Clear())
            MessageBox.Show(this, "The log could not be cleared.", "Family Screensaver",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        LoadLog();
    }
}
