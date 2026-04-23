using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Rapstar_WinUI
{
    public sealed partial class TitlePage : Page
    {
        public TitlePage()
        {
            this.InitializeComponent();
        }

        private void GoToGenerator()
        {
            Frame.Navigate(typeof(GeneratorPage));
        }

        // Tapped works for touch / mouse click
        private void Root_Tapped(object sender, TappedRoutedEventArgs e) => GoToGenerator();

        // PointerPressed helps ensure it reacts instantly
        private void Root_PointerPressed(object sender, PointerRoutedEventArgs e) => GoToGenerator();

        private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Space)
            {
                e.Handled = true;
                GoToGenerator();
            }
        }

    }
}