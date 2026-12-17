using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinTweaker.Services;
using WinTweaker.ViewModels;

namespace WinTweaker.Views
{
    public sealed partial class OverclockingHelperPage : Page
    {
        private readonly OverclockingHelperViewModel _viewModel = new OverclockingHelperViewModel();

        public OverclockingHelperPage()
        {
            InitializeComponent();
            DataContext = _viewModel;
            Loaded += OnLoaded;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                // Reading the hardware details can take a few seconds, so do it off the UI thread.
                var data = await Task.Run(() => _viewModel.BuildToolListData());

                _viewModel.ApplyToolList(data.CpuSummary, data.GpuSummary, data.Cards);
                var loc = LocalizationService.Instance;
                if (!string.IsNullOrEmpty(_viewModel.CpuSummary))
                {
                    CpuSummaryText.Text = string.Format(loc["Overclock_CpuFormat"], _viewModel.CpuSummary);
                    HardwareSummaryPanel.Visibility = Visibility.Visible;
                }
                if (!string.IsNullOrEmpty(_viewModel.GpuSummary))
                {
                    GpuSummaryText.Text = string.Format(loc["Overclock_GpuFormat"], _viewModel.GpuSummary);
                    HardwareSummaryPanel.Visibility = Visibility.Visible;
                }
            }
            catch
            {
                // The suggestions are optional; the page stays usable without them.
            }
            finally
            {
                LoadingRing.IsActive = false;
                LoadingRing.Visibility = Visibility.Collapsed;
            }
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (Frame != null && Frame.CanGoBack)
                Frame.GoBack();
        }

        private async void ToolCard_OpenClick(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button)
                return;
            var card = (button.DataContext as ToolCardVm);
            try
            {
                if (card?.Definition != null)
                    await ToolLauncher.LaunchAsync(card.Definition);
            }
            catch
            {
                // Opening the web page is best-effort.
            }
        }
    }
}
