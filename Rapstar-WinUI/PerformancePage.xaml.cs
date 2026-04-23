using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using Windows.Media.Capture;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Rapstar_WinUI
{
    public sealed partial class PerformancePage : Page
    {
        private readonly MediaPlayer _player = new();
        private readonly DispatcherTimer _timer = new();

        private List<string> _lines = new();
        private int _bpm;
        private string? _wavPath;

        // 2 bars per line -> 4 beats per line in 4/4
        private const int BeatsPerLine = 4;

        private int _currentLineIndex = -1;

        // lyric highlighting / playback sync
        private bool _started = false;
        private readonly TimeSpan _startOffset = TimeSpan.Zero;
        private CancellationTokenSource? _wordCts;

        // lyric appearance
        private double _lyricFontSize = (double)Application.Current.Resources["LyricFontMedium"];
        private SolidColorBrush _lyricTextBrush = (SolidColorBrush)Application.Current.Resources["LyricTextBrush"];
        private SolidColorBrush _lineHighlightBrush = (SolidColorBrush)Application.Current.Resources["LyricHighlightBrush"];

        // recording
        private MediaCapture? _mediaCapture;
        private bool _isRecording = false;
        private StorageFile? _recordingFile;

        // speech
        private readonly SpeechSynthesizer _tts = new();
        private readonly MediaPlayer _ttsPlayer = new();
        private CancellationTokenSource? _ttsCts;
        private bool _ttsEnabled = false;

        

        private enum PerformanceMode
        {
            Normal,
            Record,
            Tts
        }

        public PerformancePage()
        {
            InitializeComponent();

            _timer.Interval = TimeSpan.FromMilliseconds(50);
            _timer.Tick += Timer_Tick;
            _player.MediaEnded += Player_MediaEnded;
        }

        public void Initialize(List<string> lyricLines, int bpm, string wavPath)
        {
            _lines = lyricLines ?? new List<string>();
            _bpm = bpm;
            _wavPath = wavPath;

            LyricsListView.ItemsSource = _lines;
            MetaTextBlock.Text = $"BPM: {_bpm} • 2 bars/line • {BeatsPerLine} beats/line";
            StatusTextBlock.Text = "Ready.";

            FontSizeCombo.SelectedIndex = 1;        // Medium
            TextColorCombo.SelectedIndex = 0;       // Black
            HighlightColorCombo.SelectedIndex = 0;  // Yellow
            PerformanceModeSelector.SelectedIndex = 0; // Normal
        }

        private double SecondsPerLine()
        {
            return BeatsPerLine * (60.0 / _bpm);
        }

        private PerformanceMode GetSelectedMode()
        {
            return PerformanceModeSelector.SelectedIndex switch
            {
                1 => PerformanceMode.Record,
                2 => PerformanceMode.Tts,
                _ => PerformanceMode.Normal
            };
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack)
                Frame.GoBack();
        }

        private async Task RunCountdownAsync(int seconds = 3)
        {
            RunOnUIThread(() =>
            {
                CountdownPanel.Visibility = Visibility.Visible;
                CountdownBar.Maximum = seconds;
                CountdownBar.Value = 0;
            });

            for (int remaining = seconds; remaining >= 1; remaining--)
            {
                RunOnUIThread(() =>
                {
                    CountdownText.Text = $"Starting in {remaining}...";
                    CountdownBar.Value = seconds - remaining;
                });

                await Task.Delay(1000);
            }

            RunOnUIThread(() =>
            {
                CountdownText.Text = "Go!";
                CountdownBar.Value = seconds;
            });

            await Task.Delay(200);

            RunOnUIThread(() => CountdownPanel.Visibility = Visibility.Collapsed);
        }

        private async void StartRappingButton_Click(object sender, RoutedEventArgs e)
        {
            if (_lines.Count == 0)
            {
                StatusTextBlock.Text = "No lyrics loaded.";
                return;
            }

            if (string.IsNullOrWhiteSpace(_wavPath))
            {
                StatusTextBlock.Text = "No beat WAV path provided.";
                return;
            }

            if (_bpm <= 0)
            {
                StatusTextBlock.Text = "Invalid BPM.";
                return;
            }

            try
            {
                _ttsEnabled = false;
                _ttsCts?.Cancel();
                _ttsPlayer.Pause();

                await RunCountdownAsync(3);

                var mode = GetSelectedMode();

                switch (mode)
                {
                    case PerformanceMode.Record:
                        await StartRecordingAsync();
                        //RecordingIndicator.Visibility = Visibility.Visible;
                        StatusTextBlock.Text = "Recording...";
                        break;

                    case PerformanceMode.Tts:
                        _ttsEnabled = true;
                        //RecordingIndicator.Visibility = Visibility.Collapsed;
                        StatusTextBlock.Text = "AI voice enabled.";
                        break;

                    case PerformanceMode.Normal:
                    default:
                        //RecordingIndicator.Visibility = Visibility.Collapsed;
                        StatusTextBlock.Text = "Starting...";
                        break;
                }

                await StartBeatPlaybackAsync();
            }
            catch (Exception ex)
            {
                StatusTextBlock.Text = "Failed to start: " + ex.Message;
                //RecordingIndicator.Visibility = Visibility.Collapsed;
                StartRappingButton.IsEnabled = true;
                StopButton.IsEnabled = false;
            }
        }

        private void RunOnUIThread(Action action)
        {
            if (DispatcherQueue.HasThreadAccess)
            {
                action();
                return;
            }

            DispatcherQueue.TryEnqueue(() => action());
        }

        private void Player_MediaOpened(MediaPlayer sender, object args)
        {
            RunOnUIThread(() =>
            {
                _started = true;
                _timer.Start();
                StatusTextBlock.Text = _isRecording ? "Recording..." : "Playing...";
            });
        }

        private void Player_MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            RunOnUIThread(() =>
            {
                _started = false;
                _timer.Stop();
                StatusTextBlock.Text = "Audio failed: " + args.ErrorMessage;

                StartRappingButton.IsEnabled = true;
                StopButton.IsEnabled = false;
                //RecordingIndicator.Visibility = Visibility.Collapsed;
            });
        }

        private async void Player_MediaEnded(MediaPlayer sender, object args)
        {
            RunOnUIThread(() =>
            {
                _timer.Stop();
                _started = false;

                _ttsEnabled = false;
                _ttsCts?.Cancel();
                _ttsPlayer.Pause();
                _wordCts?.Cancel();

                ClearHighlights();
                ClearAllWordHighlights();
                _currentLineIndex = -1;

                _player.PlaybackSession.Position = TimeSpan.Zero;

                SetManualScrollingEnabled(true);
                SetScrollbarVisible(true);
            });

            if (_isRecording)
            {
                await StopRecordingAsync();

                RunOnUIThread(() =>
                {
                    //RecordingIndicator.Visibility = Visibility.Collapsed;
                });

                if (_recordingFile != null)
                {
                    var folder = await PickSaveFolderAsync();
                    RunOnUIThread(() =>
                    {
                        StartRappingButton.IsEnabled = true;
                        StopButton.IsEnabled = false;
                    });

                    if (folder != null)
                    {
                        string finalName = $"rapstar_{DateTime.Now:yyyyMMdd_HHmmss}.m4a";
                        await _recordingFile.CopyAsync(folder, finalName, NameCollisionOption.GenerateUniqueName);

                        RunOnUIThread(() =>
                        {
                            StatusTextBlock.Text = $"Recording saved to: {folder.Path}";
                        });
                    }
                    else
                    {
                        RunOnUIThread(() =>
                        {
                            StatusTextBlock.Text = "Recording saved temporarily (no folder chosen).";
                        });
                    }
                }
            }
            else
            {
                RunOnUIThread(() =>
                {
                    StartRappingButton.IsEnabled = true;
                    StopButton.IsEnabled = false;
                    StatusTextBlock.Text = "Finished.";
                });
            }
        }

        private async void StopButton_Click(object sender, RoutedEventArgs e)
        {
            _timer.Stop();
            _started = false;

            _player.Pause();
            _player.PlaybackSession.Position = TimeSpan.Zero;

            _ttsEnabled = false;
            _ttsCts?.Cancel();
            _ttsPlayer.Pause();
            _wordCts?.Cancel();

            if (_isRecording)
            {
                await StopRecordingAsync();
                //RecordingIndicator.Visibility = Visibility.Collapsed;

                if (_recordingFile != null)
                {
                    var folder = await PickSaveFolderAsync();
                    if (folder != null)
                    {
                        string finalName = $"rapstar_{DateTime.Now:yyyyMMdd_HHmmss}.m4a";
                        await _recordingFile.CopyAsync(folder, finalName, NameCollisionOption.GenerateUniqueName);
                        StatusTextBlock.Text = $"Recording saved to: {folder.Path}";
                    }
                    else
                    {
                        StatusTextBlock.Text = "Recording saved temporarily (no folder chosen).";
                    }
                }
            }

            ClearHighlights();

            if (_currentLineIndex >= 0)
                ClearWordHighlight(_currentLineIndex);

            _currentLineIndex = -1;

            StartRappingButton.IsEnabled = true;
            StopButton.IsEnabled = false;
            SetManualScrollingEnabled(true);
            SetScrollbarVisible(true);

            if (!_isRecording)
                StatusTextBlock.Text = "Stopped.";
        }

        private void Timer_Tick(object? sender, object e)
        {
            if (!_started || _lines.Count == 0)
                return;

            double t = _player.PlaybackSession.Position.TotalSeconds + _startOffset.TotalSeconds;
            double lineDur = SecondsPerLine();
            int idx = (int)Math.Floor(t / lineDur);

            RunOnUIThread(() =>
            {
                if (idx >= _lines.Count)
                {
                    _timer.Stop();
                    _started = false;
                    return;
                }

                if (idx != _currentLineIndex)
                {
                    int previous = _currentLineIndex;
                    _currentLineIndex = idx;

                    if (previous >= 0)
                        ClearWordHighlight(previous);

                    HighlightLine(idx);

                    LyricsListView.ScrollIntoView(
                        LyricsListView.Items[idx],
                        ScrollIntoViewAlignment.Leading);

                    if (_ttsEnabled)
                        _ = SpeakLineAsync(_lines[idx]);

                    _ = HighlightWordsOverLineAsync(idx, _lines[idx], lineDur);
                }
            });
        }

        private void HighlightLine(int index)
        {
            ClearHighlights();

            var container = LyricsListView.ContainerFromIndex(index) as ListViewItem;
            if (container == null) return;

            var border = FindDescendantBorder(container);
            if (border != null)
                border.Background = _lineHighlightBrush;
        }

        private async Task HighlightWordsOverLineAsync(int lineIndex, string lineText, double lineDurationSec)
        {
            _wordCts?.Cancel();
            _wordCts = new CancellationTokenSource();
            var token = _wordCts.Token;

            var container = LyricsListView.ContainerFromIndex(lineIndex) as ListViewItem;
            if (container == null) return;

            var textBlock = FindDescendantTextBlock(container);
            if (textBlock == null) return;

            var words = lineText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return;

            int totalChars = 0;
            foreach (var w in words)
                totalChars += w.Length;

            RunOnUIThread(() =>
            {
                textBlock.Inlines.Clear();

                for (int i = 0; i < words.Length; i++)
                {
                    var run = new Microsoft.UI.Xaml.Documents.Run
                    {
                        Text = words[i] + (i < words.Length - 1 ? " " : ""),
                        FontSize = _lyricFontSize,
                        Foreground = _lyricTextBrush
                    };
                    textBlock.Inlines.Add(run);
                }
            });

            for (int i = 0; i < words.Length; i++)
            {
                if (token.IsCancellationRequested)
                    return;

                double wordSec = Math.Max(
                    0.08,
                    lineDurationSec * (words[i].Length / (double)totalChars));

                int wordIndex = i;

                RunOnUIThread(() =>
                {
                    foreach (var inline in textBlock.Inlines)
                    {
                        if (inline is Microsoft.UI.Xaml.Documents.Run r)
                            r.FontWeight = FontWeights.Normal;
                    }

                    if (textBlock.Inlines[wordIndex] is Microsoft.UI.Xaml.Documents.Run current)
                        current.FontWeight = FontWeights.Bold;
                });

                await Task.Delay((int)(wordSec * 1000), token);

                if (_currentLineIndex != lineIndex)
                    return;
            }
        }

        private void ClearAllWordHighlights()
        {
            for (int i = 0; i < _lines.Count; i++)
            {
                var container = LyricsListView.ContainerFromIndex(i) as ListViewItem;
                if (container == null) continue;

                var textBlock = FindDescendantTextBlock(container);
                if (textBlock == null) continue;

                // rebuild plain text so no old inline formatting survives
                textBlock.Inlines.Clear();
                textBlock.Text = _lines[i];
                textBlock.FontSize = _lyricFontSize;
                textBlock.Foreground = _lyricTextBrush;

                if (DyslexicFontToggle.IsChecked == true)
                    textBlock.FontFamily = new FontFamily("ms-appx:///Assets/Fonts/OpenDyslexic3-Regular.ttf#OpenDyslexic 3");
                else
                    textBlock.FontFamily = (FontFamily)Application.Current.Resources["AppFontFamily"];
            }
        }

        private void SetManualScrollingEnabled(bool enabled)
        {
            LyricsListView.IsHitTestVisible = enabled;
        }

        private void SetScrollbarVisible(bool visible)
        {
            ScrollViewer.SetVerticalScrollBarVisibility(
                LyricsListView,
                visible ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden);
        }

        private void ClearHighlights()
        {
            for (int i = 0; i < _lines.Count; i++)
            {
                var container = LyricsListView.ContainerFromIndex(i) as ListViewItem;
                if (container == null) continue;

                var border = FindDescendantBorder(container);
                if (border != null)
                    border.Background = null;
            }
        }

        private void ClearWordHighlight(int lineIndex)
        {
            var container = LyricsListView.ContainerFromIndex(lineIndex) as ListViewItem;
            if (container == null) return;

            var textBlock = FindDescendantTextBlock(container);
            if (textBlock == null) return;

            textBlock.Inlines.Clear();
            textBlock.Text = _lines[lineIndex];
            textBlock.FontSize = _lyricFontSize;
            textBlock.Foreground = _lyricTextBrush;

            if (DyslexicFontToggle.IsChecked == true)
                textBlock.FontFamily = new FontFamily("ms-appx:///Assets/Fonts/OpenDyslexic3-Regular.ttf#OpenDyslexic 3");
            else
                textBlock.FontFamily = (FontFamily)Application.Current.Resources["AppFontFamily"];
        }

        private static TextBlock? FindDescendantTextBlock(DependencyObject parent)
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);

            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is TextBlock tb)
                    return tb;

                var found = FindDescendantTextBlock(child);
                if (found != null)
                    return found;
            }

            return null;
        }

        private static Border? FindDescendantBorder(DependencyObject parent)
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);

            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is Border b)
                    return b;

                var found = FindDescendantBorder(child);
                if (found != null)
                    return found;
            }

            return null;
        }

        private async Task EnsureRecorderAsync()
        {
            if (_mediaCapture != null)
                return;

            _mediaCapture = new MediaCapture();
            await _mediaCapture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                StreamingCaptureMode = StreamingCaptureMode.Audio
            });
        }

        private async Task<StorageFile> StartRecordingAsync()
        {
            await EnsureRecorderAsync();

            StorageFolder folder = ApplicationData.Current.LocalFolder;
            StorageFolder recFolder = await folder.CreateFolderAsync(
                "RecordingsTemp",
                CreationCollisionOption.OpenIfExists);

            string filename = $"rapstar_temp_{DateTime.Now:yyyyMMdd_HHmmss}.m4a";
            StorageFile file = await recFolder.CreateFileAsync(
                filename,
                CreationCollisionOption.GenerateUniqueName);

            var encodingProfile = MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High);
            await _mediaCapture!.StartRecordToStorageFileAsync(encodingProfile, file);

            _isRecording = true;
            _recordingFile = file;
            return file;
        }

        private async Task StopRecordingAsync()
        {
            if (_mediaCapture == null || !_isRecording)
                return;

            await _mediaCapture.StopRecordAsync();
            _isRecording = false;
        }

        private async Task StartBeatPlaybackAsync()
        {
            _timer.Stop();
            _started = false;
            _currentLineIndex = -1;
            ClearHighlights();

            StatusTextBlock.Text = "Loading...";
            StartRappingButton.IsEnabled = false;
            StopButton.IsEnabled = true;

            _player.MediaOpened -= Player_MediaOpened;
            _player.MediaFailed -= Player_MediaFailed;

            _player.MediaOpened += Player_MediaOpened;
            _player.MediaFailed += Player_MediaFailed;

            if (_wavPath!.StartsWith("ms-appx:///", StringComparison.OrdinalIgnoreCase))
            {
                _player.Source = MediaSource.CreateFromUri(new Uri(_wavPath));
            }
            else
            {
                StorageFile wavFile = await StorageFile.GetFileFromPathAsync(_wavPath);
                _player.Source = MediaSource.CreateFromStorageFile(wavFile);
            }

            _player.Play();

            SetManualScrollingEnabled(false);
            SetScrollbarVisible(false);
        }

        private async Task SpeakLineAsync(string text)
        {
            _ttsCts?.Cancel();
            _ttsCts = new CancellationTokenSource();
            var token = _ttsCts.Token;

            // pick a female English voice if available
            var femaleVoice = SpeechSynthesizer.AllVoices
                .FirstOrDefault(v =>
                    v.Gender == VoiceGender.Female &&
                    v.Language.StartsWith("en"));

            if (femaleVoice != null)
            {
                _tts.Voice = femaleVoice;
            }

            SpeechSynthesisStream stream = await _tts.SynthesizeTextToStreamAsync(text);

            if (token.IsCancellationRequested)
                return;

            _ttsPlayer.Source = MediaSource.CreateFromStream(stream, stream.ContentType);
            _ttsPlayer.Play();
        }

        private async Task<StorageFolder?> PickSaveFolderAsync()
        {
            var picker = new FolderPicker();

            var hwnd = WindowNative.GetWindowHandle(App.MainWindow);
            InitializeWithWindow.Initialize(picker, hwnd);

            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            picker.FileTypeFilter.Add("*");

            return await picker.PickSingleFolderAsync();
        }

        private void FontSizeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            switch ((FontSizeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString())
            {
                case "Small":
                    _lyricFontSize = (double)Application.Current.Resources["LyricFontSmall"];
                    break;
                case "Large":
                    _lyricFontSize = (double)Application.Current.Resources["LyricFontLarge"];
                    break;
                default:
                    _lyricFontSize = (double)Application.Current.Resources["LyricFontMedium"];
                    break;
            }

            RefreshLyricsVisuals();
        }

        private void TextColorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _lyricTextBrush = ((TextColorCombo.SelectedItem as ComboBoxItem)?.Content?.ToString()) switch
            {
                "Purple" => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 123, 92, 191)),
                "Blue" => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 33, 150, 243)),
                _ => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 58, 58, 58))
            };

            RefreshLyricsVisuals();
        }

        private void HighlightColorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _lineHighlightBrush = ((HighlightColorCombo.SelectedItem as ComboBoxItem)?.Content?.ToString()) switch
            {
                "Pink" => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 204, 229)),
                "Green" => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 200, 230, 201)),
                _ => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 245, 157))
            };
        }

        private void DyslexicFontToggle_Checked(object sender, RoutedEventArgs e)
        {
            ApplyFontFamily("ms-appx:///Assets/Fonts/OpenDyslexic3-Regular.ttf#OpenDyslexic 3");
        }

        private void DyslexicFontToggle_Unchecked(object sender, RoutedEventArgs e)
        {
            ApplyFontFamily(null);
        }

        private void ApplyFontFamily(string? fontUri)
        {
            foreach (var item in LyricsListView.Items)
            {
                var container = LyricsListView.ContainerFromItem(item) as ListViewItem;
                if (container == null) continue;

                var textBlock = FindDescendantTextBlock(container);
                if (textBlock == null) continue;

                textBlock.FontFamily = fontUri == null
                    ? new FontFamily("Segoe UI")
                    : new FontFamily(fontUri);
            }
        }

        private void RefreshLyricsVisuals()
        {
            for (int i = 0; i < _lines.Count; i++)
            {
                var container = LyricsListView.ContainerFromIndex(i) as ListViewItem;
                if (container == null) continue;

                var tb = FindDescendantTextBlock(container);
                if (tb == null) continue;

                // If line was converted to inlines, update each run too
                if (tb.Inlines.Count > 0)
                {
                    foreach (var inline in tb.Inlines)
                    {
                        if (inline is Microsoft.UI.Xaml.Documents.Run run)
                        {
                            run.FontSize = _lyricFontSize;
                            run.Foreground = _lyricTextBrush;
                        }
                    }
                }
                else
                {
                    tb.FontSize = _lyricFontSize;
                    tb.Foreground = _lyricTextBrush;
                }

                if (DyslexicFontToggle.IsChecked == true)
                    tb.FontFamily = new FontFamily("ms-appx:///Assets/Fonts/OpenDyslexic3-Regular.ttf#OpenDyslexic 3");
                else
                    tb.FontFamily = (FontFamily)Application.Current.Resources["AppFontFamily"];
            }
        }


        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (e.Parameter is PerformanceArgs args)
                Initialize(args.Lines, args.Bpm, args.WavPath);
        }
    }
}