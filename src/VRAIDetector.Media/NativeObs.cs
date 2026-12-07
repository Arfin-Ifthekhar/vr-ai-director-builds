using System.Reflection;
using System.Runtime.InteropServices;

namespace VRAIDetector.Media;

// ABI of OBS Studio 33.0.1 / libobs (Windows x64). See docs/MEDIA_IMPLEMENTATION.md.
internal static class NativeObs
{
    internal const string Dll = "obs";
    private static string? _binaryDirectory;
    private static nint _obsLibrary;
    private static nint _dllDirectoryCookie;
    private static readonly object LoadLock = new();

    internal static void ConfigureLoader(string binaryDirectory)
    {
        lock (LoadLock)
        {
            string canonical = Path.GetFullPath(binaryDirectory);
            if (_binaryDirectory is not null)
            {
                if (!StringComparer.OrdinalIgnoreCase.Equals(_binaryDirectory, canonical))
                    throw new InvalidOperationException("The media runtime path cannot change after libobs has loaded in this process.");
                return;
            }
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Embedded capture requires Windows x64.");
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64) throw new PlatformNotSupportedException("Embedded capture requires an x64 process.");
            if (!Directory.Exists(canonical)) throw new DirectoryNotFoundException(canonical);
            // libobs itself uses LoadLibraryEx(LOAD_LIBRARY_SEARCH_DEFAULT_DIRS) for graphics and plugins.
            // AddDllDirectory makes their shared FFmpeg/OBS dependencies visible without editing PATH.
            if (!SetDefaultDllDirectories(0x00001000 | 0x00000400))
                throw new InvalidOperationException("Windows could not configure the native DLL search path.");
            _dllDirectoryCookie = AddDllDirectory(canonical);
            if (_dllDirectoryCookie == 0) throw new InvalidOperationException("Windows could not add the packaged media DLL directory.");
            _obsLibrary = NativeLibrary.Load(Path.Combine(canonical, "obs.dll"));
            NativeLibrary.SetDllImportResolver(typeof(NativeObs).Assembly, Resolve);
            _binaryDirectory = canonical;
        }
    }

    private static nint Resolve(string name, Assembly _, DllImportSearchPath? __) =>
        name == Dll ? _obsLibrary : 0;

    [DllImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint AddDllDirectory(string path);

    [StructLayout(LayoutKind.Sequential)] internal struct VideoInfo
    {
        [MarshalAs(UnmanagedType.LPUTF8Str)] public string GraphicsModule;
        public uint FpsNum, FpsDen, BaseWidth, BaseHeight, OutputWidth, OutputHeight;
        public int OutputFormat;
        public uint Adapter;
        [MarshalAs(UnmanagedType.I1)] public bool GpuConversion;
        public int ColorSpace, Range, ScaleType;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct AudioInfo { public uint SamplesPerSecond; public int Speakers; }
    [StructLayout(LayoutKind.Sequential)] internal struct Vec2 { public float X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct GsInitData
    {
        public nint Window;
        public uint Width, Height, Backbuffers;
        public int Format, ZsFormat;
        public uint Adapter;
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void DrawCallback(nint param, uint width, uint height);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void SignalCallback(nint param, nint calldata);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void LogCallback(int level, nint format, nint args, nint param);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void MeterCallback(nint param, nint magnitude, nint peak, nint inputPeak);

    /// <summary>Formats a libobs log line (printf format plus va_list; on Windows x64 a va_list is a pointer). Uses the
    /// Universal C Runtime that libobs itself is built against: the old msvcrt doesn't know %zu, which libobs uses, and
    /// would then read the next argument as the wrong type.</summary>
    [DllImport("ucrtbase.dll", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int __stdio_common_vsprintf(ulong options, byte[] buffer, nuint count, nint format, nint locale, nint args);
    /// <summary>_CRT_INTERNAL_PRINTF_STANDARD_SNPRINTF_BEHAVIOR: always NUL-terminate, return the full length.</summary>
    internal const ulong PrintfStandardSnprintf = 2;
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void base_get_log_handler(out nint handler, out nint param);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void base_set_log_handler(nint handler, nint param);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool obs_startup([MarshalAs(UnmanagedType.LPUTF8Str)] string locale, [MarshalAs(UnmanagedType.LPUTF8Str)] string? moduleConfigPath, nint profilerStore);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_shutdown();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_add_data_path([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool obs_remove_data_path([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int obs_reset_video(ref VideoInfo info);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool obs_reset_audio(ref AudioInfo info);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int obs_open_module(out nint module, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string dataPath);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool obs_init_module(nint module);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_post_load_modules();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool obs_enum_source_types(nuint index, out nint id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool obs_enum_filter_types(nuint index, out nint id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool obs_enum_encoder_types(nuint index, out nint id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool obs_enum_output_types(nuint index, out nint id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool obs_enum_service_types(nuint index, out nint id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_get_video();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_get_audio();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern double obs_get_active_fps();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern uint obs_get_lagged_frames();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_data_create();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_data_release(nint data);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_data_set_string(nint data, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_data_set_int(nint data, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, long value);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_data_set_bool(nint data, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, [MarshalAs(UnmanagedType.I1)] bool value);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_source_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nint settings, nint hotkeys);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_source_release(nint source);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern uint obs_source_get_width(nint source);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern uint obs_source_get_height(nint source);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_source_set_volume(nint source, float volume);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_source_set_muted(nint source, [MarshalAs(UnmanagedType.I1)] bool muted);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_source_filter_add(nint source, nint filter);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_source_filter_remove(nint source, nint filter);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_source_filter_set_index(nint source, nint filter, nuint index);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nuint obs_source_filter_count(nint source);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_source_properties(nint source);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_get_source_properties([MarshalAs(UnmanagedType.LPUTF8Str)] string sourceId);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_set_output_source(uint channel, nint source);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_scene_create([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_scene_get_source(nint scene);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_scene_add(nint scene, nint source);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_sceneitem_remove(nint item);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_sceneitem_set_bounds_type(nint item, int type);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_sceneitem_set_bounds_alignment(nint item, uint alignment);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_sceneitem_set_bounds(nint item, ref Vec2 bounds);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_scene_release(nint scene);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_properties_get(nint properties, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_properties_destroy(nint properties);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nuint obs_property_list_item_count(nint property);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_property_list_item_name(nint property, nuint index);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_property_list_item_string(nint property, nuint index);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_display_create(ref GsInitData graphics, uint backgroundColor);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_display_destroy(nint display);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_display_resize(nint display, uint width, uint height);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_display_add_draw_callback(nint display, DrawCallback callback, nint param);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_display_remove_draw_callback(nint display, DrawCallback callback, nint param);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_render_main_texture();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void gs_projection_push();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void gs_projection_pop();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void gs_viewport_push();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void gs_viewport_pop();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void gs_set_viewport(int x, int y, int width, int height);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void gs_ortho(float left, float right, float top, float bottom, float near, float far);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_video_encoder_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nint settings, nint hotkeys);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_audio_encoder_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nint settings, nuint mixer, nint hotkeys);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_encoder_set_video(nint encoder, nint video);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_encoder_set_audio(nint encoder, nint audio);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_encoder_release(nint encoder);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_service_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nint settings, nint hotkeys);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_service_release(nint service);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_output_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nint settings, nint hotkeys);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_output_release(nint output);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_output_set_video_encoder(nint output, nint encoder);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_output_set_audio_encoder(nint output, nint encoder, nuint index);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool obs_output_initialize_encoders(nint output, uint flags);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_output_set_service(nint output, nint service);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool obs_output_start(nint output);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_output_stop(nint output);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_output_force_stop(nint output);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool obs_output_active(nint output);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int obs_output_get_frames_dropped(nint output);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_output_get_last_error(nint output);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_output_get_signal_handler(nint output);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void signal_handler_connect(nint handler, [MarshalAs(UnmanagedType.LPUTF8Str)] string signal, SignalCallback callback, nint param);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void signal_handler_disconnect(nint handler, [MarshalAs(UnmanagedType.LPUTF8Str)] string signal, SignalCallback callback, nint param);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool calldata_get_data(nint calldata, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, out long value, nuint size);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool calldata_get_string(nint calldata, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, out nint value);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern nint obs_volmeter_create(int type);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_volmeter_destroy(nint meter);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool obs_volmeter_attach_source(nint meter, nint source);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_volmeter_detach_source(nint meter);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int obs_volmeter_get_nr_channels(nint meter);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_volmeter_add_callback(nint meter, MeterCallback callback, nint param);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void obs_volmeter_remove_callback(nint meter, MeterCallback callback, nint param);
}
