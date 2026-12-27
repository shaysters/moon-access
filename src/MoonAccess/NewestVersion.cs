using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace MoonAccess;

/// <summary>
/// Asks GitHub which version of Moon Access is the newest: the small file that comes with every release and that the
/// installer reads, too. A plain download, without an account; nothing about the player or the PC is sent. Used by both
/// mods (the 2011 games ask through original/voice). Windows' own web client does it, on every version of Windows alike.
/// </summary>
internal static class NewestVersion
{
    internal const string Url = "https://github.com/shaysters/moon-access/releases/latest/download/loadstone-release.json";
    private const string Dll = "winhttp.dll";

    [DllImport(Dll, CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr WinHttpOpen(string agent, int access, string? proxy, string? bypass, int flags);
    [DllImport(Dll, CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr WinHttpConnect(IntPtr session, string server, ushort port, int reserved);
    [DllImport(Dll, CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr WinHttpOpenRequest(IntPtr connect, string verb, string path, string? version, string? referrer, IntPtr types, int flags);
    [DllImport(Dll, SetLastError = true)] private static extern bool WinHttpSendRequest(IntPtr request, IntPtr headers, int length, IntPtr optional, int optionalLength, int total, IntPtr context);
    [DllImport(Dll, SetLastError = true)] private static extern bool WinHttpReceiveResponse(IntPtr request, IntPtr reserved);
    [DllImport(Dll, SetLastError = true)] private static extern bool WinHttpReadData(IntPtr request, byte[] buffer, int want, out int read);
    [DllImport(Dll)] private static extern bool WinHttpCloseHandle(IntPtr handle);

    /// <summary>The newest version, "0.9.1", or null and why not. Takes as long as the network does: never on the game's own thread.</summary>
    internal static string? Ask(string url, out string error)
    {
        IntPtr session = IntPtr.Zero, connect = IntPtr.Zero, request = IntPtr.Zero;
        error = "";
        try
        {
            var uri = new Uri(url);
            session = WinHttpOpen("MoonAccess", 0, null, null, 0);
            if (session != IntPtr.Zero) connect = WinHttpConnect(session, uri.Host, 443, 0);
            if (connect != IntPtr.Zero) request = WinHttpOpenRequest(connect, "GET", uri.PathAndQuery, null, null, IntPtr.Zero, 0x00800000 /* secure */);
            if (request == IntPtr.Zero || !WinHttpSendRequest(request, IntPtr.Zero, 0, IntPtr.Zero, 0, 0, IntPtr.Zero) || !WinHttpReceiveResponse(request, IntPtr.Zero))
            {
                error = $"Windows error {Marshal.GetLastWin32Error()}";
                return null;
            }
            var body = new MemoryStream();
            var buffer = new byte[8192];
            while (body.Length < 1000000 && WinHttpReadData(request, buffer, buffer.Length, out int read) && read > 0) body.Write(buffer, 0, read);
            var found = Regex.Match(Encoding.UTF8.GetString(body.ToArray()), "\"version\"\\s*:\\s*\"v?([0-9]+(?:\\.[0-9]+)+)\"");
            if (found.Success) return found.Groups[1].Value;
            error = "no version in the answer";
            return null;
        }
        finally
        {
            foreach (var handle in new[] { request, connect, session }) if (handle != IntPtr.Zero) WinHttpCloseHandle(handle);
        }
    }
}
