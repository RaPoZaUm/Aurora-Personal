using AuroraDeviceManager.Devices;
using Microsoft.Win32;

namespace AuroraDeviceManager;

/// <summary>
/// Personal build: detects the "keyboard connected but black" state.
/// Aurora sends a colour frame every few milliseconds, even when nothing changes,
/// so a connected keyboard that receives no frames for a while means the link between
/// Aurora and this process is stuck. Only a full Aurora restart has been seen to fix it,
/// so the watchdog asks Aurora for one, at most once per cooldown period.
/// </summary>
public sealed class ColourWatchdog : IDisposable
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StallAfter = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan HealthReportAfter = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RestartCooldown = TimeSpan.FromMinutes(15);
    private static readonly string StampFile = Path.Combine(Global.AppDataDirectory, "watchdog-last-restart.txt");

    private readonly DeviceManager _deviceManager;
    private readonly Timer _timer;

    private long _lastFrameTicks;
    private long _connectedSinceTicks;
    private int _framesSinceConnect;
    private bool _healthReported;
    private volatile bool _locked;
    private int _stallHandled;

    public ColourWatchdog(DeviceManager deviceManager)
    {
        _deviceManager = deviceManager;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        _timer = new Timer(_ => Check(), null, CheckEvery, CheckEvery);
    }

    public void FrameReceived()
    {
        Volatile.Write(ref _lastFrameTicks, Environment.TickCount64);
        Interlocked.Increment(ref _framesSinceConnect);
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.SessionLogoff:
                _locked = true;
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.SessionLogon:
                _locked = false;
                break;
        }
    }

    private void Check()
    {
        try
        {
            if (_locked || !_deviceManager.AnyDeviceInitialized)
            {
                // Start a fresh observation window the next time the keyboard is connected and unlocked.
                _connectedSinceTicks = 0;
                return;
            }

            var now = Environment.TickCount64;
            if (_connectedSinceTicks == 0)
            {
                _connectedSinceTicks = now;
                Interlocked.Exchange(ref _framesSinceConnect, 0);
                _healthReported = false;
                Interlocked.Exchange(ref _stallHandled, 0);
                return;
            }

            var connectedFor = TimeSpan.FromMilliseconds(now - _connectedSinceTicks);
            if (!_healthReported && connectedFor >= HealthReportAfter)
            {
                _healthReported = true;
                Global.Logger.Information(
                    "[Colour check] {Frames} colour frames received from Aurora in the first {Seconds:0}s after connecting",
                    Volatile.Read(ref _framesSinceConnect), connectedFor.TotalSeconds);
            }

            var lastActivity = Math.Max(Volatile.Read(ref _lastFrameTicks), _connectedSinceTicks);
            var silentFor = TimeSpan.FromMilliseconds(now - lastActivity);
            if (silentFor < StallAfter)
            {
                Interlocked.Exchange(ref _stallHandled, 0);
                return;
            }

            if (Interlocked.Exchange(ref _stallHandled, 1) == 1)
            {
                return; // already handled this stall
            }

            Global.Logger.Warning(
                "[Colour check] No colour frames from Aurora for {Seconds:0}s while the keyboard is connected: lighting is stuck",
                silentFor.TotalSeconds);

            if (RestartedRecently(out var ago))
            {
                Global.Logger.Warning(
                    "[Colour check] Not restarting Aurora: the watchdog already did {Minutes:0} min ago. Restart Aurora from the tray icon",
                    ago.TotalMinutes);
                return;
            }

            WriteStamp();
            Global.Logger.Warning("[Colour check] Asking Aurora to restart fully");
            _ = Task.Run(async () =>
            {
                try
                {
                    await _deviceManager.RequestAuroraRestart();
                }
                catch (Exception e)
                {
                    Global.Logger.Error(e, "[Colour check] Could not reach Aurora to request a restart");
                }
            });
        }
        catch (Exception e)
        {
            Global.Logger.Error(e, "[Colour check] Watchdog check failed");
        }
    }

    private static bool RestartedRecently(out TimeSpan ago)
    {
        ago = TimeSpan.Zero;
        try
        {
            if (!File.Exists(StampFile) ||
                !DateTime.TryParse(File.ReadAllText(StampFile), null, System.Globalization.DateTimeStyles.RoundtripKind, out var last))
            {
                return false;
            }

            ago = DateTime.UtcNow - last;
            return ago >= TimeSpan.Zero && ago < RestartCooldown;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void WriteStamp()
    {
        try
        {
            File.WriteAllText(StampFile, DateTime.UtcNow.ToString("O"));
        }
        catch (Exception e)
        {
            Global.Logger.Error(e, "[Colour check] Could not record the restart time");
        }
    }

    public void Dispose()
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _timer.Dispose();
    }
}
