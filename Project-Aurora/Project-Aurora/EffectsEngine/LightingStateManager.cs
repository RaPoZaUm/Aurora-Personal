using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using AuroraRgb.Devices;
using AuroraRgb.Modules.GameStateListen;
using AuroraRgb.Modules.ProcessMonitor;
using AuroraRgb.Profiles;
using AuroraRgb.Profiles.Desktop;
using AuroraRgb.Settings;
using AuroraRgb.Settings.Layers;
using AuroraRgb.Utils;
using Common.Utils;
using JetBrains.Annotations;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Application = AuroraRgb.Profiles.Application;
using AssemblyExtensions = AuroraRgb.Utils.AssemblyExtensions;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace AuroraRgb.EffectsEngine;

public sealed class LightingStateManager : IDisposable
{
    private static readonly JsonSerializerOptions GameStateJsonSerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        TypeInfoResolverChain = { GameStateSourceGenerationContext.Default }
    };

    private Application? _currentEvent;
    public Application CurrentEvent => _currentEvent ?? ApplicationManager.DesktopProfile;

    private readonly HashSet<ILightEvent> _startedEvents = [];
    private readonly HashSet<ILightEvent> _updatedEvents = [];

    public Dictionary<Type, LayerHandlerMeta> LayerHandlers { get; } = new();

    public event EventHandler? PreUpdate;
    public event EventHandler? PostUpdate;

    public ApplicationManager ApplicationManager { get; }

    private readonly Task<PluginManager> _pluginManager;
    private readonly Task<DeviceManager> _deviceManager;
    private readonly Task<ActiveProcessMonitor> _activeProcessMonitor;

    private bool Initialized { get; set; }

    public LightingStateManager(Task<PluginManager> pluginManager,
        Task<DeviceManager> deviceManager, Task<ActiveProcessMonitor> activeProcessMonitor, Task<RunningProcessMonitor> runningProcessMonitor)
    {
        _pluginManager = pluginManager;
        _deviceManager = deviceManager;
        _activeProcessMonitor = activeProcessMonitor;
        
        ApplicationManager = new ApplicationManager(runningProcessMonitor, activeProcessMonitor);

        _updateTimer = new SingleConcurrentThread("LightingStateManager", TimerUpdate, ExceptionCallback, ThreadPriority.Highest);
    }

    #region Personal build: lighting-loop markers

    // What the lighting loop is doing right now, so a freeze (e.g. when a game starts or exits) can be named.
    private static volatile string _loopStep = "not started";
    private static volatile string _loopProfile = "none";
    private static long _loopStepSinceTicks;
    private static long _lastLoopCompletedTicks;
    private static long _loopStallReportedAt;
    private static System.Threading.Timer? _loopMonitor;
    private static volatile bool _loopMonitorStopped;
    private static readonly TimeSpan LoopStallAfter = TimeSpan.FromSeconds(3);

    private static void Mark(string step)
    {
        _loopStep = step;
        Interlocked.Exchange(ref _loopStepSinceTicks, Environment.TickCount64);
    }

    private static void StartLoopMonitor()
    {
        if (_loopMonitorStopped) return;
        _loopMonitor ??= new System.Threading.Timer(_ => CheckLoop(), null, 1000, 1000);
    }

    private static void CheckLoop()
    {
        try
        {
            var lastCompleted = Interlocked.Read(ref _lastLoopCompletedTicks);
            if (lastCompleted == 0)
            {
                return; // loop hasn't run yet
            }

            var now = Environment.TickCount64;
            var silentFor = TimeSpan.FromMilliseconds(now - lastCompleted);
            var reportedAt = Interlocked.Read(ref _loopStallReportedAt);

            if (silentFor < LoopStallAfter)
            {
                if (reportedAt != 0)
                {
                    Interlocked.Exchange(ref _loopStallReportedAt, 0);
                    var message = $"[Loop check] Lighting loop recovered after {(now - reportedAt) / 1000.0 + LoopStallAfter.TotalSeconds:0.0}s";
                    Global.logger.Warning(message);
                    IncidentLog.Write(message);
                }
                return;
            }

            if (reportedAt != 0)
            {
                return; // already reported this freeze
            }

            Interlocked.Exchange(ref _loopStallReportedAt, now);
            var stepFor = (now - Interlocked.Read(ref _loopStepSinceTicks)) / 1000.0;
            var stall = $"[Loop check] Lighting loop has not finished a frame for {silentFor.TotalSeconds:0.0}s: " +
                        $"stuck at step '{_loopStep}' for {stepFor:0.0}s, profile '{_loopProfile}'";
            Global.logger.Warning(stall);
            IncidentLog.Write(stall);
        }
        catch (Exception e)
        {
            Global.logger.Error(e, "[Loop check] check failed");
        }
    }

    #endregion

    private static void ExceptionCallback(object? sender, SingleThreadExceptionEventArgs eventArgs)
    {
        Global.logger.Error(eventArgs.Exception, "Unexpected error with LightingStateManager loop");
    }

    public async Task Initialize()
    {
        if (Initialized)
            return;

        // Register all layer types that are in the Aurora.Settings.Layers namespace.
        // Do not register all that are inside the assembly since some are application-specific (e.g. minecraft health layer)
        var layerTypes = from type in AssemblyExtensions.GetLoadableTypes(Assembly.GetExecutingAssembly())
            where type.GetInterfaces().Contains(typeof(ILayerHandler))
            let name = type.Name.CamelCaseToSpaceCase()
            let meta = type.GetCustomAttribute<LayerHandlerMetaAttribute>()
            where !type.IsGenericType
            where meta is not { Exclude: true }
            select (type, meta);
        foreach (var (type, meta) in layerTypes)
            LayerHandlers.Add(type, new LayerHandlerMeta(type, meta));
        
        await ApplicationManager.Initialize();

        await LoadPlugins();

        Initialized = true;
    }

    private async Task LoadPlugins()
    {
        (await _pluginManager).ProcessManager(this);
    }

    /// <summary>
    /// Manually registers a layer. Only needed externally.
    /// </summary>
    [PublicAPI]
    public bool RegisterLayer<T>() where T : ILayerHandler
    {
        var t = typeof(T);
        if (LayerHandlers.ContainsKey(t)) return false;
        var meta = t.GetCustomAttribute<LayerHandlerMetaAttribute>();
        LayerHandlers.Add(t, new LayerHandlerMeta(t, meta));
        return true;
    }

    private readonly SingleConcurrentThread _updateTimer;

    private long _nextProcessNameUpdate;
    private long _currentTick;

    private readonly EventIdle _idleE = new();

    private readonly Stopwatch _watch = new();

    public Task InitUpdate()
    {
        _watch.Start();
        _updateTimer?.Trigger();
        return Task.CompletedTask;
    }

    private void TimerUpdate()
    {
        StartLoopMonitor();

        // pause rendering if there is a memory leak
        Mark("waiting for pending finalizers");
        GC.WaitForPendingFinalizers();

        if (Debugger.IsAttached)
        {
            Thread.Sleep(40);
        }

        if (Global.isDebug)
            Update();
        else
        {
            try
            {
                Update();
            }
            catch (Exception exc)
            {
                Global.logger.Error(exc, "ProfilesManager.Update() Exception:");
                IncidentLog.Write($"Lighting loop error at step '{_loopStep}', profile '{_loopProfile}'; showing an error box (the loop waits for it)", exc);
                Mark("showing error box: " + exc.Message);
                //TODO make below non-blocking
                MessageBox.Show("Error while updating light effects: " + exc.Message);
            }
        }
        Interlocked.Exchange(ref _lastLoopCompletedTicks, Environment.TickCount64);
        Mark("sleeping until next frame");
        _currentTick += _watch.ElapsedMilliseconds;
        var millisecondsTimeout = Math.Max(Global.Configuration.UpdateDelay - _watch.ElapsedMilliseconds, 1);
        Thread.Sleep(TimeSpan.FromMilliseconds(millisecondsTimeout));
        _updateTimer.Trigger();
        _watch.Restart();
    }

    private void UpdateProcess()
    {
        var pollingEnabled = Global.Configuration.DetectionMode is ApplicationDetectionMode.ForegroundApp or ApplicationDetectionMode.EventsAndForeground;
        if (!pollingEnabled || _currentTick < _nextProcessNameUpdate) return;
        _activeProcessMonitor.Result.UpdateActiveProcessPolling();
        _nextProcessNameUpdate = _currentTick + 2000L;
    }

    private void UpdateIdleEffects(EffectFrame newFrame)
    {
        if (!User32.GetLastInputInfoOut(out var lastInput)) return;
        var idleTime = Environment.TickCount - lastInput.dwTime;

        if (idleTime < Global.Configuration.IdleDelay * 60 * 1000) return;
        if (Global.Configuration.TimeBasedDimmingEnabled &&
            Time.IsCurrentTimeBetween(Global.Configuration.TimeBasedDimmingStartHour,
                Global.Configuration.TimeBasedDimmingStartMinute,
                Global.Configuration.TimeBasedDimmingEndHour,
                Global.Configuration.TimeBasedDimmingEndMinute)) return;
        UpdateEvent(_idleE, newFrame);
    }

    private void UpdateEvent(ILightEvent @event, EffectFrame frame)
    {
        StartEvent(@event);
        @event.UpdateLights(frame);
    }

    private void StartEvent(ILightEvent @event)
    {
        _updatedEvents.Add(@event);

        // Skip if event was already started
        if (!_startedEvents.Add(@event)) return;

        @event.OnStart();
    }

    private void StopUnUpdatedEvents()
    {
        // Skip if there are no started events or started events are the same since last update
        if (_startedEvents.Count == 0 || _startedEvents.SequenceEqual(_updatedEvents)) return;

        var eventsToStop = _startedEvents.Except(_updatedEvents).ToList();
        foreach (var eventToStop in eventsToStop)
            eventToStop.OnStop();

        _startedEvents.Clear();
        foreach (var updatedEvent in _updatedEvents)
        {
            _startedEvents.Add(updatedEvent);
        }
    }

    private bool _profilesDisabled;
    private readonly EffectFrame _drawnFrame = new();

    private static readonly DefaultContractResolver ContractResolver = new()
    {
        NamingStrategy = new SnakeCaseNamingStrategy()
        {
            OverrideSpecifiedNames = false
        }
    };

    private void Update()
    {
        Mark("pre-update handlers");
        PreUpdate?.Invoke(this, EventArgs.Empty);
        _updatedEvents.Clear();

        //Blackout. TODO: Cleanup this a bit. Maybe push blank effect frame to keyboard incase it has existing stuff displayed
        var dimmingStartTime = new TimeSpan(Global.Configuration.TimeBasedDimmingStartHour,
            Global.Configuration.TimeBasedDimmingStartMinute, 0);
        var dimmingEndTime = new TimeSpan(Global.Configuration.TimeBasedDimmingEndHour, 
            Global.Configuration.TimeBasedDimmingEndMinute, 0);
        if (Global.Configuration.TimeBasedDimmingEnabled &&
            Time.IsCurrentTimeBetween(dimmingStartTime, dimmingEndTime))
        {
            Mark("time-based dimming: sending black frame");
            var blackFrame = new EffectFrame();
            Global.effengine.PushFrame(blackFrame);
            StopUnUpdatedEvents();
            return;
        }

        Mark("checking the active window's process");
        UpdateProcess();

        Mark("choosing profile");
        var profile = ApplicationManager.GetCurrentProfile(out var preview);
        _currentEvent = profile;
        _loopProfile = profile.Config.Name;

        // If the current foreground process is excluded from Aurora, disable the lighting manager
        if (profile is Desktop && !profile.IsEnabled)
        {
            if (!_profilesDisabled)
            {
                Mark("profile disabled: shutting devices down");
                StopUnUpdatedEvents();
                Global.effengine.PushFrame(_drawnFrame);
                _deviceManager.Result.ShutdownDevices();
            }

            _profilesDisabled = true;
            return;
        }

        if (_profilesDisabled)
        {
            Mark("profile re-enabled: starting devices");
            _deviceManager.Result.InitializeDevices();
            _profilesDisabled = false;
        }

        //Need to do another check in case Desktop is disabled or the selected preview is disabled
        Mark("drawing profile layers");
        if (profile.IsEnabled)
            UpdateEvent(profile, _drawnFrame);

        Mark("drawing overlays");
        // Overlay layers
        if (!preview || Global.Configuration.OverlaysInPreview)
        {
            if (ApplicationManager.DesktopProfile.IsOverlayEnabled)
            {
                ApplicationManager.DesktopProfile.UpdateOverlayLights(_drawnFrame);
            }
            
            foreach (var @event in ApplicationManager.GetOverlayActiveProfiles())
            {
                StartEvent(@event);
                @event.UpdateOverlayLights(_drawnFrame);
            }

            //Add the Light event that we're previewing to be rendered as an overlay (assuming it's not already active)
            if (preview && Global.Configuration.OverlaysInPreview && !ApplicationManager.GetOverlayActiveProfiles().Contains(profile))
            {
                StartEvent(profile);
                profile.UpdateOverlayLights(_drawnFrame);
            }

            if (Global.Configuration.IdleType != IdleEffects.None)
            {
                Mark("drawing idle effects");
                UpdateIdleEffects(_drawnFrame);
            }
        }

        Mark("sending frame to devices");
        Global.effengine.PushFrame(_drawnFrame);

        Mark("stopping inactive profiles");
        StopUnUpdatedEvents();
        Mark("post-update handlers");
        PostUpdate?.Invoke(this, EventArgs.Empty);
    }

    public void JsonGameStateUpdate(object? sender, JsonGameStateEventArgs eventArgs)
    {
        var gameId = eventArgs.GameId;
        var profile = ApplicationManager.GetProfileFromAppId(gameId);
        if (profile == null)
        {
            return;
        }

        var gameStateType = profile.Config.GameStateType;
        var jsonStream = eventArgs.Json;
        if (JsonSerializer.Deserialize(jsonStream, gameStateType, GameStateJsonSerializerOptions) is not IGameState gameState)
        {
            return;
        }

        profile.SetGameState(gameState);
    }

    public void GameStateUpdate(object? sender, IGameState gs)
    {
        try
        {
            if (gs is not NewtonsoftGameState newtonsoftGameState)
            {
                return;
            }
            
            if (!newtonsoftGameState.Announce)
            {
                 return;   
            }
            
            var provider = JObject.Parse(newtonsoftGameState.GetNode("provider"));
            var appid = provider.GetValue("appid").ToString();
            var name = provider.GetValue("name").ToString().ToLowerInvariant();

            Application? profile;
            if ((profile = ApplicationManager.GetProfileFromAppId(appid)) == null && (profile = ApplicationManager.GetProfileFromProcessName(name)) == null)
            {
                return;
            }

            // profile supports System.Text.Json but we received data on old endpoint
            if (!profile.Config.GameStateType.IsAssignableTo(typeof(NewtonsoftGameState)))
            {
                var njGameState = JsonConvert.DeserializeObject(newtonsoftGameState.Json, profile.Config.GameStateType, new JsonSerializerSettings()
                {
                    ContractResolver = ContractResolver,
                }) as IGameState;
                profile.SetGameState(njGameState);
                return;
            }

            var gameState = (NewtonsoftGameState)Activator.CreateInstance(profile.Config.GameStateType, newtonsoftGameState.Json);
            profile.SetGameState(gameState);
        }
        catch (Exception e)
        {
            Global.logger.Warning(e, "Exception during GameStateUpdate(), error: ");
            if (Debugger.IsAttached)
            {
                throw;
            }
        }
    }

    public void ResetGameState(object? sender, string process)
    {
        var profile = ApplicationManager.GetProfileFromProcessName(process);
        profile?.ResetGameState();
    }

    public void Dispose()
    {
        _loopMonitorStopped = true;
        _loopMonitor?.Dispose(); // Personal build: a stopped loop is not a freeze
        _loopMonitor = null;
        ApplicationManager.Dispose();
        _updateTimer.Dispose(200);
    }

    public async Task DisposeAsync()
    {
        _loopMonitorStopped = true;
        _loopMonitor?.Dispose(); // Personal build: a stopped loop is not a freeze
        _loopMonitor = null;
        await ApplicationManager.DisposeAsync();
        _updateTimer.Dispose(200);
    }
}

