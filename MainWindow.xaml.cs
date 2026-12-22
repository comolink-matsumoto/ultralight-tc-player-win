using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Forms.Integration;
using Forms = System.Windows.Forms;

namespace UltraLightTCPlayer;

public partial class MainWindow : Window
{
    private const int DefaultGifFps = 12;
    private const int MinGifFps = 1;
    private const int MaxGifFps = 30;
    private const int DefaultGifWidthIndex = 2;
    private const int DefaultGifColors = 216;
    private const int MinGifColors = 4;
    private const int MaxGifColors = 256;
    private const int MinEncodeCrf = 0;
    private const int MaxEncodeCrf = 51;
    private const int DefaultEncodePresetIndex = 5;

    private readonly DispatcherTimer _timer;
    private string? _sourcePath;
    private TimeSpan? _duration;
    private TimeSpan? _inPoint;
    private TimeSpan? _outPoint;
    private MarkerSelection _selectedMarker = MarkerSelection.None;
    private double _fps = 30.0;
    private bool _isPlaying;
    private bool _isSeeking;
    private bool _isMuted;
    private int _mediaLoadVersion;
    private double _lastVolume = 0.8;
    private VlcPlayback? _vlc;
    private WindowsFormsHost? _vlcHost;
    private bool _isHevc;
    private bool _vlcReady;
    private string? _vlcFailure;
    private TimeSpan? _seekTarget;
    private long _seekUntil;

    private TimeSpan PlaybackPosition
    {
        get
        {
            if (_vlc is null) return Player.Position;
            if (_vlc.PlaybackState == VlcPlayback.State.Ended && _duration.HasValue) return _duration.Value;
            var position = TimeSpan.FromMilliseconds(_vlc.Time);
            if (_seekTarget is { } target)
            {
                if (Math.Abs((position - target).TotalMilliseconds) <= 1000 / _fps || Environment.TickCount64 >= _seekUntil)
                    _seekTarget = null;
                else return target;
            }
            return position;
        }
    }

