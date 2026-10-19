using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AuroraRgb.EffectsEngine;
using AuroraRgb.Profiles.Dota_2;
using AuroraRgb.Profiles.Generic_Application;
using AuroraRgb.Utils;
using Application = AuroraRgb.Profiles.Application;
using EventArgs = System.EventArgs;

namespace AuroraRgb;

public class ProfileEventArgs(Application application) : EventArgs
{
    public Application Application { get; } = application;
}

/// <summary>
/// One row of the profiles sidebar.
/// </summary>
public sealed partial class Control_ProfileImage : IDisposable, IAsyncDisposable
{
    private static readonly Brush HoverBrush = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
    private static readonly Brush SelectedBrush = new SolidColorBrush(Color.FromArgb(0x3A, 0xFF, 0xFF, 0xFF));
    private static readonly Brush ActiveBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0xD6, 0x8C));
    private static readonly Brush OverlayBrush = new SolidColorBrush(Color.FromRgb(0x5B, 0x8D, 0xEF));

    private readonly Control_ProfilesStack? _profilesStack;
    private readonly bool _isGenericApplication;
    private readonly LightingStateManager? _lightingStateManager;
    private readonly string _baseToolTip = "";
    private bool _isSelected;
    private bool _isHovered;
    private bool _editMode;

    public event EventHandler<ProfileEventArgs>? ProfileSelected;
    public event EventHandler<ProfileEventArgs>? ProfileRemoved;
    public event EventHandler? CheckedChanged;

    /// <summary>False for rows that edit mode must not touch (Desktop).</summary>
    public bool Selectable { get; set; } = true;

    public bool IsChecked => SelectBox.IsChecked == true;

    public void SetChecked(bool value)
    {
        if (!_editMode || !Selectable) return;
        SelectBox.IsChecked = value;
        CheckedChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetEditMode(bool editMode)
    {
        _editMode = editMode;
        SelectBox.IsChecked = false;
        SelectBox.Visibility = editMode && Selectable ? Visibility.Visible : Visibility.Collapsed;
        if (editMode) RemoveButton.Visibility = Visibility.Collapsed;
    }

    public Application Application { get; }

    /// <summary>Design-time constructor.</summary>
    public Control_ProfileImage()
    {
        Application = new Dota2();
        DataContext = this;
        InitializeComponent();
        RemoveButton.Visibility = Visibility.Visible;
    }

    public Control_ProfileImage(Application application, Control_ProfilesStack profilesStack, LightingStateManager lightingStateManager)
    {
        _lightingStateManager = lightingStateManager;
        _profilesStack = profilesStack;
        Application = application;

        DataContext = this;

        InitializeComponent();

        NameText.Text = ProfileDisplayNames.Get(application);
        _isGenericApplication = application is GenericApplication;
        var appHidden = application.Settings?.Hidden ?? false;
        var profileDisabled = !application.Settings?.IsEnabled ?? false;
        var overlayEnabled = application.Settings?.IsOverlayEnabled ?? true;

        RowBorder.Opacity = appHidden ? 0.5 : 1;
        _baseToolTip = NameText.Text + (appHidden ? " (hidden)" : "") + "\nRight-click for options";

        if (profileDisabled)
        {
            IsDisabledButton.Visibility = Visibility.Visible;
            IsDisabledButton.ToolTip = overlayEnabled
                ? "Profile is turned off. Its global layers still run.\nRight-click to change"
                : "Profile is completely turned off\nRight-click to change";
        }
        else
        {
            IsDisabledButton.Visibility = Visibility.Collapsed;
        }

        ToolTip = _baseToolTip;
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            _isSelected = value;
            UpdateBackground();
        }
    }

    /// <summary>Icons only (compact sidebar) or icon plus name.</summary>
    public void SetCompact(bool compact)
    {
        NameText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateBackground()
    {
        RowBorder.Background = _isSelected ? SelectedBrush : _isHovered ? HoverBrush : Brushes.Transparent;
    }

    private void Row_MouseLeftButtonDown(object? sender, MouseButtonEventArgs e)
    {
        if (_editMode)
        {
            SetChecked(!IsChecked);
            return;
        }
        ProfileSelected?.Invoke(this, new ProfileEventArgs(Application));
    }

    private void Control_ProfileImage_OnMouseEnter(object sender, MouseEventArgs e)
    {
        _isHovered = true;
        UpdateBackground();
        if (_isGenericApplication && !_editMode && NameText.Visibility == Visibility.Visible)
        {
            RemoveButton.Visibility = Visibility.Visible;
        }
    }

    private void Control_ProfileImage_OnMouseLeave(object sender, MouseEventArgs e)
    {
        _isHovered = false;
        UpdateBackground();
        RemoveButton.Visibility = Visibility.Collapsed;
    }

    private void RemoveButton_OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ProfileRemoved?.Invoke(this, new ProfileEventArgs(Application));
    }

    public void Dispose()
    {
        Image.Source = null;
        if (_profilesStack != null)
            _profilesStack.FocusedAppChanged -= OnFocusedAppChanged;
    }

    public async ValueTask DisposeAsync()
    {
        await Application.DisposeAsync();
    }

    private bool AppIsActive => _lightingStateManager?.ApplicationManager.GetCurrentProfile() == Application;
    private bool OverlayIsEnabled => _lightingStateManager?.ApplicationManager.OverlayActiveProfiles.Contains(Application.Config.ID) ?? false;

    private void Control_ProfileImage_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_profilesStack == null || _lightingStateManager == null) return;
        _profilesStack.FocusedAppChanged += OnFocusedAppChanged;
        _lightingStateManager.ApplicationManager.OverlayProfilesChanged += ApplicationManagerOnOverlayProfilesChanged;
        UpdateIndicator();
    }

    private void Control_ProfileImage_OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_profilesStack == null || _lightingStateManager == null) return;
        _profilesStack.FocusedAppChanged -= OnFocusedAppChanged;
        _lightingStateManager.ApplicationManager.OverlayProfilesChanged -= ApplicationManagerOnOverlayProfilesChanged;
    }

    private void OnFocusedAppChanged(object? sender, FocusedAppChangedEventArgs e)
    {
        UpdateIndicator();
    }

    private void ApplicationManagerOnOverlayProfilesChanged(object? sender, EventArgs e)
    {
        UpdateIndicator();
    }

    /// <summary>
    /// Refreshes the coloured bar that shows which profile is lighting the keyboard.
    /// Called on changes and by the sidebar's refresh timer, so it follows games starting and closing.
    /// </summary>
    public void UpdateIndicator()
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (AppIsActive)
            {
                FocusIndicator.Background = ActiveBrush;
                ToolTip = _baseToolTip + "\n\nLighting your keyboard right now";
            }
            else if (OverlayIsEnabled)
            {
                FocusIndicator.Background = OverlayBrush;
                ToolTip = _baseToolTip + "\n\nIts global layers are running";
            }
            else
            {
                FocusIndicator.Background = Brushes.Transparent;
                ToolTip = _baseToolTip;
            }
        }, DispatcherPriority.DataBind);
    }
}
