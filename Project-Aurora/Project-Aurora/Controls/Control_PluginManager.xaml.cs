using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using AuroraRgb.Settings;

namespace AuroraRgb.Controls;

/// <summary>
/// Settings > Modules & Sensors: hardware sensors, optional modules and plugins.
/// </summary>
public partial class Control_PluginManager
{
    private readonly Task<PluginManager> _host;

    public Control_PluginManager(Task<PluginManager> host)
    {
        _host = host;

        InitializeComponent();

        Loaded += async (_, _) =>
        {
            var plugins = (await _host).Plugins;
            PluginsList.ItemsSource = plugins;
            NoPluginsText.Visibility = plugins.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
    }

    private async void chkEnabled_Checked(object? sender, RoutedEventArgs e)
    {
        if (sender == null)
            return;
        var chk = (CheckBox)sender;
        var plugin = (KeyValuePair<string, IPlugin>)chk.DataContext;
        (await _host).SetPluginEnabled(plugin.Key, (bool)chk.IsChecked);
    }
}