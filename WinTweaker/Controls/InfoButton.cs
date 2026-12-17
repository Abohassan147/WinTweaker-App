using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinTweaker.Services;

namespace WinTweaker.Controls
{
    /// <summary>
    /// Small round "?" button. Clicking (or hovering) shows a plain-language explanation.
    /// Usage: &lt;controls:InfoButton Title="..." Text="..." /&gt; (both accept {markup:Loc Key=...}).
    /// </summary>
    public sealed class InfoButton : Button
    {
        public static readonly DependencyProperty TextProperty =
            DependencyProperty.Register(nameof(Text), typeof(string), typeof(InfoButton), new PropertyMetadata(string.Empty, OnTextChanged));

        public static readonly DependencyProperty TitleProperty =
            DependencyProperty.Register(nameof(Title), typeof(string), typeof(InfoButton), new PropertyMetadata(string.Empty));

        /// <summary>The explanation shown in the popup. Line breaks are kept.</summary>
        public string Text
        {
            get => (string)GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        /// <summary>Optional bold heading of the popup.</summary>
        public string Title
        {
            get => (string)GetValue(TitleProperty);
            set => SetValue(TitleProperty, value);
        }

        public InfoButton()
        {
            Content = new FontIcon { Glyph = "\uE9CE", FontSize = 16 };
            Width = 30;
            Height = 30;
            MinWidth = 0;
            MinHeight = 0;
            Padding = new Thickness(0);
            CornerRadius = new CornerRadius(15);
            BorderThickness = new Thickness(0);
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            VerticalAlignment = VerticalAlignment.Center;
            Opacity = 0.75;
            AutomationProperties.SetName(this, "?");
            Click += (_, _) => ShowHelp();
        }

        private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is InfoButton b)
                b.Visibility = string.IsNullOrWhiteSpace(e.NewValue as string) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ShowHelp()
        {
            if (string.IsNullOrWhiteSpace(Text))
                return;

            var panel = new StackPanel { Spacing = 8, MaxWidth = 360 };
            if (!string.IsNullOrWhiteSpace(Title))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = Title,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    FontSize = 15,
                    TextWrapping = TextWrapping.WrapWholeWords
                });
            }
            panel.Children.Add(new TextBlock
            {
                Text = Text,
                TextWrapping = TextWrapping.WrapWholeWords,
                LineHeight = 22
            });
            panel.FlowDirection = LocalizationService.Instance.FlowDirection;

            var flyout = new Flyout { Content = panel };
            flyout.ShowAt(this);
        }
    }
}
