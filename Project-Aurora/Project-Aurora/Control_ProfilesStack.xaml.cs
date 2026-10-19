using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AuroraRgb.EffectsEngine;
using AuroraRgb.Modules.GameStateListen;
using AuroraRgb.Profiles.Generic_Application;
using AuroraRgb.Settings;
using AuroraRgb.Settings.Controls;
using Application = AuroraRgb.Profiles.Application;
using Image = System.Windows.Controls.Image;
using Path = System.IO.Path;

namespace AuroraRgb;

public class FocusedAppChangedEventArgs(Application application, BitmapSource imageBitmap) : EventArgs
{
    public Application Application => application;
    public BitmapSource ImageBitmap => imageBitmap;
}

public partial class Control_ProfilesStack
{
    public event EventHandler<FocusedAppChangedEventArgs>? FocusedAppChanged;
    public event EventHandler? SettingsSelected;

    private readonly Task<AuroraHttpListener?> _httpListener;
    private readonly Task<LightingStateManager> _lightingStateManager;

    private bool _showHidden;

    private readonly BitmapImage _visible = new(new Uri(@"Resources/Visible.png", UriKind.Relative));
    private readonly BitmapImage _notVisible = new(new Uri(@"Resources/Not Visible.png", UriKind.Relative));

    private CancellationTokenSource _generateStackCancelSource = new();

    // Sidebar sections. Profiles not pinned and not an app/integration go under "Other games".
    private static readonly HashSet<string> AppProfileIds =
    [
        "desktop", "games", "chroma", "logitech", "icue", "discord", "ObsStudio"
    ];

    // Bundled profiles for games that are installed on this PC. Used once, to seed the pinned list.
    private static readonly string[] DefaultPinnedIds = ["dota2", "Dishonored"];

    private bool _otherExpanded;
    private Application? _selectedApplication;
    private readonly DispatcherTimer _activeRefreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public bool ShowHidden
    {
        get => _showHidden;
        set
        {
            _showHidden = value;
            ShowHiddenChanged(value);
        }
    }

    public Control_ProfilesStack(Task<AuroraHttpListener?> httpListener, Task<LightingStateManager> lightingStateManager)
    {
        _httpListener = httpListener;
        _lightingStateManager = lightingStateManager;
        InitializeComponent();

        ApplyCompact(Global.Configuration.ProfileSidebarCompact);
        _activeRefreshTimer.Tick += (_, _) =>
        {
            foreach (var row in AllRows())
                row.UpdateIndicator();
        };
    }

    private IEnumerable<Control_ProfileImage> AllRows() =>
        PinnedPanel.Children.OfType<Control_ProfileImage>()
            .Concat(AppsPanel.Children.OfType<Control_ProfileImage>())
            .Concat(OtherPanel.Children.OfType<Control_ProfileImage>());

    private StackPanel SectionFor(Application application)
    {
        var id = application.Config.ID;
        if (Global.Configuration.PinnedProfiles?.Contains(id) ?? false) return PinnedPanel;
        return AppProfileIds.Contains(id) ? AppsPanel : OtherPanel;
    }

    private void EnsurePinnedSeeded(LightingStateManager lightingStateManager)
    {
        if (Global.Configuration.PinnedProfiles != null) return;

        var events = lightingStateManager.ApplicationManager.Events;
        var pinned = events.Values
            .OfType<GenericApplication>()
            .Select(app => app.Config.ID)
            .Concat(DefaultPinnedIds.Where(events.ContainsKey))
            .Distinct()
            .ToList();
        Global.Configuration.PinnedProfiles = pinned;
        _ = ConfigManager.SaveAsync(Global.Configuration);
    }

