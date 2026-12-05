using Yiye.Data;

namespace Yiye.Mcp;

internal sealed class McpLifetime(McpAccess access)
{
    private readonly Lock _gate = new();
    private long? _desktopSession = access.GetDesktopSession();

    public bool CanRun()
    {
        lock (_gate)
        {
            if (!access.IsEnabled) return false;

            var desktopSession = access.GetDesktopSession();
            if (access.AllowsBackground)
            {
                _desktopSession = desktopSession;
                return true;
            }

            _desktopSession ??= desktopSession;
            return desktopSession.HasValue && desktopSession == _desktopSession;
        }
    }

    public async Task WatchAsync(CancellationTokenSource shutdown)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        while (await timer.WaitForNextTickAsync(shutdown.Token))
        {
            if (CanRun()) continue;
            await shutdown.CancelAsync();
            break;
        }
    }
}
