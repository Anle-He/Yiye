using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Text;

namespace Yiye.Data;

public sealed class McpAccess(string databasePath)
{
    private readonly string _markerPath = Path.ChangeExtension(databasePath, ".mcp-enabled");
    private readonly string _backgroundPath = Path.ChangeExtension(databasePath, ".mcp-background");
    private readonly string _desktopName = @"Local\Yiye.McpDesktop." +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(databasePath.ToUpperInvariant())));

    public bool IsEnabled => File.Exists(_markerPath);
    public bool AllowsBackground => File.Exists(_backgroundPath);

    public void SetEnabled(bool enabled) => SetMarker(_markerPath, enabled);
    public void SetAllowsBackground(bool enabled) => SetMarker(_backgroundPath, enabled);

    // Windows releases the registration if the desktop process terminates unexpectedly.
    public IDisposable RegisterDesktop()
    {
        var registration = MemoryMappedFile.CreateOrOpen(_desktopName, sizeof(long));
        try
        {
            using var view = registration.CreateViewAccessor(0, sizeof(long));
            view.Write(0, DateTime.UtcNow.Ticks);
            return registration;
        }
        catch
        {
            registration.Dispose();
            throw;
        }
    }

    public long? GetDesktopSession()
    {
        try
        {
            using var registration = MemoryMappedFile.OpenExisting(_desktopName, MemoryMappedFileRights.Read);
            using var view = registration.CreateViewAccessor(0, sizeof(long), MemoryMappedFileAccess.Read);
            var session = view.ReadInt64(0);
            return session == 0 ? null : session;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    private static void SetMarker(string path, bool enabled)
    {
        if (enabled)
        {
            using var marker = File.Open(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
        }
        else File.Delete(path);
    }
}
