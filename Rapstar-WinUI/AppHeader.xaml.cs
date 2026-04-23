using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;

namespace Rapstar_WinUI
{
    public sealed partial class AppHeader : UserControl
    {
        public AppHeader()
        {
            this.InitializeComponent();
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            var frame = GetHostFrame();
            if (frame != null && frame.CanGoBack)
            {
                frame.GoBack();
            }
        }

        private async void AboutButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new ContentDialog
            {
                Title = "About Rapstar",
                Content = "Developed by Ashley Tam, supervised by Prof Dean Mohamedally and MotionInput Games Ltd. University College London and MotionInput Games Ltd. (c) 2026",
                CloseButtonText = "Close",
                XamlRoot = this.XamlRoot
            };

            await dlg.ShowAsync();
        }

        private async void UserGuideButton_Click(object sender, RoutedEventArgs e)
        {
            var scrollViewer = new ScrollViewer
            {
                MaxHeight = 500,
                Content = new TextBlock
                {
                    Width = 520,
                    TextWrapping = TextWrapping.Wrap,
                    Text =
@"Welcome to Rapstar

Rapstar helps you create lyrics, generate a beat, and perform your rap.

1. Lyric Generation
Enter keywords to include in your rap.
Choose your rap length.
Generate lyrics.
You can edit the lyrics afterwards to personalise them.

2. Beat Generation
Choose your beat tempo.
Generate a beat to match your lyrics.

3. Performance Mode
Press Start Rapping to begin.
Choose a mode:
- Normal: plays the beat 
- Record my voice: plays the beat and records your performance
- Use AI voice: plays the beat and reads the lyrics aloud

You can also adjust font size, text colour, highlight colour, and the dyslexia-friendly font.

4. Recording
If you record your performance, the app will let you save the recording when it finishes or stops.

5. Tips
Use simple prompts at first.
Edit your lyrics before performing.
Choose settings that make the lyrics easy to read."
                }
            };

            var dlg = new ContentDialog
            {
                Title = "User Guide",
                Content = scrollViewer,
                CloseButtonText = "Close",
                XamlRoot = this.XamlRoot
            };

            await dlg.ShowAsync();
        }

        private Frame? GetHostFrame()
        {
            DependencyObject? current = this;

            while (current != null)
            {
                if (current is Frame frame)
                    return frame;

                current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current);
            }

            return null;
        }
    }
}