/// <summary>
/// POCO that stores data about a type of layer.
/// </summary>
public class LayerHandlerMeta
{

    /// <summary>Creates a new LayerHandlerMeta object from the given meta attribute and type.</summary>
    public LayerHandlerMeta(Type type, LayerHandlerMetaAttribute? attribute)
    {
        Name = attribute?.Name ?? type.Name.CamelCaseToSpaceCase().TrimEndStr(" Layer Handler");
        Type = type;
        // if the layer is in the Aurora.Settings.Layers namespace, make the IsDefault true unless otherwise specified.
        // If it is in another namespace, it's probably a custom application layer and so make IsDefault false unless otherwise specified
        IsDefault = attribute?.IsDefault ?? type.Namespace == "AuroraRgb.Settings.Layers";
        Order = attribute?.Order ?? 0;
    }

    public string Name { get; }
    public Type Type { get; }
    public bool IsDefault { get; }
    public int Order { get; }
}


/// <summary>
/// Attribute to provide additional meta data about layers for them to be registered.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public class LayerHandlerMetaAttribute : Attribute
{
    /// <summary>A different name for the layer. If not specified, will automatically take it from the layer's class name.</summary>
    public string Name { get; set; }

    /// <summary>If true, this layer will be excluded from automatic registration. Default false.</summary>
    public bool Exclude { get; set; }

    /// <summary>If true, this layer will be registered as a 'default' layer for all applications. Default true.</summary>
    public bool IsDefault { get; set; }

    /// <summary>A number used when ordering the layer entry in the list.
    /// Only to be used for layers that need to appear at the top/bottom of the list.</summary>
    public int Order { get; set; }
}