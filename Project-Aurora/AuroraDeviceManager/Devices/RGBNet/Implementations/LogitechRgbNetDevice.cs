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
                    // Personal build: no reconnect here. Re-initialising Logitech's SDK inside this same
                    // process is unreliable (logs from 2026-10-19), so Aurora restarts this whole device
                    // process a few seconds after unlocking instead ("Restart devices automatically after
                    // unlocking" in Settings > Devices). Reconnecting here as well made it connect twice.
                    if (_shutdownForLock)
                        Global.Logger.Information("Session unlocked; Aurora will restart the device process to reconnect {DeviceName}", DeviceName);
                    _shutdownForLock = false;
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