    /// <summary>
    /// Shows or hides rows and section headers for the search text, hidden-profile toggle and the
    /// collapsed "Other games" group.
    /// </summary>
    private void ApplyFilter()
    {
        var query = SearchBox.Text.Trim();
        var searching = query.Length > 0;
        SearchPlaceholder.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;

        var anyVisible = false;
        foreach (var row in AllRows())
        {
            var hidden = row.Application.Settings?.Hidden ?? false;
            var matches = !searching ||
                          row.Application.Config.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                          row.Application.Config.ID.Contains(query, StringComparison.OrdinalIgnoreCase);
            var visible = (!hidden || ShowHidden) && matches;
            row.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            anyVisible |= visible;
        }

        static bool HasVisible(Panel panel) =>
            panel.Children.OfType<UIElement>().Any(c => c.Visibility == Visibility.Visible);

        PinnedHeader.Visibility = HasVisible(PinnedPanel) ? Visibility.Visible : Visibility.Collapsed;
        AppsHeader.Visibility = HasVisible(AppsPanel) ? Visibility.Visible : Visibility.Collapsed;

        var otherCount = OtherPanel.Children.OfType<UIElement>().Count(c => c.Visibility == Visibility.Visible);
        var otherOpen = _otherExpanded || searching;
        OtherPanel.Visibility = otherOpen ? Visibility.Visible : Visibility.Collapsed;
        OtherHeader.Visibility = otherCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        var arrow = otherOpen ? "▾" : "▸";
        OtherHeaderText.Text = Global.Configuration.ProfileSidebarCompact ? arrow : $"{arrow} OTHER GAMES ({otherCount})";

        NoResultsText.Visibility = searching && !anyVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyCompact(bool compact)
    {
        RootGrid.Width = compact ? 56 : 230;
        SearchArea.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactToggleGlyph.Text = compact ? "»" : "«";
        CompactToggle.ToolTip = compact ? "Expand the sidebar" : "Collapse the sidebar";
        DockPanel.SetDock(CompactToggle, compact ? Dock.Top : Dock.Right);
        CompactToggle.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;

        // Compact mode: section titles become thin spacers between the icon groups.
        PinnedHeader.Text = compact ? "" : "PINNED";
        AppsHeader.Text = compact ? "" : "APPS & INTEGRATIONS";
        foreach (var row in AllRows())
            row.SetCompact(compact);

        if (compact && SearchBox.Text.Length > 0)
            SearchBox.Text = "";
        ApplyFilter();
    }

    private void CompactToggle_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var compact = !Global.Configuration.ProfileSidebarCompact;
        Global.Configuration.ProfileSidebarCompact = compact;
        ApplyCompact(compact);
        _ = ConfigManager.SaveAsync(Global.Configuration);
    }

