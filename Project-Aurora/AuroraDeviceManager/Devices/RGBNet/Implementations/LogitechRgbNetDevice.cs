using AuroraDeviceManager.Utils;
using Microsoft.Win32;
using RGB.NET.Core;
using RGB.NET.Devices.Logitech;

namespace AuroraDeviceManager.Devices.RGBNet.Implementations;

public sealed class LogitechRgbNetDevice() : RgbNetDevice(true)
{
    private bool _sdkDetectedOff;
    // Set when we shut the keyboard down because the session was locked,
    // so unlocking knows it should bring it back.
    private bool _shutdownForLock;

    protected override IRGBDeviceProvider Provider => LogitechDeviceProvider.Instance;

    public override string DeviceName => "Logitech (RGB.NET)";

    protected override async Task ConfigureProvider(CancellationToken cancellationToken)
    {
        await base.ConfigureProvider(cancellationToken);
        
        // normalise dll path
        var relativeDllPath = "x64/LogitechLedEnginesWrapper.dll";
        var absoluteDllPath = Path.GetFullPath(relativeDllPath);
        LogitechDeviceProvider.PossibleX64NativePaths.Clear();
        LogitechDeviceProvider.PossibleX64NativePaths.Add(absoluteDllPath);

        var isSdkRunning = ProcessUtils.IsProcessRunning("lghub_agent") || ProcessUtils.IsProcessRunning("lcore");
        if (!isSdkRunning)
        {
            _sdkDetectedOff = true;
            throw new DeviceProviderException(new ApplicationException("LGS or GHUB need to be running!"), false);
        }

        if (_sdkDetectedOff)
        {
            await Task.Delay(5000, cancellationToken);
        }

        _sdkDetectedOff = false;
    }

    protected override void OnInitialized()
    {
        // Remove first so re-initializing after an unlock never subscribes twice.
        SystemEvents.SessionSwitch -= SystemEventsOnSessionSwitch;
        SystemEvents.SessionSwitch += SystemEventsOnSessionSwitch;
    }

    protected override bool OnShutdown()
    {
        SystemEvents.SessionSwitch -= SystemEventsOnSessionSwitch;

        return true;
    }

    #region Event handlers

    private async void SystemEventsOnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        try
        {
            switch (e.Reason)
            {
                case SessionSwitchReason.SessionLock:
                case SessionSwitchReason.SessionLogoff:
                    if (!IsInitialized)
                        return;
                    _shutdownForLock = true;
                    await Shutdown();
                    // OnShutdown unsubscribed us; keep listening so we see the unlock.
                    SystemEvents.SessionSwitch -= SystemEventsOnSessionSwitch;
                    SystemEvents.SessionSwitch += SystemEventsOnSessionSwitch;
                    break;
                case SessionSwitchReason.SessionLogon:
                case SessionSwitchReason.SessionUnlock:
                    // Upstream bug: this used to return early when !IsInitialized,
                    // which is always the case after the lock shutdown above,
                    // so the keyboard never came back after unlocking.
                    if (!_shutdownForLock || IsInitialized)
                        return;
                    _shutdownForLock = false;
                    await Task.Delay(TimeSpan.FromSeconds(4));
                    Global.Logger.Information("Session unlocked, reconnecting {DeviceName}", DeviceName);
                    var reconnected = await Initialize();
                    // Note: reconnecting inside the same process is unreliable with Logitech's SDK (it was
                    // unloaded on lock). Aurora's "restart devices after unlocking" option restarts this whole
                    // process a few seconds later, which is what reliably brings the lighting back.
                    Global.Logger.Information("{DeviceName} reconnect after unlock {Result}", DeviceName,
                        reconnected ? "reported success" : "failed");
                    break;
            }
        }
        catch (Exception exception)
        {
            Global.Logger.Error(exception, "{DeviceName} failed to handle session change {Reason}", DeviceName, e.Reason);
        }
    }

    #endregion
}