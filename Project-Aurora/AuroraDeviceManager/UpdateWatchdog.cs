using AuroraDeviceManager.Devices;
using Microsoft.Win32;

namespace AuroraDeviceManager;

/// <summary>
/// Personal build: detects a keyboard that is connected but not receiving updates, the state
/// Settings -> Devices shows as "0(0) ms" (healthy is roughly "60(0) ms": time since the last update).
/// Seen on 2026-10-22 after an unlock; restarting only the device process did not fix it, a full
/// Aurora restart did. So after 10 seconds without an update the watchdog asks Aurora to restart
/// fully, at most once per cooldown period so a deeper problem cannot cause a restart loop.
/// Diagnostic build: also logs the DiagCounters every 5s for the first 30s of each connection.
/// </summary>
public sealed class UpdateWatchdog : IDisposable
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StallAfter = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DiagnosticsFor = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan HealthReportAfter = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RestartCooldown = TimeSpan.FromMinutes(15);
    private static readonly string StampFile = Path.Combine(Global.AppDataDirectory, "watchdog-last-restart.txt");

    private readonly DeviceManager _deviceManager;
    private readonly Timer _timer;
    private readonly object _checkLock = new();

    // Per device name: the connection (InitializedAtTicks) already reported / already handled.
    private readonly Dictionary<string, long> _healthReported = new();
    private readonly Dictionary<string, long> _stallHandled = new();

    private volatile bool _locked;
    private long _unlockedAtTicks;

    private long _diagConnectedAt;
    private DiagCounters.Snapshot _diagPrevious;

    public UpdateWatchdog(DeviceManager deviceManager)
    {
        _deviceManager = deviceManager;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        _timer = new Timer(_ => Check(), null, CheckEvery, CheckEvery);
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
                Volatile.Write(ref _unlockedAtTicks, Environment.TickCount64);
                _locked = false;
                break;
        }
    }

    private void Check()
    {
        if (!Monitor.TryEnter(_checkLock))
        {
            return;
        }

        try
        {
            if (_locked)
            {
                return;
            }

            var now = Environment.TickCount64;
            foreach (var device in _deviceManager.ConnectedDevices.ToList())
            {
                var connectedAt = device.InitializedAtTicks;
                if (connectedAt == 0)
                {
                    continue;
                }

                LogDiagnostics(device, connectedAt, now);

                if (now - connectedAt >= HealthReportAfter.TotalMilliseconds &&
                    _healthReported.GetValueOrDefault(device.DeviceName) != connectedAt)
                {
                    _healthReported[device.DeviceName] = connectedAt;
                    Global.Logger.Information("[Update check] {Device}: {Updates} updates reached the keyboard in the first {Seconds:0}s after connecting",
                        device.DeviceName, device.SuccessfulUpdates, HealthReportAfter.TotalSeconds);
                }

                var lastActivity = Math.Max(Math.Max(connectedAt, device.LastSuccessfulUpdateTicks), Volatile.Read(ref _unlockedAtTicks));
                var silentFor = TimeSpan.FromMilliseconds(now - lastActivity);
                if (silentFor < StallAfter || _stallHandled.GetValueOrDefault(device.DeviceName) == connectedAt)
                {
                    continue;
                }

                _stallHandled[device.DeviceName] = connectedAt;
                Global.Logger.Warning("[Update check] {Device} is connected but no update has reached it for {Seconds:0}s (0 ms): lighting is stuck",
                    device.DeviceName, silentFor.TotalSeconds);
                Global.Logger.Warning("[Diag] At stall, since this process started: {Counters}; worker {Worker}",
                    DiagCounters.Take().ToString(), DiagCounters.WorkerInProgress());
                RequestRestart();
                return;
            }
        }
        catch (Exception e)
        {
            Global.Logger.Error(e, "[Update check] Watchdog check failed");
        }
        finally
        {
            Monitor.Exit(_checkLock);
        }
    }

    private void LogDiagnostics(DefaultDevice device, long connectedAt, long now)
    {
        if (_diagConnectedAt != connectedAt)
        {
            // New connection: counters are cumulative since this process started, which is ~1s before connecting.
            _diagConnectedAt = connectedAt;
            _diagPrevious = default;
            var unlockedAt = Volatile.Read(ref _unlockedAtTicks);
            Global.Logger.Information("[Diag] {Device} connected {Seconds:0.0}s ago; {Unlock}",
                device.DeviceName, (now - connectedAt) / 1000.0,
                unlockedAt == 0 ? "no unlock seen by this process" : $"Windows unlocked {(now - unlockedAt) / 1000.0:0.0}s ago");
        }

        if (now - connectedAt > DiagnosticsFor.TotalMilliseconds + CheckEvery.TotalMilliseconds)
        {
            return;
        }

        var current = DiagCounters.Take();
        Global.Logger.Information("[Diag] {Seconds:0}s after connecting, since last line: {Counters}; worker {Worker}",
            (now - connectedAt) / 1000.0, current.Minus(_diagPrevious).ToString(), DiagCounters.WorkerInProgress());
        _diagPrevious = current;
    }

    private void RequestRestart()
    {
        if (RestartedRecently(out var ago))
        {
            Global.Logger.Warning("[Update check] Not restarting Aurora: the watchdog already did {Minutes:0} min ago. Restart Aurora from the tray icon",
                ago.TotalMinutes);
            return;
        }

        WriteStamp();
        Global.Logger.Warning("[Update check] Asking Aurora to restart fully");
        _ = Task.Run(async () =>
        {
            try
            {
                await _deviceManager.RequestAuroraRestart();
            }
            catch (Exception e)
            {
                Global.Logger.Error(e, "[Update check] Could not reach Aurora to request a restart");
            }
        });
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
            Global.Logger.Error(e, "[Update check] Could not record the restart time");
        }
    }

    public void Dispose()
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _timer.Dispose();
    }
}