    public MainWindow()
    {
        InitializeComponent();

        CommandModeComboBox.SelectedIndex = 0;
        GifWidthComboBox.SelectedIndex = DefaultGifWidthIndex;
        EncodePresetComboBox.SelectedIndex = DefaultEncodePresetIndex;
        CommandModeComboBox.SelectionChanged += CommandOptions_Changed;
        GifWidthComboBox.SelectionChanged += CommandOptions_Changed;
        EncodePresetComboBox.SelectionChanged += CommandOptions_Changed;
        EncodeCrfTextBox.TextChanged += (_, _) => UpdateMarkerUi();
        GifFpsTextBox.TextChanged += GifFpsTextBox_TextChanged;
        GifFpsTextBox.LostFocus += GifFpsTextBox_LostFocus;
        GifColorsTextBox.TextChanged += GifColorsTextBox_TextChanged;
        GifColorsTextBox.LostFocus += GifColorsTextBox_LostFocus;
        UpdateCommandOptionsUi();

        Player.Volume = VolumeSlider.Value;

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(80)
        };
        _timer.Tick += (_, _) => { UpdateVlcState(); UpdatePlaybackUi(); };
        _timer.Start();
    }

    private void OpenButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Video files|*.mp4;*.mov;*.m4v|All files|*.*"
        };

        if (dialog.ShowDialog(this) == true)
        {
            OpenVideo(dialog.FileName);
        }
    }

    private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        TogglePlayPause();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        // While editing an option, don't turn caret movement or Delete into playback/marker actions.
        if (Keyboard.FocusedElement is TextBox { IsReadOnly: false }
            && !(e.Key == Key.O && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
        {
            return;
        }

        switch (e.Key)
        {
            case Key.O when Keyboard.Modifiers.HasFlag(ModifierKeys.Control):
                OpenButton_Click(sender, e);
                e.Handled = true;
                break;
            case Key.Space:
                TogglePlayPause();
                e.Handled = true;
                break;
            case Key.Right:
                StepFrame(1);
                e.Handled = true;
                break;
            case Key.Left:
                StepFrame(-1);
                e.Handled = true;
                break;
            case Key.I:
                SetInPoint();
                e.Handled = true;
                break;
            case Key.O:
                SetOutPoint();
                e.Handled = true;
                break;
            case Key.Escape:
                ClearSelectedMarker();
                e.Handled = true;
                break;
            case Key.Delete:
                ClearAllMarkers();
                e.Handled = true;
                break;
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            OpenVideo(files[0]);
        }
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (_vlc is not null || _sourcePath is null) return;
        if (_isHevc && !Player.HasVideo)
        {
            PlaybackFailed("H.265の映像を再生できません。64bit版VLC 3.xを確認してください。" + _vlcFailure);
            return;
        }
        if (Player.NaturalDuration.HasTimeSpan)
        {
            _duration = Player.NaturalDuration.TimeSpan;
            SeekSlider.Maximum = Math.Max(0.001, _duration.Value.TotalSeconds);
        }

        _fps = SnapFrameRate(TryReadFrameRate(_sourcePath) ?? 30.0);
        FpsText.Text = $"FPS {_fps:0.###}";
        DurationTimecodeText.Text = _duration.HasValue
            ? FormatTimecode(_duration.Value)
            : "--:--:--:--";
        DropHintText.Visibility = Visibility.Collapsed;
        UpdatePlaybackUi();
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        if (_vlc is null) Pause();
    }

    private void Player_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        if (_vlc is null && _sourcePath is not null)
            PlaybackFailed((_isHevc ? "H.265の再生に失敗しました。64bit版VLC 3.xまたはWindowsのHEVC対応を確認してください。\n" : "") + _vlcFailure + "\n" + e.ErrorException.Message);
    }

    private void SeekSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isSeeking = true;

        if (FindVisualAncestor<Thumb>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        if (_duration.HasValue && SeekSlider.ActualWidth > 0)
        {
            var clickPosition = e.GetPosition(SeekSlider);
            var ratio = Math.Clamp(clickPosition.X / SeekSlider.ActualWidth, 0, 1);
            SeekSlider.Value = ratio * SeekSlider.Maximum;
            SeekTo(TimeSpan.FromSeconds(SeekSlider.Value));
            e.Handled = true;
        }
    }

    private void SeekSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isSeeking = false;
        SeekTo(TimeSpan.FromSeconds(SeekSlider.Value));
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Player is null)
        {
            return;
        }

        Player.Volume = e.NewValue;
        _vlc?.SetVolume(e.NewValue);
        if (e.NewValue > 0)
        {
            _lastVolume = e.NewValue;
            _isMuted = false;
            MuteButton.Content = "Mute";
        }
    }

    private void MuteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isMuted)
        {
            VolumeSlider.Value = _lastVolume <= 0 ? 0.8 : _lastVolume;
            _isMuted = false;
            MuteButton.Content = "Mute";
        }
        else
        {
            _lastVolume = VolumeSlider.Value;
            VolumeSlider.Value = 0;
            _isMuted = true;
            MuteButton.Content = "Muted";
        }
    }

    private void ClearInButton_Click(object sender, RoutedEventArgs e)
    {
        _inPoint = null;
        if (_selectedMarker == MarkerSelection.In)
        {
            _selectedMarker = MarkerSelection.None;
        }
        UpdateMarkerUi();
    }

    private void ClearOutButton_Click(object sender, RoutedEventArgs e)
    {
        _outPoint = null;
        if (_selectedMarker == MarkerSelection.Out)
        {
            _selectedMarker = MarkerSelection.None;
        }
        UpdateMarkerUi();
    }

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        ClearAllMarkers();
    }

    private void CopyCommandButton_Click(object sender, RoutedEventArgs e)
    {
        if (CopyCommandButton.IsEnabled && !string.IsNullOrWhiteSpace(FfmpegCommandText.Text))
        {
            Clipboard.SetText(FfmpegCommandText.Text);
        }
    }

    private void CommandOptions_Changed(object sender, SelectionChangedEventArgs e)
    {
        UpdateCommandOptionsUi();
        UpdateMarkerUi();
    }

    private void GifFpsTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateMarkerUi();
    }

    private void GifFpsTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        GifFpsTextBox.Text = NormalizeGifFpsText(GifFpsTextBox.Text);
    }

    private void GifColorsTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateMarkerUi();
    }

    private void GifColorsTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        GifColorsTextBox.Text = NormalizeGifColorsText(GifColorsTextBox.Text);
    }

    private void OpenVideo(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        CloseVlc();
        Player.Close();
        _sourcePath = path;
        _isHevc = VideoCodec.IsHevc(path);
        _vlcFailure = null;
        _duration = null;
        _inPoint = null;
        _outPoint = null;
        _selectedMarker = MarkerSelection.None;
        _isPlaying = false;
        var loadVersion = ++_mediaLoadVersion;
        SeekSlider.Value = 0;
        SeekSlider.Maximum = 1;
        CurrentTimecodeText.Text = "00:00:00:00";
        FpsText.Text = "FPS --";
        DurationTimecodeText.Text = "--:--:--:--";
        PlayPauseButton.Content = "Play";
        Title = $"UltraLight TC Player - {Path.GetFileName(path)}";
        UpdateMarkerUi();

        if (_isHevc && TryOpenVlc(path)) return;
        Player.Source = new Uri(path);

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (loadVersion == _mediaLoadVersion)
            {
                Play();
            }
        });
    }

    private void TogglePlayPause()
    {
        if (_sourcePath is null)
        {
            return;
        }

        if (_isPlaying)
        {
            Pause();
        }
        else
        {
            Play();
        }
    }

    private void Play()
    {
        if (_vlc is not null)
        {
            _seekTarget = null;
            if (!_vlc.Play()) { PlaybackFailed("VLCで動画を再生できません。"); return; }
        }
        else Player.Play();
        _isPlaying = true;
        PlayPauseButton.Content = "Pause";
    }

    private void Pause()
    {
        if (_vlc is not null) _vlc.Pause();
        else Player.Pause();
        _isPlaying = false;
        PlayPauseButton.Content = "Play";
    }

    private void StepFrame(int direction)
    {
        if (_sourcePath is null)
        {
            return;
        }

        Pause();
        var next = PlaybackPosition + TimeSpan.FromSeconds(direction / _fps);
        SeekTo(ClampPosition(next));
        UpdatePlaybackUi();
    }

    private void SeekTo(TimeSpan position)
    {
        if (_sourcePath is null) return;
        position = ClampPosition(position);
        if (_vlc is not null)
        {
            if (!_vlcReady) return;
            _seekTarget = position;
            _seekUntil = Environment.TickCount64 + 750;
            _vlc.Time = (long)Math.Round(position.TotalMilliseconds);
        }
        else Player.Position = position;
        UpdatePlaybackUi();
    }

    private TimeSpan ClampPosition(TimeSpan position)
    {
        if (position < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        if (_duration.HasValue && position > _duration.Value)
        {
            return _duration.Value;
        }

        return position;
    }

    private void SetInPoint()
    {
        if (_sourcePath is null)
        {
            return;
        }

        if (_vlc is not null && !_vlcReady) return;
        _inPoint = PlaybackPosition;
        _selectedMarker = MarkerSelection.In;
        UpdateMarkerUi();
    }

    private void SetOutPoint()
    {
        if (_sourcePath is null)
        {
            return;
        }

        if (_vlc is not null && !_vlcReady) return;
        _outPoint = PlaybackPosition;
        _selectedMarker = MarkerSelection.Out;
        UpdateMarkerUi();
    }

    private void ClearSelectedMarker()
    {
        if (_selectedMarker == MarkerSelection.In)
        {
            _inPoint = null;
        }
        else if (_selectedMarker == MarkerSelection.Out)
        {
            _outPoint = null;
        }

        _selectedMarker = MarkerSelection.None;
        UpdateMarkerUi();
    }

    private void ClearAllMarkers()
    {
        _inPoint = null;
        _outPoint = null;
        _selectedMarker = MarkerSelection.None;
        UpdateMarkerUi();
    }

    private void UpdatePlaybackUi()
    {
        if (_sourcePath is null)
        {
            return;
        }

        var position = PlaybackPosition;
        CurrentTimecodeText.Text = FormatTimecode(position);

        if (!_isSeeking)
        {
            SeekSlider.Value = Math.Min(SeekSlider.Maximum, Math.Max(SeekSlider.Minimum, position.TotalSeconds));
        }
    }

    private bool TryOpenVlc(string path)
    {
        try
        {
            if (VlcPlayback.InstallationPath is null) return false;
            var panel = new Forms.Panel { BackColor = System.Drawing.Color.Black, AllowDrop = true, TabStop = false };
            panel.DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(Forms.DataFormats.FileDrop) == true
                ? Forms.DragDropEffects.Copy : Forms.DragDropEffects.None;
            panel.DragDrop += (_, e) =>
            {
                if (e.Data?.GetData(Forms.DataFormats.FileDrop) is string[] files && files.Length > 0)
                    Dispatcher.BeginInvoke(() => OpenVideo(files[0]));
            };
            panel.MouseDown += (_, _) => Keyboard.Focus(this);
            _vlcHost = new WindowsFormsHost { Child = panel, Focusable = false };
            Player.Visibility = Visibility.Collapsed;
            DropHintText.Visibility = Visibility.Collapsed;
            VideoSurface.Children.Add(_vlcHost);
            VideoSurface.UpdateLayout();
            _vlc = new VlcPlayback(panel.Handle);
            _vlc.Open(path);
            _vlc.SetVolume(VolumeSlider.Value);
            if (!_vlc.Play()) throw new InvalidOperationException("VLCで動画を再生できません。");
            _isPlaying = true;
            PlayPauseButton.Content = "Pause";
            Keyboard.Focus(this);
            return true;
        }
        catch (Exception e)
        {
            _vlcFailure = "\nVLC: " + e.Message;
            CloseVlc();
            return false; // Try the original Windows player when available.
        }
    }

    private void UpdateVlcState()
    {
        if (_vlc is null) return;
        var state = _vlc.PlaybackState;
        if (state == VlcPlayback.State.Error)
        {
            PlaybackFailed("VLCでH.265動画の再生に失敗しました。");
            return;
        }
        if (state == VlcPlayback.State.Playing || state == VlcPlayback.State.Paused)
        {
            var length = _vlc.Length;
            if (length > 0 && !_vlcReady)
            {
                _duration = TimeSpan.FromMilliseconds(length);
                SeekSlider.Maximum = _duration.Value.TotalSeconds;
                _fps = SnapFrameRate(TryReadFrameRate(_sourcePath) ?? 30.0);
                _vlcReady = true;
                _vlc.SetVolume(VolumeSlider.Value);
                FpsText.Text = $"FPS {_fps:0.###}";
                DurationTimecodeText.Text = FormatTimecode(_duration.Value);
            }
            var rate = _vlc.FrameRate;
            if (_vlcReady && rate > 0 && double.IsFinite(rate) && Math.Abs(rate - _fps) > 0.001)
            {
                var snapped = SnapFrameRate(rate);
                _fps = Math.Abs(rate - snapped) < 0.05 ? snapped : rate;
                FpsText.Text = $"FPS {_fps:0.###}";
                DurationTimecodeText.Text = FormatTimecode(_duration!.Value);
                UpdateMarkerUi();
            }
        }
        if (state is VlcPlayback.State.Ended or VlcPlayback.State.Stopped)
        {
            _isPlaying = false;
            PlayPauseButton.Content = "Play";
        }
    }

    private void CloseVlc()
    {
        _vlc?.Dispose();
        _vlc = null;
        _vlcReady = false;
        _seekTarget = null;
        if (_vlcHost is not null)
        {
            VideoSurface.Children.Remove(_vlcHost);
            _vlcHost.Dispose();
            _vlcHost = null;
        }
        Player.Visibility = Visibility.Visible;
    }

    private void PlaybackFailed(string message)
    {
        _sourcePath = null;
        ++_mediaLoadVersion;
        CloseVlc();
        Player.Close();
        _isPlaying = false;
        PlayPauseButton.Content = "Play";
        DropHintText.Visibility = Visibility.Visible;
        _duration = null;
        CurrentTimecodeText.Text = "00:00:00:00";
        DurationTimecodeText.Text = "--:--:--:--";
        FpsText.Text = "FPS --";
        SeekSlider.Value = 0;
        ClearAllMarkers();
        Title = "UltraLight TC Player";
        MessageBox.Show(this, message, "Media open failed", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        _timer.Stop();
        CloseVlc();
        Player.Close();
    }

    private void UpdateMarkerUi()
    {
        InTimecodeText.Text = _inPoint.HasValue ? FormatTimecode(_inPoint.Value) : "--:--:--:--";
        OutTimecodeText.Text = _outPoint.HasValue ? FormatTimecode(_outPoint.Value) : "--:--:--:--";
        InTimecodeText.Foreground = _selectedMarker == MarkerSelection.In ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.LightGray;
        OutTimecodeText.Foreground = _selectedMarker == MarkerSelection.Out ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.LightGray;

        var command = BuildFfmpegCommand();
        FfmpegCommandText.Text = command.message;
        CopyCommandButton.IsEnabled = command.canCopy;
    }

    private (string message, bool canCopy) BuildFfmpegCommand()
    {
        if (_sourcePath is null)
        {
            return ("動画ファイルを開いてください", false);
        }

        if (!_inPoint.HasValue || !_outPoint.HasValue)
        {
            return (GetWaitingCommandMessage(), false);
        }

        if (_outPoint.Value <= _inPoint.Value)
        {
            return ("OUTはINより後ろに設定してください", false);
        }

        return GetSelectedCommandMode() switch
        {
            FfmpegCommandMode.Encode => BuildEncodeCommand(),
            FfmpegCommandMode.Gif => BuildGifCommand(),
            _ => BuildCutCommand()
        };
    }

    private (string message, bool canCopy) BuildCutCommand()
    {
        if (_sourcePath is null || !_inPoint.HasValue || !_outPoint.HasValue)
        {
            return (GetWaitingCommandMessage(), false);
        }

        var directory = Path.GetDirectoryName(_sourcePath) ?? "";
        var name = Path.GetFileNameWithoutExtension(_sourcePath);
        var extension = Path.GetExtension(_sourcePath);
        var outputPath = Path.Combine(directory, $"{name}-cut{extension}");

        var command = $"ffmpeg -ss {FormatFfmpegTime(_inPoint.Value)} -to {FormatFfmpegTime(_outPoint.Value)} -i \"{EscapePath(_sourcePath)}\" -c copy \"{EscapePath(outputPath)}\"";
        return (command, true);
    }

    private (string message, bool canCopy) BuildGifCommand()
    {
        if (_sourcePath is null || !_inPoint.HasValue || !_outPoint.HasValue)
        {
            return (GetWaitingCommandMessage(), false);
        }

        if (!TryGetGifFps(out var gifFps))
        {
            return ($"GIF FPSは{MinGifFps}〜{MaxGifFps}の整数で指定してください", false);
        }

        if (!TryGetGifWidth(out var gifWidth))
        {
            return ("GIF Widthを選択してください", false);
        }

        if (!TryGetGifColors(out var gifColors))
        {
            return ($"GIF Colorsは{MinGifColors}〜{MaxGifColors}の整数で指定してください", false);
        }

        var directory = Path.GetDirectoryName(_sourcePath) ?? "";
        var name = Path.GetFileNameWithoutExtension(_sourcePath);
        var outputPath = Path.Combine(directory, $"{name}_{gifColors}.gif");
        var filter = $"[0:v]fps={gifFps},scale={gifWidth}:-2:flags=lanczos,split[a][b];[a]palettegen=max_colors={gifColors}:reserve_transparent=0[p];[b][p]paletteuse";
        var command = $"ffmpeg -ss {FormatFfmpegTime(_inPoint.Value)} -to {FormatFfmpegTime(_outPoint.Value)} -i \"{EscapePath(_sourcePath)}\" -filter_complex \"{filter}\" -an -loop 0 \"{EscapePath(outputPath)}\"";
        return (command, true);
    }

    private (string message, bool canCopy) BuildEncodeCommand()
    {
        if (_sourcePath is null || !_inPoint.HasValue || !_outPoint.HasValue)
        {
            return (GetWaitingCommandMessage(), false);
        }

        if (!int.TryParse(EncodeCrfTextBox.Text.Trim(), out var crf) || crf < MinEncodeCrf || crf > MaxEncodeCrf)
        {
            return ($"CRFは{MinEncodeCrf}〜{MaxEncodeCrf}の整数で指定してください", false);
        }

        if (EncodePresetComboBox.SelectedItem is not ComboBoxItem { Content: string preset })
        {
            return ("Presetを選択してください", false);
        }

        var directory = Path.GetDirectoryName(_sourcePath) ?? "";
        var name = Path.GetFileNameWithoutExtension(_sourcePath);
        var extension = Path.GetExtension(_sourcePath);
        // FFmpeg selects the iPod muxer for .m4v, which does not accept HEVC.
        var outputExtension = extension.Equals(".mov", StringComparison.OrdinalIgnoreCase) ? extension : ".mp4";
        var outputPath = Path.Combine(directory, $"{name}-encoded{outputExtension}");
        var command = $"ffmpeg -ss {FormatFfmpegTime(_inPoint.Value)} -to {FormatFfmpegTime(_outPoint.Value)} -i \"{EscapePath(_sourcePath)}\" -c:v libx265 -crf {crf} -preset {preset} -c:a copy \"{EscapePath(outputPath)}\"";
        return (command, true);
    }

    private void UpdateCommandOptionsUi()
    {
        var mode = GetSelectedCommandMode();
        var isGifMode = mode == FfmpegCommandMode.Gif;
        var isEncodeMode = mode == FfmpegCommandMode.Encode;
        EncodeOptionsPanel.Visibility = isEncodeMode ? Visibility.Visible : Visibility.Collapsed;
        EncodeOptionsPanel.IsEnabled = isEncodeMode;
        GifOptionsPanel.Visibility = isEncodeMode ? Visibility.Collapsed : Visibility.Visible;
        GifOptionsPanel.IsEnabled = isGifMode;
        GifOptionsPanel.Opacity = isGifMode ? 1.0 : 0.55;
    }

    private string GetWaitingCommandMessage()
    {
        return GetSelectedCommandMode() switch
        {
            FfmpegCommandMode.Encode => "IN / OUTを設定するとH.265 Encodeコマンドを生成します",
            FfmpegCommandMode.Gif => "IN / OUTを設定するとGIF生成コマンドを生成します",
            _ => "IN / OUTを設定するとffmpegコマンドを生成します"
        };
    }

    private FfmpegCommandMode GetSelectedCommandMode()
    {
        return CommandModeComboBox.SelectedIndex switch
        {
            1 => FfmpegCommandMode.Encode,
            2 => FfmpegCommandMode.Gif,
            _ => FfmpegCommandMode.Cut
        };
    }

    private bool TryGetGifFps(out int fps)
    {
        return int.TryParse(GifFpsTextBox.Text.Trim(), out fps)
            && fps >= MinGifFps
            && fps <= MaxGifFps;
    }

    private static string NormalizeGifFpsText(string text)
    {
        return int.TryParse(text.Trim(), out var fps)
            ? Math.Clamp(fps, MinGifFps, MaxGifFps).ToString()
            : DefaultGifFps.ToString();
    }

    private bool TryGetGifWidth(out int width)
    {
        width = 0;
        if (GifWidthComboBox.SelectedItem is not ComboBoxItem item)
        {
            return false;
        }

        return int.TryParse(item.Content?.ToString(), out width);
    }

    private bool TryGetGifColors(out int colors)
    {
        return int.TryParse(GifColorsTextBox.Text.Trim(), out colors)
            && colors >= MinGifColors
            && colors <= MaxGifColors;
    }

    private static string NormalizeGifColorsText(string text)
    {
        return int.TryParse(text.Trim(), out var colors)
            ? Math.Clamp(colors, MinGifColors, MaxGifColors).ToString()
            : DefaultGifColors.ToString();
    }

    private string FormatTimecode(TimeSpan position)
    {
        var frameBase = Math.Max(1, (int)Math.Round(_fps));
        var totalFrames = Math.Max(0, (long)Math.Round(position.TotalSeconds * _fps));
        var framesPerHour = frameBase * 60 * 60;
        var framesPerMinute = frameBase * 60;

        var hours = totalFrames / framesPerHour;
        var minutes = totalFrames % framesPerHour / framesPerMinute;
        var seconds = totalFrames % framesPerMinute / frameBase;
        var frames = totalFrames % frameBase;

        return $"{hours:00}:{minutes:00}:{seconds:00}:{frames:00}";
    }

    private static string FormatFfmpegTime(TimeSpan position)
    {
        var totalHours = (int)Math.Floor(position.TotalHours);
        return $"{totalHours:00}:{position.Minutes:00}:{position.Seconds:00}.{position.Milliseconds:000}";
    }

    private static string EscapePath(string path)
    {
        return path.Replace("\"", "\\\"");
    }

    private static T? FindVisualAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null)
        {
            if (element is T match)
            {
                return match;
            }

            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }

    private static double? TryReadFrameRate(string? path)
    {
        if (path is null)
        {
            return null;
        }

        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null)
            {
                return null;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            var folder = shell.NameSpace(Path.GetDirectoryName(path));
            var item = folder?.ParseName(Path.GetFileName(path));
            var rawValue = item?.ExtendedProperty("System.Video.FrameRate");

            if (rawValue is null)
            {
                return null;
            }

            string rawText = rawValue.ToString();
            if (double.TryParse(rawText, out double value) && value > 0)
            {
                return value > 1000 ? value / 1000.0 : value;
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static double SnapFrameRate(double value)
    {
        double[] commonRates = [23.976, 24.0, 25.0, 29.97, 30.0, 59.94, 60.0];
        return commonRates
            .OrderBy(rate => Math.Abs(rate - value))
            .FirstOrDefault(value);
    }

    private enum MarkerSelection
    {
        None,
        In,
        Out
    }

    private enum FfmpegCommandMode
    {
        Cut,
        Encode,
        Gif
    }
}
