using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PadForge.Common;
using PadForge.Services;
using PadForge.ViewModels;
using Strings = PadForge.Resources.Strings.Strings;

namespace PadForge.Views
{
    /// <summary>VibeForge's overview, upstream attribution and searchable dependency credits.</summary>
    public partial class AboutPage : UserControl
    {
        /// <summary>The rows the credits show while the list is folded.</summary>
        internal const int FirstCredits = 5;

        /// <summary>Whether Show All Credits has opened the list. It lasts
        /// as long as the page.</summary>
        private bool _creditsOpen;

        public AboutPage()
        {
            InitializeComponent();
            ApplyCreditsView();
            // Weak events: the page can be collected while subscribed.
            Strings.CultureChanged += ApplyCreditsView;
        }

        // The shell owns navigation; these actions only request a local Settings group.
        public event EventHandler<SettingsGroup> SettingsGroupRequested;

        private void OpenGuide_Click(object sender, RoutedEventArgs e)
            => SettingsGroupRequested?.Invoke(this, SettingsGroup.Guide);

        private void OpenData_Click(object sender, RoutedEventArgs e)
            => SettingsGroupRequested?.Invoke(this, SettingsGroup.Data);

        private void GitHub_Click(object sender, RoutedEventArgs e) => Open("https://github.com/" + UpdateService.Repo);

        /// <summary>Opens a web page in the browser. With no program
        /// registered for web pages the click does nothing.</summary>
        private static void Open(string url) => ShellLaunch.TryStart(new ProcessStartInfo(url) { UseShellExecute = true }, out _);

        private void ShowAllCredits_Click(object sender, RoutedEventArgs e)
        {
            _creditsOpen = !_creditsOpen;
            ApplyCreditsView();
        }

        private void CreditsSearch_TextChanged(object sender, RoutedEventArgs e) => ApplyCreditsView();

        /// <summary>Shows the credits the field and Show All Credits ask
        /// for. With a query, every row whose name, description or license
        /// holds it shows, the button's row hides, and a line says so when
        /// no row does. Without one, the first five rows show, or every row
        /// while the list is open, over the button that opens or folds
        /// it.</summary>
        internal void ApplyCreditsView()
        {
            string query = (CreditsSearch.Text ?? string.Empty).Trim();
            bool filtering = query.Length > 0;
            int shown = 0;
            for (int i = 0; i < CreditsList.Children.Count; i++)
            {
                var row = CreditsList.Children[i];
                bool show = filtering ? Holds(row, query) : _creditsOpen || i < FirstCredits;
                row.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show) shown++;
            }

            ShowAllCreditsRow.Visibility = filtering ? Visibility.Collapsed : Visibility.Visible;
            ShowAllCreditsButton.Content = _creditsOpen ? Strings.Instance.About_ShowFewerCredits : Strings.Instance.About_ShowAllCredits;

            bool none = filtering && shown == 0;
            NoCreditMatch.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
            BidiText.SetText(NoCreditMatchText, none
                ? string.Format(CultureInfo.CurrentCulture, Strings.Instance.About_NoCreditMatch_Format, query)
                : string.Empty);
        }

        /// <summary>Whether a text of the row, its name, its description or
        /// its license, holds the query.</summary>
        private static bool Holds(DependencyObject row, string query)
        {
            foreach (object child in LogicalTreeHelper.GetChildren(row))
            {
                if (child is TextBlock text)
                {
                    if (TextMatch.Contains(BidiText.GetText(text), query)) return true;
                }
                else if (child is DependencyObject inner && Holds(inner, query))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
