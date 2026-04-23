using Microsoft.UI.Xaml;
using System;
using System.Diagnostics;
using System.IO;
using Windows.ApplicationModel;

namespace Rapstar_WinUI
{
    public partial class App : Application
    {
        private Window? _window;
        public static Window? MainWindow { get; private set; }

        private Process? _backendProcess;
        public AppState State { get; } = new AppState();


        public App()
        {
            this.InitializeComponent();
        }

        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            StartBackend();

            _window = new MainWindow();
            MainWindow = _window;
            _window.Closed += OnWindowClosed;
            _window.Activate();
        }

        private void StartBackend()
        {
            try
            {
                // For packaged app: installed location
                string installDir = Package.Current.InstalledLocation.Path;
                string backendExe = Path.Combine(installDir, "Backend", "rapstar-backend.exe");

                if (!File.Exists(backendExe))
                {
                    Debug.WriteLine("Backend EXE not found at: " + backendExe);
                    return;
                }

                var psi = new ProcessStartInfo
                {
                    FileName = backendExe,
                    WorkingDirectory = Path.GetDirectoryName(backendExe),
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                _backendProcess = Process.Start(psi);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to start backend: " + ex);
            }
        }

        private void OnWindowClosed(object sender, WindowEventArgs args)
        {
            try
            {
                if (_backendProcess != null && !_backendProcess.HasExited)
                {
                    _backendProcess.Kill();
                    _backendProcess.Dispose();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Error stopping backend: " + ex);
            }
            finally
            {
                _backendProcess = null;
                MainWindow = null;
                _window = null;
            }
        }
    }
}
