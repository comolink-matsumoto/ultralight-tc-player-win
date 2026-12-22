using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace UltraLightTCPlayer;

// LibVLC 3.x is loaded from the user's existing 64-bit VLC installation.
// No VLC binaries or plugins are distributed with this application.
internal sealed class VlcPlayback : IDisposable
{
    private const string Library = "UltraLight.LibVLC";
    private static IntPtr _library;
    private IntPtr _instance;
    private IntPtr _player;

    static VlcPlayback() => NativeLibrary.SetDllImportResolver(typeof(VlcPlayback).Assembly, Resolve);

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
        => name == Library ? _library : IntPtr.Zero;

    public static string? InstallationPath
    {
        get
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC");
            return File.Exists(Path.Combine(path, "libvlc.dll")) && File.Exists(Path.Combine(path, "libvlccore.dll"))
                && Directory.Exists(Path.Combine(path, "plugins")) ? path : null;
        }
    }

    public VlcPlayback(IntPtr window)
    {
        if (_library == IntPtr.Zero)
        {
            var path = InstallationPath ?? throw new InvalidOperationException("64bit版 VLC 3.x が見つかりません。");
            // Search the DLL's own folder and normal trusted system directories, not the current working directory.
            _library = LoadLibraryEx(Path.Combine(path, "libvlc.dll"), IntPtr.Zero, 0x00000100 | 0x00001000);
            if (_library == IntPtr.Zero)
                throw new InvalidOperationException("VLCライブラリを読み込めません。64bit版VLC 3.xを確認してください。");
        }
        var version = Marshal.PtrToStringUTF8(libvlc_get_version());
        if (version is null || !version.StartsWith("3.", StringComparison.Ordinal))
            throw new NotSupportedException("このアプリはVLC 3.xの再生APIに対応しています。");

        try
        {
            var argument = Marshal.StringToCoTaskMemUTF8("--no-video-title-show");
            var arguments = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(arguments, argument);
                _instance = libvlc_new(1, arguments);
            }
            finally
            {
                Marshal.FreeHGlobal(arguments);
                Marshal.FreeCoTaskMem(argument);
            }
            if (_instance == IntPtr.Zero) throw new InvalidOperationException("VLCの初期化に失敗しました。");
            _player = libvlc_media_player_new(_instance);
            if (_player == IntPtr.Zero) throw new InvalidOperationException("VLCプレイヤーを作成できません。");
            libvlc_media_player_set_hwnd(_player, window);
            libvlc_video_set_key_input(_player, 0);
            libvlc_video_set_mouse_input(_player, 0);
        }
        catch { Dispose(); throw; }
    }

    public void Open(string path)
    {
        var media = libvlc_media_new_path(_instance, path);
        if (media == IntPtr.Zero) throw new InvalidOperationException("VLCで動画を開けません。");
        try { libvlc_media_player_set_media(_player, media); }
        finally { libvlc_media_release(media); }
    }

    public bool Play() => libvlc_media_player_play(_player) == 0;
    public void Pause() => libvlc_media_player_set_pause(_player, 1);
    public long Length => libvlc_media_player_get_length(_player);
    public long Time { get => Math.Max(0, libvlc_media_player_get_time(_player)); set => libvlc_media_player_set_time(_player, value); }
    public double FrameRate => libvlc_media_player_get_fps(_player);
    public State PlaybackState => libvlc_media_player_get_state(_player);
    public void SetVolume(double volume) => libvlc_audio_set_volume(_player, (int)Math.Round(volume * 100));

    public void Dispose()
    {
        if (_player != IntPtr.Zero)
        {
            libvlc_media_player_stop(_player);
            libvlc_media_player_release(_player);
            _player = IntPtr.Zero;
        }
        if (_instance != IntPtr.Zero)
        {
            libvlc_release(_instance);
            _instance = IntPtr.Zero;
        }
    }

    public enum State { Nothing, Opening, Buffering, Playing, Paused, Stopped, Ended, Error }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr libvlc_get_version();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr libvlc_new(int argc, IntPtr argv);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void libvlc_release(IntPtr instance);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr libvlc_media_new_path(IntPtr instance, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void libvlc_media_release(IntPtr media);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr libvlc_media_player_new(IntPtr instance);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void libvlc_media_player_release(IntPtr player);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void libvlc_media_player_set_media(IntPtr player, IntPtr media);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void libvlc_media_player_set_hwnd(IntPtr player, IntPtr hwnd);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int libvlc_media_player_play(IntPtr player);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void libvlc_media_player_set_pause(IntPtr player, int pause);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void libvlc_media_player_stop(IntPtr player);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern long libvlc_media_player_get_length(IntPtr player);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern long libvlc_media_player_get_time(IntPtr player);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void libvlc_media_player_set_time(IntPtr player, long time);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern float libvlc_media_player_get_fps(IntPtr player);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern State libvlc_media_player_get_state(IntPtr player);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int libvlc_audio_set_volume(IntPtr player, int volume);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void libvlc_video_set_key_input(IntPtr player, uint enabled);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void libvlc_video_set_mouse_input(IntPtr player, uint enabled);
}
