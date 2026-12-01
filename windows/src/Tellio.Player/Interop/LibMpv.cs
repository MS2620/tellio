using System.Reflection;
using System.Runtime.InteropServices;

namespace Tellio.Player.Interop;

internal static unsafe partial class LibMpv
{
    public const string DllName = "libmpv-2";

    public const int MpvFormatNone = 0;
    public const int MpvFormatString = 1;
    public const int MpvFormatOsdString = 2;
    public const int MpvFormatFlag = 3;
    public const int MpvFormatInt64 = 4;
    public const int MpvFormatDouble = 5;

    public const int MpvEventNone = 0;
    public const int MpvEventShutdown = 1;
    public const int MpvEventEndFile = 7;
    public const int MpvEventFileLoaded = 8;
    public const int MpvEventVideoReconfig = 17;
    public const int MpvEventPlaybackRestart = 21;

    public const int MpvRenderParamInvalid = 0;
    public const int MpvRenderParamApiType = 1;
    public const int MpvRenderParamOpenGlInitParams = 2;
    public const int MpvRenderParamOpenGlFbo = 3;
    public const int MpvRenderParamFlipY = 4;
    public const int MpvRenderParamBlockForTargetTime = 8;

    private static nint _loadedHandle;
    private static nint _vulkanHandle;
    private static string? _loadError;

    static LibMpv()
    {
        NativeLibrary.SetDllImportResolver(typeof(LibMpv).Assembly, ResolveLibrary);
    }

    public static bool EnsureLoaded(out string? error)
    {
        if (_loadedHandle != 0)
        {
            error = null;
            return true;
        }

        string? lastFailure = null;

        foreach (var candidate in CandidatePaths())
        {
            if (!File.Exists(candidate)) continue;
            EnsureVulkanLoaded(Path.GetDirectoryName(candidate));
            try
            {
                _loadedHandle = NativeLibrary.Load(candidate);
                _loadError = null;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                lastFailure = $"Failed to load {candidate}: {ex.Message}";
            }
        }

        EnsureVulkanLoaded(Path.Combine(AppContext.BaseDirectory, "Native"));
        foreach (var name in new[] { "libmpv-2.dll", "mpv-2.dll", "libmpv-2", "mpv-2" })
        {
            if (NativeLibrary.TryLoad(name, typeof(LibMpv).Assembly, DllImportSearchPath.SafeDirectories | DllImportSearchPath.UseDllDirectoryForDependencies, out _loadedHandle))
            {
                _loadError = null;
                error = null;
                return true;
            }
        }

        _loadError = lastFailure
            ?? "libmpv-2.dll was not found beside Tellio.exe or in Native/. Run windows/scripts/get-libmpv.ps1 to download it.";
        error = _loadError;
        return false;
    }

