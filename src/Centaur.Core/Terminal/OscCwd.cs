namespace Centaur.Core.Terminal;

/// <summary>Turns the <c>file://</c> URI a shell reports through OSC 7 into a Windows path.</summary>
public static class OscCwd
{
    const string scheme = "file://";

    /// <summary>
    /// <c>file://host/C:/a%20b</c> becomes <c>C:\a b</c>; <c>file://server/share/x</c> (no drive)
    /// becomes <c>\\server\share\x</c>. Anything that is not a <c>file</c> URI, or has no usable
    /// path, gives null.
    /// </summary>
    public static string? ToPath(string payload)
    {
        if (!payload.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rest = payload[scheme.Length..];
        var slash = rest.IndexOf('/');
        if (slash < 0)
        {
            return null;
        }

        var host = Uri.UnescapeDataString(rest[..slash]);
        var path = Uri.UnescapeDataString(rest[slash..]).Replace('/', '\\');
        if (IsDrivePath(path))
        {
            return path.Length == 3 ? path[1..] + "\\" : path[1..];
        }

        return host.Length > 0 && path.Length > 1 ? "\\\\" + host + path : null;
    }

    /// <summary>True for "\C:" or "\C:\...", the shape a drive path takes after the host.</summary>
    static bool IsDrivePath(string path)
    {
        return path.Length >= 3 && path[0] == '\\' && char.IsAsciiLetter(path[1]) && path[2] == ':';
    }
}
