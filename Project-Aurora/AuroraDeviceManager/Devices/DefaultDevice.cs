using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using Common;
using Common.Devices;

namespace AuroraDeviceManager.Devices;

public abstract class DefaultDevice : IDevice, IDisposable
{
    protected readonly Stopwatch Watch = Stopwatch.StartNew();

    private readonly Stopwatch _updateWatch = Stopwatch.StartNew();
    private long _lastUpdateTime;
    private long _updateTime;

    public abstract string DeviceName { get; }

    protected virtual string DeviceInfo => "";

    public virtual string DeviceDetails => DeviceInfo;

    public string DeviceUpdatePerformance => IsInitialized
        ? _lastUpdateTime + "(" + _updateTime + ")" + " ms"
        : "";

    public virtual bool IsDoingWork { get; protected set; }

    public virtual bool IsInitialized { get; protected set; }

    // Personal build: used by UpdateWatchdog to spot a connected device that receives no updates (0 ms).
    public long InitializedAtTicks { get; private set; }
    public long LastSuccessfulUpdateTicks { get; private set; }
    private int _successfulUpdates;
    public int SuccessfulUpdates => Volatile.Read(ref _successfulUpdates);

    private CancellationTokenSource _cancelSource = new();

    public async Task<bool> Initialize() {
        if (IsInitialized || IsDoingWork)
        {
            Global.Logger.Warning("Device already initialized or initializing");
            return IsInitialized;
        }
        IsDoingWork = true;
        await RecreateCancelToken();
        try
        {
            IsInitialized = await DoInitialize(_cancelSource.Token);
            if (IsInitialized)
            {
                InitializedAtTicks = Environment.TickCount64;
                Interlocked.Exchange(ref _successfulUpdates, 0);
            }
        }
        finally
        {
            IsDoingWork = false;
        }

        return IsInitialized;
    }

    private async Task RecreateCancelToken()
    {
        await _cancelSource.CancelAsync();
        _cancelSource.Dispose();
        _cancelSource = new CancellationTokenSource();
    }

    public async Task ShutdownDevice()
    {
        try
        {
            IsDoingWork = true;
            await RecreateCancelToken();
            if (IsInitialized)
            {
                await Shutdown();
            }
        }
        finally
        {
            IsDoingWork = false;
        }
    }

    protected abstract Task Shutdown();

    public virtual async Task Reset()
    {
        await Shutdown()
            .ContinueWith(_ => Initialize())
            .ConfigureAwait(false);
    }

    public Task<bool> UpdateDevice(DeviceColorComposition colorComposition, DoWorkEventArgs e, bool forced = false)
    {
        if (IsDoingWork)
        {
            Interlocked.Increment(ref DiagCounters.DeviceSkippedBusy);
            return Task.FromResult(false);
        }
        _updateWatch.Restart();
        var updateResult = UpdateDevice(colorComposition.KeyColors, e, forced);

        if (!updateResult.Result)
        {
            Interlocked.Increment(ref DiagCounters.DeviceNotSent);
            return Task.FromResult(false);
        }
        Interlocked.Increment(ref DiagCounters.DeviceSent);
        _lastUpdateTime = Watch.ElapsedMilliseconds;
        _updateTime = _updateWatch.ElapsedMilliseconds;
        LastSuccessfulUpdateTicks = Environment.TickCount64;
        Interlocked.Increment(ref _successfulUpdates);
        Watch.Restart();

        return Task.FromResult(true);
    }

    public virtual string? GetDevices()
    {
        return null;
    }

    protected abstract Task<bool> DoInitialize(CancellationToken cancellationToken);

    protected abstract Task<bool> UpdateDevice(Dictionary<DeviceKeys, SimpleColor> keyColors, DoWorkEventArgs e, bool forced = false);

    protected virtual void Dispose(bool disposing)
    {
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    #region Variables
    private VariableRegistry? _variableRegistry;

    public VariableRegistry RegisteredVariables
    {
        get
        {
            if (_variableRegistry is not null)
            {
                return _variableRegistry;
            }

            _variableRegistry = new VariableRegistry();
            RegisterVariables(_variableRegistry);
            return _variableRegistry;
        }
    }

    protected virtual void RegisterVariables(VariableRegistry variableRegistry) { }

    protected void LogInfo(string s) => Global.Logger.Information("[Device][{DeviceName}] {S}", DeviceName, s);

    protected void LogError(string s) => Global.Logger.Error("[Device][{DeviceName}] {S}", DeviceName, s);

    protected void LogError(string s, Exception e) => Global.Logger.Error(e, "[Device][{DeviceName}] {S}", DeviceName, s);
    #endregion
}