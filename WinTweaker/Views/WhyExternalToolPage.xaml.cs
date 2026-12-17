using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WinTweaker.Views
{
    public sealed partial class WhyExternalToolPage : Page
    {
        public WhyExternalToolPage()
        {
            InitializeComponent();
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (Frame != null && Frame.CanGoBack)
                Frame.GoBack();
        }
    }
}