    private static void EnsureVulkanLoaded(string? candidateDir)
    {
        if (_vulkanHandle != 0) return;

        if (NativeLibrary.TryLoad("vulkan-1.dll", typeof(LibMpv).Assembly, DllImportSearchPath.System32, out _vulkanHandle))
            return;

        foreach (var dir in new[] { candidateDir, AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "Native") })
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var path = Path.Combine(dir, "vulkan-1.dll");
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out _vulkanHandle))
                return;
        }
    }

    private static IEnumerable<string> CandidatePaths()
    {
        var dirs = new List<string> { AppContext.BaseDirectory };
        var asmDir = Path.GetDirectoryName(typeof(LibMpv).Assembly.Location);
        if (!string.IsNullOrWhiteSpace(asmDir) && !dirs.Contains(asmDir, StringComparer.OrdinalIgnoreCase))
            dirs.Add(asmDir);

        foreach (var dir in dirs)
        {
            yield return Path.Combine(dir, "libmpv-2.dll");
            yield return Path.Combine(dir, "mpv-2.dll");
            yield return Path.Combine(dir, "Native", "libmpv-2.dll");
            yield return Path.Combine(dir, "Native", "mpv-2.dll");
        }

        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "mpv", "libmpv-2.dll");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "mpv", "libmpv-2.dll");
    }

    private static nint ResolveLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!libraryName.Equals(DllName, StringComparison.OrdinalIgnoreCase)) return 0;
        EnsureLoaded(out _);
        return _loadedHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvEvent
    {
        public int EventId;
        public int Error;
        public ulong ReplyUserdata;
        public nint Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvRenderParam
    {
        public int Type;
        public nint Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvOpenGlInitParams
    {
        public nint GetProcAddress;
        public nint GetProcAddressCtx;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvOpenGlFbo
    {
        public int Fbo;
        public int W;
        public int H;
        public int InternalFormat;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate nint GetProcAddressDelegate(nint ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void RenderUpdateCallback(nint ctx);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mpv_create();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_initialize(nint ctx);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mpv_terminate_destroy(nint ctx);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_set_option_string(nint ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_set_property_string(nint ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_set_property(nint ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format, void* data);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mpv_get_property_string(nint ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_get_property(nint ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format, void* data);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mpv_free(nint data);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_command(nint ctx, nint* args);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern MpvEvent* mpv_wait_event(nint ctx, double timeout);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_render_context_create(out nint res, nint mpv, MpvRenderParam* paramsPtr);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mpv_render_context_set_update_callback(nint ctx, nint callback, nint callbackCtx);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern ulong mpv_render_context_update(nint ctx);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_render_context_render(nint ctx, MpvRenderParam* paramsPtr);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mpv_render_context_free(nint ctx);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mpv_error_string(int error);

    public static string ErrorText(int err)
    {
        var p = mpv_error_string(err);
        return p == 0 ? $"mpv error {err}" : Marshal.PtrToStringUTF8(p) ?? $"mpv error {err}";
    }

    public static int Command(nint mpv, params string[] args)
    {
        if (mpv == 0) return -1;
        var ptrs = new nint[args.Length + 1];
        try
        {
            for (int i = 0; i < args.Length; i++)
                ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            ptrs[args.Length] = 0;
            fixed (nint* p = ptrs)
            {
                return mpv_command(mpv, p);
            }
        }
        finally
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (ptrs[i] != 0) Marshal.FreeCoTaskMem(ptrs[i]);
            }
        }
    }

    public static string? GetStringProperty(nint mpv, string name)
    {
        if (mpv == 0) return null;
        nint ptr = mpv_get_property_string(mpv, name);
        if (ptr == 0) return null;
        try { return Marshal.PtrToStringUTF8(ptr); }
        finally { mpv_free(ptr); }
    }

    public static double? GetDoubleProperty(nint mpv, string name)
    {
        if (mpv == 0) return null;
        double val = 0;
        return mpv_get_property(mpv, name, MpvFormatDouble, &val) >= 0 ? val : null;
    }

    public static long? GetInt64Property(nint mpv, string name)
    {
        if (mpv == 0) return null;
        long val = 0;
        return mpv_get_property(mpv, name, MpvFormatInt64, &val) >= 0 ? val : null;
    }

    public static bool? GetFlagProperty(nint mpv, string name)
    {
        if (mpv == 0) return null;
        int val = 0;
        return mpv_get_property(mpv, name, MpvFormatFlag, &val) >= 0 ? val != 0 : null;
    }

    public static void SetDoubleProperty(nint mpv, string name, double value)
    {
        if (mpv == 0) return;
        mpv_set_property(mpv, name, MpvFormatDouble, &value);
    }

    public static void SetInt64Property(nint mpv, string name, long value)
    {
        if (mpv == 0) return;
        mpv_set_property(mpv, name, MpvFormatInt64, &value);
    }

    public static void SetFlagProperty(nint mpv, string name, bool value)
    {
        if (mpv == 0) return;
        int v = value ? 1 : 0;
        mpv_set_property(mpv, name, MpvFormatFlag, &v);
    }
}