    private void SearchBox_OnTextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void SearchBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        SearchBox.Text = "";
        e.Handled = true;
    }

    private void OtherHeader_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _otherExpanded = !_otherExpanded;
        ApplyFilter();
    }

    private async void PinMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
        if (CmenuProfiles.DataContext is not Application application) return;

        var pinned = Global.Configuration.PinnedProfiles ??= [];
        var id = application.Config.ID;
        if (PinMenuItem.IsChecked)
        {
            if (!pinned.Contains(id)) pinned.Add(id);
        }
        else
        {
            pinned.Remove(id);
        }

        await ConfigManager.SaveAsync(Global.Configuration);
    }

    private void DesktopControl_MouseLeftButtonDown(object? sender, MouseButtonEventArgs e)
    {
        SettingsSelected?.Invoke(this, EventArgs.Empty);
    }

    public async Task GenerateProfileStack()
    {
        var lightingStateManager = await _lightingStateManager;
        await GenerateProfileStack(lightingStateManager.CurrentEvent.Config.ID);
    }

    private async Task GenerateProfileStack(string focusedKey)
    {
        var oldCancelSource = _generateStackCancelSource;
        await oldCancelSource.CancelAsync();

        var newCancelSource = new CancellationTokenSource();
        var cancellationToken = newCancelSource.Token;
        _generateStackCancelSource = newCancelSource;
        
        PinnedPanel.Children.Clear();
        AppsPanel.Children.Clear();
        OtherPanel.Children.Clear();

        var focusedSetTaskCompletion = new TaskCompletionSource();

        var lightingStateManager = await _lightingStateManager;
        EnsurePinnedSeeded(lightingStateManager);
        var profileLoadTasks = Global.Configuration.ProfileOrder
            .Where(profileName => lightingStateManager.ApplicationManager.Events.ContainsKey(profileName))
            .Select(profileName => lightingStateManager.ApplicationManager.Events[profileName])
            .OrderBy(item => item.Settings is { Hidden: false } ? 0 : 1)
            .Select(application => InsertApplicationImage(focusedKey, application, focusedSetTaskCompletion, cancellationToken))
            .Select(x => x.Task);

        var allCompleted = Task.WhenAll(profileLoadTasks);
        await Task.WhenAny(allCompleted, focusedSetTaskCompletion.Task);

        oldCancelSource.Dispose();
    }

    private DispatcherOperation InsertApplicationImage(string focusedKey, Application application,
        TaskCompletionSource focusedSetTaskCompletion, CancellationToken cancellationToken)
    {
        return Dispatcher.BeginInvoke(async () =>
        {
            var lightingStateManager = await _lightingStateManager;
            var profileImage = CreateApplication(focusedKey, application, lightingStateManager);
            profileImage.SetCompact(Global.Configuration.ProfileSidebarCompact);
            profileImage.IsSelected = _selectedApplication != null
                ? _selectedApplication == application
                : application.Config.ID.Equals(focusedKey);

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            SectionFor(application).Children.Add(profileImage);
            ApplyFilter();

            if (!application.Config.ID.Equals(focusedKey)) return;

            _ = Dispatcher.BeginInvoke(() =>
            {
                FocusedAppChanged?.Invoke(this, new FocusedAppChangedEventArgs(application, (BitmapSource)application.Icon));

                focusedSetTaskCompletion.TrySetResult();
            }, DispatcherPriority.Normal);
        }, DispatcherPriority.Loaded);
    }

    private Control_ProfileImage CreateApplication(string focusedKey, Application application, LightingStateManager lightingStateManager)
    {
        var ctrl = new Control_ProfileImage(application, this, lightingStateManager);
        ctrl.ProfileRemoved += (_, e) =>
        {
            Task.Run(async () => await RemoveApplication(e.Application)).Wait();
        };
        ctrl.ProfileSelected += (_, e) => FocusApplication(e.Application);
        ctrl.MouseDown += ProfileImage_MouseDown;

        if (!application.Config.ID.Equals(focusedKey)) return ctrl;

        FocusedAppChanged?.Invoke(this, new FocusedAppChangedEventArgs(application, (BitmapSource)application.Icon));
        return ctrl;
    }

    private async Task RemoveApplication(Application application)
    {
        var name = application.Config.ID;

        var lightingStateManager = await _lightingStateManager;
        if (!lightingStateManager.ApplicationManager.Events.TryGetValue(name, out var value)) return;
        var applicationName = value.Config.ProcessNames[0];

        var cancelled = MessageBox.Show(
            $"Are you sure you want to delete profile for {applicationName}?", "Remove Profile",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes;
        if (cancelled) return;

        lightingStateManager.ApplicationManager.RemoveGenericProfile(name);

        Dispatcher.InvokeAsync(async () => await GenerateProfileStack());
    }

    private async void AddProfile_MouseDown(object? sender, MouseButtonEventArgs e)
    {
        var dialog = new Window_ProcessSelection { CheckCustomPathExists = true, ButtonLabel = "Add Profile", Title = "Add Profile" };
        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.ChosenExecutablePath))
            return; // do not need to check if dialog is already in excluded_programs since it is a Set and only contains unique items by definition

        var filename = Path.GetFileName(dialog.ChosenExecutablePath.ToLowerInvariant());

        var lightingStateManager = await _lightingStateManager;
        if (lightingStateManager.ApplicationManager.Events.ContainsKey(filename))
        {
            MessageBox.Show("Profile for this application already exists.");
            return;
        }

        var genAppPm = new GenericApplication(filename);
        await genAppPm.Initialize(CancellationToken.None);

        var ico = Icon.ExtractAssociatedIcon(dialog.ChosenExecutablePath.ToLowerInvariant());

        if (!Directory.Exists(genAppPm.GetProfileFolderPath()))
            Directory.CreateDirectory(genAppPm.GetProfileFolderPath());

        using (var iconAsbitmap = ico.ToBitmap())
        {
            iconAsbitmap.Save(Path.Combine(genAppPm.GetProfileFolderPath(), "icon.png"), ImageFormat.Png);
        }

        ico.Dispose();

        await lightingStateManager.ApplicationManager.RegisterEvent(genAppPm);
        await ConfigManager.SaveAsync(Global.Configuration);
        await GenerateProfileStack(filename);
    }

    private void HiddenProfile_MouseDown(object? sender, EventArgs e)
    {
        ShowHidden = !ShowHidden;
    }

    private void ShowHiddenChanged(bool showHidden)
    {
        ProfileHidden.Source = showHidden ? _visible : _notVisible;
        ApplyFilter();
    }

    private void mbtnHidden_Checked(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem btn)
        {
            return;
        }

        if (CmenuProfiles.PlacementTarget is not Control_ProfileImage img) return;
        img.Opacity = btn.IsChecked ? 0.5 : 1;

        if (!ShowHidden && btn.IsChecked)
            img.Visibility = Visibility.Collapsed;

        img.Application.SaveProfiles();
    }

    private void cmenuProfiles_ContextMenuOpening(object? sender, ContextMenuEventArgs e)
    {
        if (((ContextMenu)e.Source).PlacementTarget is not Image)
            e.Handled = true;
    }

    private void ContextMenu_Opened(object? sender, RoutedEventArgs e)
    {
        var context = (ContextMenu)e.OriginalSource;

        if (context.PlacementTarget is not Control_ProfileImage img)
            return;

        context.DataContext = img.Application;
        PinMenuItem.IsChecked = Global.Configuration.PinnedProfiles?.Contains(img.Application.Config.ID) ?? false;
    }

    private void cmbtnOpenBitmapWindow_Clicked(object? sender, RoutedEventArgs e) => Window_BitmapView.Open();
    private void cmbtnOpenHttpDebugWindow_Clicked(object? sender, RoutedEventArgs e) => Window_GSIHttpDebug.Open(_httpListener);

    private async void Control_ProfilesStack_OnLoaded(object sender, RoutedEventArgs e)
    {
        (await _lightingStateManager).ApplicationManager.EventAdded += LightingStateManagerOnEventAdded;
        _activeRefreshTimer.Start();
    }

    private async void Control_ProfilesStack_OnUnloaded(object sender, RoutedEventArgs e)
    {
        _activeRefreshTimer.Stop();
        (await _lightingStateManager).ApplicationManager.EventAdded -= LightingStateManagerOnEventAdded;
    }

    private void FocusApplication(Application application)
    {
        _selectedApplication = application;
        foreach (var row in AllRows())
            row.IsSelected = row.Application == application;
        FocusedAppChanged?.Invoke(this, new FocusedAppChangedEventArgs(application, (BitmapSource)application.Icon));
    }

    private void ProfileImage_MouseDown(object? sender, MouseButtonEventArgs? e)
    {
        if (sender is not Control_ProfileImage appControl) return;
        if (e.RightButton != MouseButtonState.Pressed) return;
        CmenuProfiles.PlacementTarget = appControl;
        CmenuProfiles.IsOpen = true;
    }

    private async void LightingStateManagerOnEventAdded(object? sender, EventArgs e)
    {
        await Dispatcher.BeginInvoke(() => GenerateProfileStack());
    }

    private async void CmenuProfiles_OnClosed(object sender, RoutedEventArgs e)
    {
        await Dispatcher.BeginInvoke(() => GenerateProfileStack());
    }
}