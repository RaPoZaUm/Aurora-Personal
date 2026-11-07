using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using AuroraRgb.Modules;
using AuroraRgb.Utils;
using Common;
using Common.Data;
using Common.Devices;

namespace AuroraRgb.Devices;

public sealed class DevicesUpdatedEventArgs(ImmutableList<DeviceContainer> deviceContainers) : EventArgs
{
    public ImmutableList<DeviceContainer> DeviceContainers { get; } = deviceContainers;
}

public sealed class DeviceManager : IDisposable
{
    private const string DeviceManagerProcess = "AuroraDeviceManager";

    private const string DeviceManagerFolder = @".\AuroraDeviceManager\";
    public const string DeviceManagerExe = "AuroraDeviceManager.exe";

    private bool _disposed;

    public event EventHandler<DevicesUpdatedEventArgs>? DevicesUpdated;

    public List<DeviceContainer> DeviceContainers { get; } = [];

    private readonly AuroraControlInterface _auroraControlInterface;
    private readonly MemorySharedArrayWrite<SimpleColor> _sharedDeviceColor;

    private int _dmStartCount;

    private readonly MemorySharedStruct<DeviceManagerInfo> _deviceManagerInfo;
    private Process? _process;
    private bool _detached;

    public DevicesPipe DevicesPipe { get; } = new();

    public DeviceManager(AuroraControlInterface auroraControlInterface)
    {
        _auroraControlInterface = auroraControlInterface;
        _sharedDeviceColor = new MemorySharedArrayWrite<SimpleColor>(Constants.DeviceLedMap, Constants.MaxKeyId);

        _deviceManagerInfo = new MemorySharedStruct<DeviceManagerInfo>(Constants.DeviceInformations);
        _deviceManagerInfo.Updated += OnDeviceManagerInfoOnUpdated;
    }

    public Task InitializeDevices()
    {
        _dmStartCount = 0;

        AttachOrCreateProcess();
        return Task.CompletedTask;
    }

    private void AttachOrCreateProcess()
    {
        // Personal build: ignore a device process that is exiting, so "Restart devices" doesn't attach to it.
        _process = Process.GetProcessesByName(DeviceManagerProcess).FirstOrDefault(p => !HasExited(p));
        if (_process != null)
        {
            UpdateDevices();
        }
        else
        {
            StartDmProcess();
        }
    }

    private void OnDeviceManagerInfoOnUpdated(object? o, EventArgs eventArgs)
    {
        UpdateDevices();
    }

