using System.Collections.Concurrent;

namespace Yiye.Data;

public static class CoverDirectoryLock
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<IDisposable> AcquireAsync(string coverDirectory)
    {
        var gate = Gates.GetOrAdd(coverDirectory, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        return new Lease(gate);
    }

    private sealed class Lease(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
