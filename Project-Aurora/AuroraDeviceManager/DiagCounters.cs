namespace AuroraDeviceManager;

/// <summary>
/// Personal build diagnostics: counts colour frames at each step inside the device process,
/// so the log shows where they stop when the keyboard is connected but black.
/// Counters are cumulative since this process started (a device restart starts a new process).
/// </summary>
public static class DiagCounters
{
    public static long FramesSignalled;        // Aurora signalled a new frame and this process read it
    public static long ContainerCalls;         // frame handed to the device container
    public static long ContainerSkippedBusy;   // ...but skipped because the device was busy (initialising)
    public static long WorkerStarted;          // device worker runs started
    public static long WorkerFinished;         // ...and finished
    public static long DeviceSkippedBusy;      // device update skipped because it was busy
    public static long DeviceNotSent;          // device update returned "not sent" (e.g. disabled)
    public static long DeviceSent;             // device update went through (what Settings shows as ms)
    public static long WorkerInProgressSinceTicks;

    public readonly record struct Snapshot(
        long Frames, long ContainerCalls, long ContainerSkippedBusy, long WorkerStarted, long WorkerFinished,
        long DeviceSkippedBusy, long DeviceNotSent, long DeviceSent)
    {
        public Snapshot Minus(Snapshot o) => new(Frames - o.Frames, ContainerCalls - o.ContainerCalls,
            ContainerSkippedBusy - o.ContainerSkippedBusy, WorkerStarted - o.WorkerStarted, WorkerFinished - o.WorkerFinished,
            DeviceSkippedBusy - o.DeviceSkippedBusy, DeviceNotSent - o.DeviceNotSent, DeviceSent - o.DeviceSent);

        public override string ToString() =>
            $"frames received {Frames} > handed to device {ContainerCalls} (skipped busy {ContainerSkippedBusy}) > " +
            $"worker runs {WorkerStarted} started / {WorkerFinished} finished > device skipped busy {DeviceSkippedBusy}, " +
            $"not sent {DeviceNotSent}, sent {DeviceSent}";
    }

    public static Snapshot Take() => new(
        Interlocked.Read(ref FramesSignalled), Interlocked.Read(ref ContainerCalls), Interlocked.Read(ref ContainerSkippedBusy),
        Interlocked.Read(ref WorkerStarted), Interlocked.Read(ref WorkerFinished), Interlocked.Read(ref DeviceSkippedBusy),
        Interlocked.Read(ref DeviceNotSent), Interlocked.Read(ref DeviceSent));

    public static string WorkerInProgress()
    {
        var since = Interlocked.Read(ref WorkerInProgressSinceTicks);
        return since == 0 ? "idle" : $"busy for {(Environment.TickCount64 - since) / 1000.0:0.0}s";
    }
}
