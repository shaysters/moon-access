using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MoonAccess.Speech;

/// <summary>
/// Speech through Prism (ethindp/prism, MPL-2.0), the screen reader and
/// text-to-speech abstraction. Replaces Tolk and the direct NVDA library
/// as of v0.20.0.
///
/// C API from Prism v0.18.4 include/prism.h: every function is __cdecl
/// (PRISM_CALL), strings are UTF-8, and prism_init(NULL) uses defaults.
/// prism_registry_create_best returns a ready backend, picking a running
/// screen reader first and a speech engine (SAPI / OneCore) otherwise.
///
/// If the best backend at start-up is not a screen reader (for example
/// NVDA was started after the game), we look again every few seconds so
/// the screen reader takes over without restarting the game.
/// </summary>
internal static class PrismSpeech
{
    private const string Dll = "prism.dll";

    // PrismBackendFeature bits (prism.h).
    private const ulong FeatureIsScreenReader = 1UL << 56;

    private const int PrismOk = 0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryW(string path);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr prism_init(IntPtr cfg);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void prism_shutdown(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr prism_registry_create_best(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void prism_backend_free(IntPtr backend);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr prism_backend_name(IntPtr backend);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern ulong prism_backend_get_features(IntPtr backend);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int prism_backend_output(IntPtr backend, byte[] utf8Text,
        [MarshalAs(UnmanagedType.I1)] bool interrupt);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int prism_backend_stop(IntPtr backend);

    private static IntPtr _ctx;
    private static IntPtr _backend;
    private static bool _isScreenReader;
    private static string _backendName = "(none)";
    private static bool _loadFailed;
    private static float _lastRecheck;

    private const float RecheckSeconds = 5f;

    internal static string BackendName => _backendName;

    /// <summary>Load prism.dll from our plugin folder and pick a backend.</summary>
    internal static void Init()
    {
        if (_ctx != IntPtr.Zero || _loadFailed) return;
        try
        {
            var dir = Path.GetDirectoryName(typeof(PrismSpeech).Assembly.Location) ?? "";
            var path = Path.Combine(dir, Dll);
            // Load by full path so Windows never picks up a different
            // prism.dll from the game folder or PATH.
            if (LoadLibraryW(path) == IntPtr.Zero)
            {
                _loadFailed = true;
                Plugin.Log.LogError($"[Prism] could not load {path} (Win32 error {Marshal.GetLastWin32Error()}).");
                return;
            }
            _ctx = prism_init(IntPtr.Zero);
            if (_ctx == IntPtr.Zero)
            {
                _loadFailed = true;
                Plugin.Log.LogError("[Prism] prism_init returned null.");
                return;
            }
            PickBest(force: true);
        }
        catch (Exception ex)
        {
            _loadFailed = true;
            Plugin.Log.LogError($"[Prism] init failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Swap to the best backend Prism offers now. Without force, only
    /// swaps when the new one is a screen reader and the old one wasn't.
    /// </summary>
    private static void PickBest(bool force)
    {
        if (_ctx == IntPtr.Zero) return;
        IntPtr candidate = prism_registry_create_best(_ctx);
        if (candidate == IntPtr.Zero)
        {
            if (force) Plugin.Log.LogWarning("[Prism] no speech backend available.");
            return;
        }
        bool candidateIsReader = (prism_backend_get_features(candidate) & FeatureIsScreenReader) != 0;
        if (!force && !(candidateIsReader && !_isScreenReader))
        {
            prism_backend_free(candidate);
            return;
        }
        if (_backend != IntPtr.Zero) prism_backend_free(_backend);
        _backend = candidate;
        _isScreenReader = candidateIsReader;
        _backendName = Marshal.PtrToStringAnsi(prism_backend_name(candidate)) ?? "(unnamed)";
        Plugin.Log.LogInfo($"[Prism] using backend '{_backendName}' (screen reader: {_isScreenReader}).");
    }

    internal static void Speak(string text, bool interrupt)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (_ctx == IntPtr.Zero) Init();
        if (_ctx == IntPtr.Zero) return;

        float now = UnityEngine.Time.realtimeSinceStartup;
        if (!_isScreenReader && now - _lastRecheck >= RecheckSeconds)
        {
            _lastRecheck = now;
            PickBest(force: false);
        }
        if (_backend == IntPtr.Zero) PickBest(force: true);
        if (_backend == IntPtr.Zero) return;

        byte[] bytes = Utf8Z(text);
        int rc = prism_backend_output(_backend, bytes, interrupt);
        if (TestMode.Speak) Plugin.Log.LogInfo($"[Prism] '{_backendName}' answered {rc} at {now:F1} s.");
        if (rc != PrismOk)
        {
            // The reader may have closed or restarted: pick again once.
            Plugin.Log.LogWarning($"[Prism] output failed (error {rc}) on '{_backendName}'; picking again.");
            PickBest(force: true);
            if (_backend != IntPtr.Zero)
                prism_backend_output(_backend, bytes, interrupt);
        }
    }

    internal static void Silence()
    {
        if (_backend == IntPtr.Zero) return;
        try { prism_backend_stop(_backend); } catch { /* ignore */ }
    }

    internal static void Shutdown()
    {
        try
        {
            if (_backend != IntPtr.Zero) prism_backend_free(_backend);
            if (_ctx != IntPtr.Zero) prism_shutdown(_ctx);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Prism] shutdown threw: {ex.Message}");
        }
        _backend = IntPtr.Zero;
        _ctx = IntPtr.Zero;
    }

    private static byte[] Utf8Z(string s)
    {
        int n = Encoding.UTF8.GetByteCount(s);
        var buf = new byte[n + 1];
        Encoding.UTF8.GetBytes(s, 0, s.Length, buf, 0);
        return buf;
    }
}
