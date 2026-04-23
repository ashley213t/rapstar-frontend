using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace Rapstar_WinUI
{
    public sealed partial class GeneratorPage : Page
    {
        private readonly HttpClient _httpClient;
        private List<string> _currentLyrics = new();
        private string? _currentBeatPath;
        private MediaPlayer? _player;

        private DispatcherTimer _loadingTimer;
        private int _fakeProgress = 0;
        private string _loadingMessage = "Working...";

        public GeneratorPage()
        {
            this.InitializeComponent();
            //this.AppWindow.Resize(new Windows.Graphics.SizeInt32(1200, 1200));
            StartBackend();

            _httpClient = new HttpClient
            {
                BaseAddress = new Uri("http://127.0.0.1:8000"),
                Timeout = TimeSpan.FromMinutes(3) // extend timeout to 3 mins
            };
        }
        private void StartBackend()
        {
            try
            {
                string installDir = Package.Current.InstalledLocation.Path;
                string backendExe = Path.Combine(installDir, "Backend", "rapstar-backend.exe");

                if (File.Exists(backendExe))
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = backendExe,
                        WorkingDirectory = Path.GetDirectoryName(backendExe),
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };

                    Process.Start(psi);
                }
                else
                {
                    LyricStatusTextBlock.Text = "Backend EXE not found in installed package.";
                }
            }
            catch (Exception ex)
            {
                LyricStatusTextBlock.Text = "Failed to start backend: " + ex.Message;
            }
        }


        // Generate / Regenerate lyrics
        private async void OnGenerateLyricsClick(object sender, RoutedEventArgs e)
        {
            LyricStatusTextBlock.Text = "";

            // Parse keywords
            var keywords = KeywordsTextBox.Text
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(k => k.Trim())
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .ToList();

            if (keywords.Count < 2 || keywords.Count > 5)
            {
                LyricStatusTextBlock.Text = "Please enter between 2 and 5 keywords (comma separated).";
                return;
            }

            string length = LengthComboBox.SelectedIndex switch
            {
                0 => "shorter",
                1 => "medium",
                2 => "longer",
                _ => "medium"
            };

            try
            {
                SetLoading(true, "Generating lyrics with local model...");
                LyricsOutputTextBox.Text = "";

                var request = new
                {
                    keywords = keywords,
                    length = length
                };

                var response = await _httpClient.PostAsJsonAsync("/generate_lyrics", request);
                response.EnsureSuccessStatusCode();

                var respObj = await response.Content.ReadFromJsonAsync<LyricResponseDto>();
                if (respObj?.lines == null || respObj.lines.Count == 0)
                {
                    LyricStatusTextBlock.Text = "No lyrics returned.";
                    return;
                }

                _currentLyrics = respObj.lines;
                LyricsOutputTextBox.Text = string.Join(Environment.NewLine, _currentLyrics);

                // enable edit buttons for lyrics
                EditLyricsButton.IsEnabled = true;
                SaveLyricsButton.IsEnabled = false;
                LyricsOutputTextBox.IsReadOnly = true;

                LyricStatusTextBlock.Text = "Lyrics generated. You can regenerate or generate beat.";
                PlayBeatButton.IsEnabled = false;
                _currentBeatPath = null;
            }
            catch (TaskCanceledException ex) when (!ex.CancellationToken.IsCancellationRequested)
            {
                // HttpClient hits its Timeout
                LyricStatusTextBlock.Text =
                    "Lyric generation is taking longer than expected. Try a shorter length, or wait and retry.";
            }
            catch (Exception ex)
            {
                LyricStatusTextBlock.Text = "Error generating lyrics: " + ex.Message;
            }
            finally
            {
                SetLoading(false);
            }
        }

        // lyric editing
        private void OnEditLyricsClick(object sender, RoutedEventArgs e)
        {
            LyricsOutputTextBox.IsReadOnly = false;
            LyricsOutputTextBox.Focus(FocusState.Programmatic);

            EditLyricsButton.IsEnabled = false;
            SaveLyricsButton.IsEnabled = true;

            LyricStatusTextBlock.Text = "Editing lyrics… Click OK when done.";
        }

        // lyric saving after editing
        private void OnSaveLyricsClick(object sender, RoutedEventArgs e)
        {
            var text = LyricsOutputTextBox.Text ?? "";

            // Split into lines, trim, remove empties
            var lines = text
                        .Replace("\r\n", "\n")
                        .Replace("\r", "\n")
                        .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                        .Select(l => l.Trim())
                        .Where(l => !string.IsNullOrWhiteSpace(l))
                        .ToList();

            if (lines.Count == 0)
            {
                LyricStatusTextBlock.Text = "No changes made.";
                return;
            }

            // Optional: enforce comma endings (except maybe last line)
            for (int i = 0; i < lines.Count-1; i++)
            {
                if (!lines[i].EndsWith(",") & !lines[i].EndsWith("."))
                    lines[i] = lines[i] + ",";
            }

            _currentLyrics = lines;
            LyricsOutputTextBox.Text = string.Join(Environment.NewLine, _currentLyrics);
            LyricsOutputTextBox.IsReadOnly = true;

            EditLyricsButton.IsEnabled = true;
            SaveLyricsButton.IsEnabled = false;

            // Beat depends on lyrics count, so invalidate previous beat
            PlayBeatButton.IsEnabled = false;
            _currentBeatPath = null;

            LyricStatusTextBlock.Text = $"Set {lines.Count} lines. Generate beat when ready.";
        }


        // convert word to bpm value
        private int GetSelectedBpm()
        {
            return TempoComboBox.SelectedIndex switch
            {
                0 => 30,   // Gentle
                1 => 50,   // Calm
                2 => 70,   // Steady
                3 => 90,   // Energetic
                4 => 110,  // Super Energetic
                _ => 90
            };
        }


        // Generate beat from current lyrics + BPM
        private async void OnGenerateBeatClick(object sender, RoutedEventArgs e)
        {
            BeatStatusTextBlock.Text = "";

            if (_currentLyrics == null || _currentLyrics.Count == 0)
            {
                BeatStatusTextBlock.Text = "Generate lyrics first before creating a beat.";
                return;
            }

            int bpm = GetSelectedBpm();

            try
            {
                BeatStatusTextBlock.Text = "Generating beat from lyrics...";

                var request = new
                {
                    bpm = bpm,
                    num_lines = _currentLyrics.Count
                };

                var response = await _httpClient.PostAsJsonAsync("/generate_beat", request);
                response.EnsureSuccessStatusCode();

                var respObj = await response.Content.ReadFromJsonAsync<BeatResponseDto>();
                if (respObj == null || string.IsNullOrEmpty(respObj.wav_path))
                {
                    BeatStatusTextBlock.Text = "Beat generation returned no path.";
                    return;
                }

                _currentBeatPath = respObj.wav_path;
                PlayBeatButton.IsEnabled = true;
                StopBeatButton.IsEnabled = false;

                BeatStatusTextBlock.Text = $"Beat generated. Click 'Play Beat' to listen.";
            }
            catch (Exception ex)
            {
                BeatStatusTextBlock.Text = "Error generating beat: " + ex.Message;
            }
        }

        // Play the beat WAV using MediaPlayer
        private async void OnPlayBeatClick(object sender, RoutedEventArgs e)
        {
            BeatStatusTextBlock.Text = "";

            if (string.IsNullOrEmpty(_currentBeatPath))
            {
                BeatStatusTextBlock.Text = "No beat to play. Generate a beat first.";
                return;
            }

            try
            {
                // Get a StorageFile from the path and play it
                StorageFile file = await StorageFile.GetFileFromPathAsync(_currentBeatPath);

                _player ??= new MediaPlayer();
                _player.Source = MediaSource.CreateFromStorageFile(file);
                _player.Play();

                BeatStatusTextBlock.Text = "Playing beat...";
                StopBeatButton.IsEnabled = true;
                PlayBeatButton.IsEnabled = false;
            }
            catch (Exception ex)
            {
                BeatStatusTextBlock.Text = "Error playing beat: " + ex.Message;
            }
        }

        private void OnStopBeatClick(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_player != null)
                {
                    _player.Pause();
                    _player.Source = null; // optional: releases file lock
                }

                BeatStatusTextBlock.Text = "Beat stopped.";
            }
            catch (Exception ex)
            {
                BeatStatusTextBlock.Text = "Error stopping beat: " + ex.Message;
            }
            finally
            {
                StopBeatButton.IsEnabled = false;
                PlayBeatButton.IsEnabled = !string.IsNullOrWhiteSpace(_currentBeatPath);
            }
        }


        // loading screen overlay
        private void SetLoading(bool isLoading, string message = "Generating...")
        {
            _loadingMessage = message;

            GenerateLyricsButton.IsEnabled = !isLoading;
            GenerateBeatButton.IsEnabled = !isLoading;

            if (isLoading)
            {
                LoadingOverlay.Visibility = Visibility.Visible;
                StartFakeLoading(message);
            }
            else
            {
                FinishFakeLoading();
            }
        }

        private void StartFakeLoading(string message)
        {
            _loadingTimer?.Stop();

            _fakeProgress = 0;
            LoadingBar.Value = 0;
            LoadingText.Text = message;
            LoadingPercentText.Text = "0%";

            _loadingTimer = new DispatcherTimer();
            _loadingTimer.Interval = TimeSpan.FromMilliseconds(300);
            _loadingTimer.Tick += LoadingTimer_Tick;
            _loadingTimer.Start();
        }

        private void LoadingTimer_Tick(object sender, object e)
        {
            // Slowly increase to 90%, then wait there
            if (_fakeProgress < 90)
            {
                _fakeProgress += 1;

                LoadingBar.Value = _fakeProgress;
                LoadingPercentText.Text = $"{_fakeProgress}%";

                if (_fakeProgress < 30)
                    LoadingText.Text = $"{_loadingMessage}";
                else if (_fakeProgress < 60)
                    LoadingText.Text = "Writing your lyrics...";
                else if (_fakeProgress < 85)
                    LoadingText.Text = "Polishing your rap...";
                else
                    LoadingText.Text = "Almost done...";
            }
        }

        private async void FinishFakeLoading()
        {
            _loadingTimer?.Stop();

            LoadingBar.Value = 100;
            LoadingPercentText.Text = "100%";
            LoadingText.Text = "Done!";

            await Task.Delay(300);

            LoadingOverlay.Visibility = Visibility.Collapsed;
        }



        // DTOs for deserializing responses
        private class LyricResponseDto
        {
            public List<string>? lines { get; set; }
        }

        private class BeatResponseDto
        {
            public string? wav_path { get; set; }
            public string? map_path { get; set; }
        }
        private void OnStartPerformanceClick(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            if (_currentLyrics == null || _currentLyrics.Count == 0)
            {
                LyricStatusTextBlock.Text = "Generate lyrics first.";
                return;
            }

            if (string.IsNullOrWhiteSpace(_currentBeatPath))
            {
                BeatStatusTextBlock.Text = "Generate a beat first.";
                return;
            }

            var args = new PerformanceArgs
            {
                Lines = _currentLyrics,
                Bpm = GetSelectedBpm(),
                WavPath = _currentBeatPath
            };

            Frame.Navigate(typeof(PerformancePage), args);
        }

        // for dev pre-prepped lyrics and beat
        private void OnDevOpenPerformanceClick(object sender, RoutedEventArgs e)
        {
            var testLines = new List<string>
            {
                "Dreams in the city lights",
                "Heartbeats sync with the night",
                "Step to the rhythm, breathe",
                "Let the words make you believe"
            };

            int bpm = 92;


            // sample beat file previously generated
            string installDir = Package.Current.InstalledLocation.Path;

            string wavPath = Path.Combine(
                installDir,
                "Backend",
                "assets",
                "beats",
                "generated_beat.wav"
            );

            
            //string wavPath = @"Backend\assets\beats\generated_beat.wav";

            Frame.Navigate(typeof(PerformancePage), new PerformanceArgs
            {
                Lines = testLines,
                Bpm = bpm,
                WavPath = wavPath
            });
        }



        // save state before leaving GeneratorPage
        protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);

            AppState.KeywordsText = KeywordsTextBox.Text;
            AppState.LengthSelectedIndex = LengthComboBox.SelectedIndex;
            AppState.TempoSelectedIndex = TempoComboBox.SelectedIndex;

            AppState.CurrentLyrics = new List<string>(_currentLyrics);
            AppState.CurrentBeatPath = _currentBeatPath;

            AppState.LyricsBoxText = LyricsOutputTextBox.Text;
        }



        protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            KeywordsTextBox.Text = AppState.KeywordsText;
            LengthComboBox.SelectedIndex = AppState.LengthSelectedIndex;
            TempoComboBox.SelectedIndex = AppState.TempoSelectedIndex;

            _currentLyrics = new List<string>(AppState.CurrentLyrics);
            _currentBeatPath = AppState.CurrentBeatPath;

            LyricsOutputTextBox.Text = AppState.LyricsBoxText;

            PlayBeatButton.IsEnabled = !string.IsNullOrWhiteSpace(_currentBeatPath);

            // optional: if you want “Start Performance” to work immediately after returning
            // (no other changes needed)
        }



    }
}
