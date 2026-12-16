using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Power;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TextFlow.Infrastructure.Windows;

/// <summary>
/// Tells when the PC comes back from sleep or hibernation (V0.2 H5.1). It asks Windows for a direct callback, so it needs
/// no window or message loop and also works with Modern Standby.
/// </summary>
public sealed unsafe class ResumeNotifier : IDisposable
{
    // The callback gets a key, not a pointer: a late call after Dispose finds nothing instead of freed memory.
    private static readonly ConcurrentDictionary<nint, ResumeNotifier> Live = new();
    private static int s_lastKey;

    private readonly nint _key;
    private readonly Action _resumed;
    private void* _registration;

    /// <param name="resumed">Runs on a thread-pool thread, once per resume. An exception is traced, not rethrown.</param>
    /// <exception cref="Win32Exception">Windows refused the registration.</exception>
    public ResumeNotifier(Action resumed)
    {
        _resumed = resumed ?? throw new ArgumentNullException(nameof(resumed));
        _key = Interlocked.Increment(ref s_lastKey);
        Live[_key] = this;

        var subscription = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS { Callback = &OnPowerEvent, Context = (void*)_key };
        void* registration;
        var error = PInvoke.PowerRegisterSuspendResumeNotification(
            REGISTER_NOTIFICATION_FLAGS.DEVICE_NOTIFY_CALLBACK, (HANDLE)(nint)(&subscription), &registration);
        if (error != WIN32_ERROR.ERROR_SUCCESS)
        {
            Live.TryRemove(_key, out _);
            throw new Win32Exception((int)error);
        }

        _registration = registration;
    }

    internal nint Key => _key;

    /// <summary>What the callback does, apart from Windows so it can be tested without suspending the PC.</summary>
    internal static void Dispatch(nint key, uint powerEvent)
    {
        // Windows sends this one on every resume; PBT_APMRESUMESUSPEND may follow it when the user is there.
        if (powerEvent == PInvoke.PBT_APMRESUMEAUTOMATIC && Live.TryGetValue(key, out var notifier))
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (Live.ContainsKey(key))
                    {
                        notifier._resumed();
                    }
                }
                catch (Exception ex)
                {
                    // On a pool thread it would end TextFlow.
                    Trace.TraceError($"TextFlow resume handler failed: {ex.GetType().Name}");
                }
            });
        }
    }

    public void Dispose()
    {
        if (!Live.TryRemove(_key, out _))
        {
            return;
        }

        _ = PInvoke.PowerUnregisterSuspendResumeNotification(new HPOWERNOTIFY((nint)_registration));
        _registration = null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint OnPowerEvent(void* context, uint powerEvent, void* setting)
    {
        Dispatch((nint)context, powerEvent);
        return 0;
    }
}