    [MethodImpl(MethodImplOptions.Synchronized)]
    private void UpdateDevices()
    {
        var deviceManagerInfo = _deviceManagerInfo.ReadElement();
        var deviceNames = deviceManagerInfo.DeviceNames.Split(Constants.StringSplit);

        foreach (var deviceContainer in DeviceContainers)
        {
            deviceContainer.Dispose();
        }
        DeviceContainers.Clear();
        foreach (var deviceName in deviceNames)
        {
            // Personal build: a device whose shared memory is gone (its process was closing) used to crash
            // Aurora (seen when clicking Restart devices on 2026-11-07). Skip it; the device process
            // announces its devices again when it starts.
            try
            {
                var device = new MemorySharedDevice(deviceName);
                DeviceContainers.Add(new DeviceContainer(device, this));
            }
            catch (FileNotFoundException e)
            {
                Global.logger.Warning(e, "Skipping device {Device}: its shared memory doesn't exist (device process closing?)", deviceName);
            }
        }

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs(DeviceContainers.ToImmutableList()));
    }

    private void StartDmProcess()
    {
        var updaterProc = new ProcessStartInfo
        {
            FileName = Path.Combine(DeviceManagerFolder, DeviceManagerExe),
            WorkingDirectory = DeviceManagerFolder,
            ErrorDialog = true,
            RedirectStandardError = false,
            RedirectStandardOutput = false,
            RedirectStandardInput = false,
        };
        _process = Process.Start(updaterProc);
        StartDiagnostics("device process started");
        _process?.WaitForExitAsync().ContinueWith(DeviceManagerClosed);
    }

    private void DeviceManagerClosed(Task processTask)
    {
        if (processTask.IsFaulted)
        {
            Global.logger.Error(processTask.Exception, "Device Manager closed unexpectedly");
        }
        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs([]));

        if (_dmStartCount++ > 3)
        {
            Global.logger.Error("Device manager failed too much. Stopping initializing");
            _auroraControlInterface.ShowErrorNotification("Device Manager cannot be started. Check logs for more information");
            return;
        }

        if (_process != null)
        {
            AttachOrCreateProcess();
        }
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception)
        {
            return true; // can't inspect it: treat as gone
        }
    }

    public async Task ShutdownDevices()
    {
        if (_detached)
        {
            return;
        }
        _process ??= Process.GetProcessesByName(DeviceManagerProcess).FirstOrDefault();
        if (_process == null)
        {
            return;
        }

        var process = _process;
        _process = null;

        if (await IsDeviceManagerUp())
        {
            await DevicesPipe.Shutdown();
        }
        else
        {
            process.Kill();
        }

        using var processWaitTimeout = new CancellationTokenSource(1500);
        try
        {
            await process.WaitForExitAsync(processWaitTimeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill();
            // Personal build: Kill() doesn't wait. Wait for the process to be gone so a following
            // InitializeDevices starts a new one instead of attaching to the dying one.
            using var killWaitTimeout = new CancellationTokenSource(3000);
            try
            {
                await process.WaitForExitAsync(killWaitTimeout.Token);
            }
            catch (OperationCanceledException)
            {
                Global.logger.Warning("Device process {Pid} did not exit 3s after being killed", process.Id);
            }
        }

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs([]));
    }

    public async Task ResetDevices()
    {
        await ShutdownDevices();
        await InitializeDevices();
    }

    public void Detach()
    {
        _detached = true;
    }

    #region Personal build diagnostics

    private System.Threading.Timer? _diagTimer;
    private long _diagPrevWritten;
    private long _diagPrevSkipped;
    private long _diagUntilTicks;

    /// <summary>Logs how many colour frames Aurora hands to the device process, every 5s for 30s.</summary>
    public void StartDiagnostics(string reason)
    {
        try
        {
            _diagPrevWritten = Interlocked.Read(ref _sharedDeviceColor.WritesSignalled);
            _diagPrevSkipped = Interlocked.Read(ref _sharedDeviceColor.WritesSkipped);
            _diagUntilTicks = Environment.TickCount64 + 31_000;
            Global.logger.Information("[Diag] Aurora: counting colour frames for 30s ({Reason})", reason);
            _diagTimer?.Dispose();
            _diagTimer = new System.Threading.Timer(_ => DiagnosticsTick(), null, 5000, 5000);
        }
        catch (Exception e)
        {
            Global.logger.Error(e, "[Diag] Could not start diagnostics");
        }
    }

    private void DiagnosticsTick()
    {
        try
        {
            var written = Interlocked.Read(ref _sharedDeviceColor.WritesSignalled);
            var skipped = Interlocked.Read(ref _sharedDeviceColor.WritesSkipped);
            string processState;
            try
            {
                processState = _process is { HasExited: false } p ? $"running (pid {p.Id})" : "not running";
            }
            catch (Exception)
            {
                processState = "unknown";
            }

            Global.logger.Information(
                "[Diag] Aurora: last 5s wrote {Written} colour frames for the device process ({Skipped} skipped, shared memory closed); device process {State}",
                written - _diagPrevWritten, skipped - _diagPrevSkipped, processState);
            _diagPrevWritten = written;
            _diagPrevSkipped = skipped;

            if (Environment.TickCount64 >= _diagUntilTicks)
            {
                _diagTimer?.Dispose();
                _diagTimer = null;
            }
        }
        catch (Exception e)
        {
            Global.logger.Error(e, "[Diag] Diagnostics tick failed");
        }
    }

    #endregion

    public void UpdateDevices(DeviceKeyStore keyColors)
    {
        _sharedDeviceColor.WriteArray(keyColors.ColorArray);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _deviceManagerInfo.Dispose();
        _sharedDeviceColor.Dispose();
    }

    public async Task<bool> IsDeviceManagerUp()
    {
        var runningProcessMonitor = await ProcessesModule.RunningProcessMonitor;
        if (!runningProcessMonitor.IsProcessRunning(DeviceManagerExe.ToLowerInvariant()))
        {
            return false;
        }
        
        for (var i = 0; i < 5; i++)
        {
            var pipeOpen = await DevicesPipe.IsPipeOpen();
            if (pipeOpen)
            {
                return true;
            }
            await Task.Delay(200);
        }
        return false;
    }
}