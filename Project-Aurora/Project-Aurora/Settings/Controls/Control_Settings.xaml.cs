using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using AuroraRgb.Controls;
using AuroraRgb.Devices;
using AuroraRgb.Devices.RGBNet.Config;
using AuroraRgb.Modules;
using AuroraRgb.Modules.GameStateListen;
using AuroraRgb.Modules.HardwareMonitor;
using AuroraRgb.Modules.Layouts;
using Button = System.Windows.Controls.Button;
using MessageBox = System.Windows.MessageBox;

namespace AuroraRgb.Settings.Controls;

/// <summary>
/// Interaction logic for Control_Settings.xaml
/// </summary>
public partial class Control_Settings
{
    private readonly Task<AuroraHttpListener?> _httpListener;

    public Control_Settings(Task<PluginManager> pluginManager, Task<AuroraHttpListener?> httpListener,
        Task<DeviceManager> deviceManager, Task<IpcListener?> ipcListener, Task<KeyboardLayoutManager> layoutManager)
    {
        _httpListener = httpListener;
        InitializeComponent();

        var v = FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).FileVersion ?? "?";
        var o = FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).CompanyName ?? "Aurora-RGB";
        var r = FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).ProductName ?? "Aurora";

        lblVersion.Content = (v[0].ToString().Length > 0 ? "" : "beta ") + $"{v} {o}/{r}";
        LnkIssues.NavigateUri = new Uri($"https://github.com/{o}/{r}/issues/");
        LnkRepository.NavigateUri = new Uri($"https://github.com/{o}/{r}");
        LnkContributors.NavigateUri = new Uri($"https://github.com/{o}/{r}#contributors-");

        var devicesAndWrappers = new Control_SettingsDevicesAndWrappers(deviceManager, layoutManager);
        var controlDeviceManager = new Control_DeviceManager(deviceManager, ipcListener);
        var deviceMapping = new DeviceMapping(deviceManager, ipcListener);
        var plugins = new Control_PluginManager(pluginManager);
        var advancedSettings = new Control_AdvancedSettings();
        
        // Personal build: tabs scroll when the window is too small to show everything.
        DevicesAndWrappersTab.Content = Scrollable(devicesAndWrappers);
        DeviceManagerTab.Content = controlDeviceManager;
        RemapDevicesTab.Content = Scrollable(deviceMapping);
        PluginsTab.Content = plugins;
        AdvancedTab.Content = Scrollable(advancedSettings);

        UpdateUpstreamStatus();
        UpstreamWatch.Checked += UpstreamWatchOnChecked;
        Unloaded += (_, _) => UpstreamWatch.Checked -= UpstreamWatchOnChecked;
        Loaded += (_, _) =>
        {
            UpstreamWatch.Checked -= UpstreamWatchOnChecked;
            UpstreamWatch.Checked += UpstreamWatchOnChecked;
            UpdateUpstreamStatus();
        };
    }

    private void UpstreamWatchOnChecked(object? sender, EventArgs e) => Dispatcher.Invoke(UpdateUpstreamStatus);

    private void UpdateUpstreamStatus()
    {
        var baseText = $"This build is based on official Aurora v{UpstreamWatch.BaseVersion}. ";
        if (UpstreamWatch.LatestTag == null)
        {
            UpstreamStatusText.Text = baseText + "Not checked yet this session.";
            return;
        }

        var when = UpstreamWatch.LastChecked?.ToString("g") ?? "";
        UpstreamStatusText.Text = UpstreamWatch.NewerAvailable
            ? baseText + $"{UpstreamWatch.LatestTag} is out (checked {when}). Ask Claude to check what's worth merging into Aurora-Personal."
            : baseText + $"That's still the latest (checked {when}).";
    }

    private async void UpstreamCheck_Click(object? sender, RoutedEventArgs e)
    {
        UpstreamStatusText.Text = "Checking…";
        if (!await UpstreamWatch.CheckNow(notify: false))
            UpstreamStatusText.Text = "Couldn't reach GitHub. Try again later.";
    }

    private void UpstreamOpen_Click(object? sender, RoutedEventArgs e)
    {
        Process.Start("explorer", UpstreamWatch.ReleasesPage);
    }

    private static ScrollViewer Scrollable(UIElement content) => new()
    {
        Content = content,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    private void Hyperlink_RequestNavigate(object? sender, RequestNavigateEventArgs e)
    {
        Process.Start("explorer", e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void btnShowLogsFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button)
            Process.Start("explorer", Path.Combine(Global.LogsDirectory));
    }

    private void btnShowBitmapWindow_Click(object? sender, RoutedEventArgs e) => Window_BitmapView.Open();

    private void btnShowGSILog_Click(object? sender, RoutedEventArgs e) => Window_GSIHttpDebug.Open(_httpListener);

    private void btnDumpSensors_Click(object? sender, RoutedEventArgs e)
    {
        MessageBox.Show(HardwareMonitor.TryDump()
            ? "Successfully wrote sensor info to logs folder"
            : "Error dumping file. Consult log for details.");
    }
}