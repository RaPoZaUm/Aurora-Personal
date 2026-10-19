using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AuroraRgb.Settings.Controls;

/// <summary>
/// Small dialog that asks for one line of text, used to rename profiles.
/// </summary>
public sealed class Window_TextPrompt : Window
{
    private readonly TextBox _box;

    private Window_TextPrompt(string title, string label, string initial)
    {
        Title = title;
        Width = 360;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        });

        _box = new TextBox { Text = initial, Height = 28, VerticalContentAlignment = VerticalAlignment.Center };
        panel.Children.Add(_box);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };
        var save = new Button { Content = "Save", Width = 84, Height = 28, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Cancel", Width = 84, Height = 28, IsCancel = true };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        Content = panel;
        Loaded += (_, _) =>
        {
            _box.Focus();
            _box.SelectAll();
        };
    }

    /// <summary>Returns the text entered, or null if cancelled.</summary>
    public static string? Ask(Window? owner, string title, string label, string initial)
    {
        var window = new Window_TextPrompt(title, label, initial);
        if (owner != null)
            window.Owner = owner;
        return window.ShowDialog() == true ? window._box.Text : null;
    }
}
