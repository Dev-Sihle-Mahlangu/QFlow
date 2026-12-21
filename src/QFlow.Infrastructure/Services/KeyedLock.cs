using System.Collections.Concurrent;

namespace QFlow.Infrastructure.Services;

/// <summary>
/// In-process lock per key (for example branch + date). Combined with a serializable database transaction
/// it serialises bookings for the same branch day, so two customers cannot take the final slot.
/// The database transaction remains the safeguard if the app is ever scaled out.
/// </summary>
internal static class KeyedLock
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    public static async Task<IDisposable> AcquireAsync(params string[] keys)
    {
        // Always acquire in sorted order so two reschedules can never deadlock.
        var ordered = keys.Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
        var held = new List<SemaphoreSlim>();
        foreach (var key in ordered)
        {
            var semaphore = Locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
            await semaphore.WaitAsync();
            held.Add(semaphore);
        }

        return new Releaser(held);
    }

    private sealed class Releaser : IDisposable
    {
        private readonly List<SemaphoreSlim> _held;
        private bool _disposed;

        public Releaser(List<SemaphoreSlim> held) => _held = held;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var s in _held) s.Release();
        }
    }
}
