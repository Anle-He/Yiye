using Yiye.Data;

namespace Yiye.Mcp;

internal enum McpAvailability
{
    Ready,
    Disabled,
    DesktopNotRunning
}

internal sealed class McpLifetime(McpAccess access)
{
    private readonly Lock _gate = new();
    private bool _hasBeenReady = ProbeAvailability(access) == McpAvailability.Ready;

    public McpAvailability CheckAvailability()
    {
        lock (_gate)
        {
            var availability = ProbeAvailability(access);
            if (availability == McpAvailability.Ready)
            {
                _hasBeenReady = true;
            }
            return availability;
        }
    }

    public async Task WatchAsync(CancellationTokenSource shutdown)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(400));
        while (await timer.WaitForNextTickAsync(shutdown.Token))
        {
            lock (_gate)
            {
                var availability = ProbeAvailability(access);
                if (availability == McpAvailability.Ready)
                {
                    _hasBeenReady = true;
                    continue;
                }

                if (!_hasBeenReady)
                {
                    continue;
                }
            }

            await shutdown.CancelAsync();
            break;
        }
    }

    private static McpAvailability ProbeAvailability(McpAccess access)
    {
        if (!access.IsEnabled) return McpAvailability.Disabled;
        if (access.AllowsBackground) return McpAvailability.Ready;
        return access.GetDesktopSession().HasValue
            ? McpAvailability.Ready
            : McpAvailability.DesktopNotRunning;
    }
}
