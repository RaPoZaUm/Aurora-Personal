using System.Security.AccessControl;
using System.Security.Principal;
using Common.Utils;

namespace Common.Data;

/// <summary>
/// Personal build: which side of the shared memory this object is on. Each named event is auto-reset, so
/// Windows wakes only one waiter per signal. Upstream, every object waited on both events, so a writer also
/// woke for its own "updated" signal and threw it away (the device process only got half the colour frames),
/// and a reader woke for its own "request" signal. Each side now waits only on the event meant for it.
/// </summary>
public enum SharedMemoryRole
{
    Both,
    Writer, // answers update requests; never needs to hear its own "updated" signal
    Reader, // reacts to "updated"; never needs to hear its own "request" signal
}

public class SignaledMemoryObject : IDisposable
{
    public event EventHandler? Updated;
    public event EventHandler? UpdateRequested;

    internal EventWaitHandle ObjectUpdatedHandle { get; }
    internal EventWaitHandle UpdateRequestedHandle { get; }

    protected bool Disposed;

    protected SignaledMemoryObject(string fileName, SharedMemoryRole role = SharedMemoryRole.Both)
    {
        var updatedHandleName = fileName + "-updated";
        var handleSecurity = GetEventWaitHandleSecurity();

        const EventWaitHandleRights rights = EventWaitHandleRights.TakeOwnership | EventWaitHandleRights.Synchronize | EventWaitHandleRights.FullControl;
        ObjectUpdatedHandle =
            EventWaitHandleAcl.TryOpenExisting(updatedHandleName, rights, out var updatedHandle) ?
                updatedHandle : EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, updatedHandleName, out _, handleSecurity);
        ObjectUpdatedHandle.Reset();    //in case it wasn't cleared automatically

        var requestedHandleName = fileName + "-request";
        UpdateRequestedHandle =
            EventWaitHandleAcl.TryOpenExisting(requestedHandleName, rights, out var requestedHandle) ?
                requestedHandle : EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, requestedHandleName, out _, handleSecurity);
        
        MemorySharedEventThread.AddObject(this,
            listenForUpdates: role != SharedMemoryRole.Writer,
            listenForRequests: role != SharedMemoryRole.Reader);
    }

    private static EventWaitHandleSecurity GetEventWaitHandleSecurity()
    {
        var eventWaitHandleSecurity = new EventWaitHandleSecurity();
        
        var anonymous = new SecurityIdentifier(WellKnownSidType.AnonymousSid, null);
        eventWaitHandleSecurity.AddAccessRule(
            new EventWaitHandleAccessRule(anonymous, EventWaitHandleRights.TakeOwnership, AccessControlType.Allow)
        );
        eventWaitHandleSecurity.AddAccessRule(
            new EventWaitHandleAccessRule(anonymous, EventWaitHandleRights.Synchronize, AccessControlType.Allow)
        );
        eventWaitHandleSecurity.AddAccessRule(
            new EventWaitHandleAccessRule(anonymous, EventWaitHandleRights.FullControl, AccessControlType.Allow)
        );
        
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        eventWaitHandleSecurity.AddAccessRule(
            new EventWaitHandleAccessRule(everyone, EventWaitHandleRights.TakeOwnership, AccessControlType.Allow)
        );
        eventWaitHandleSecurity.AddAccessRule(
            new EventWaitHandleAccessRule(everyone, EventWaitHandleRights.FullControl, AccessControlType.Allow)
        );
        eventWaitHandleSecurity.AddAccessRule(
            new EventWaitHandleAccessRule(everyone, EventWaitHandleRights.FullControl, AccessControlType.Allow)
        );
        
        return eventWaitHandleSecurity;
    }

    public void RequestUpdate()
    {
        if (Disposed)
        {
            return;
        }
        ObjectUpdatedHandle.Reset();
        UpdateRequestedHandle.Set();
    }

    protected void SignalUpdated()
    {
        if (Disposed)
        {
            return;
        }
        ObjectUpdatedHandle.Set();
    }

    protected virtual void Dispose(bool disposing)
    {
        Disposed = true;
        if (!disposing) return;
        MemorySharedEventThread.RemoveObject(this);
            
        ObjectUpdatedHandle.Dispose();
        UpdateRequestedHandle.Dispose();
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    internal void OnUpdated()
    {
        Updated?.Invoke(this, EventArgs.Empty);
    }

    internal void OnUpdateRequested()
    {
        UpdateRequested?.Invoke(this, EventArgs.Empty);
    }

    protected void WaitForUpdate()
    {
        if (Disposed)
        {
            return;
        }
#if DEBUG
        ObjectUpdatedHandle.WaitOne();
#else
        ObjectUpdatedHandle.WaitOne(TimeSpan.FromSeconds(5));
#endif
    }
}