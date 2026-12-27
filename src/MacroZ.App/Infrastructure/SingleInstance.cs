using System.Security.AccessControl;
using System.Security.Principal;

namespace MacroZ.App;

/// <summary>Aynı oturumda ikinci bir kopya, kısayollar için yarışmak yerine ilkini öne getirir.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex = MutexAcl.Create(false, @"Local\MacroZ.SingleInstance", out _, MutexRights());
    private readonly EventWaitHandle _show = CreateEvent(@"Local\MacroZ.Show");
    private readonly EventWaitHandle _exit = CreateEvent(@"Local\MacroZ.Exit");
    private RegisteredWaitHandle? _showRegistration, _exitRegistration;

    public SingleInstance()
    {
        try { IsFirst = _mutex.WaitOne(0); }
        catch (AbandonedMutexException) { IsFirst = true; }
    }

    // Uygulama yönetici olarak çalışırken normal yetkiyle açılan ikinci kopya da bu nesnelere erişebilmelidir.
    private static MutexSecurity MutexRights()
    {
        var security = new MutexSecurity();
        security.AddAccessRule(new(CurrentUser, System.Security.AccessControl.MutexRights.FullControl, AccessControlType.Allow));
        return security;
    }

    private static EventWaitHandle CreateEvent(string name)
    {
        var security = new EventWaitHandleSecurity();
        security.AddAccessRule(new(CurrentUser, EventWaitHandleRights.FullControl, AccessControlType.Allow));
        return EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, name, out _, security);
    }

    private static SecurityIdentifier CurrentUser
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User!;
        }
    }

    public bool IsFirst { get; }

    public void SignalFirst(bool exit)
    {
        // Öne gelme hakkı kullanıcının az önce başlattığı bu süreçtedir; ilk kopyaya devredilir.
        MacroZ.Windows.WindowTheme.AllowOthersToTakeForeground();
        (exit ? _exit : _show).Set();
    }

    public void Listen(Action show, Action exit)
    {
        _showRegistration = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, false);
        _exitRegistration = ThreadPool.RegisterWaitForSingleObject(_exit, (_, _) => exit(), null, Timeout.Infinite, false);
    }

    public void Dispose()
    {
        _showRegistration?.Unregister(null);
        _exitRegistration?.Unregister(null);
        if (IsFirst) _mutex.ReleaseMutex();
        _mutex.Dispose();
        _show.Dispose();
        _exit.Dispose();
    }
}
