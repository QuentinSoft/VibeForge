using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PadForge.Controls;
using PadForge.Services;
using PadForge.ViewModels;
using PadForge.Views;
using Xunit;

namespace PadForge.Tests
{
    /// <summary>
    /// The Profiles page made under the app's own resources (#574, the
    /// world-class pass), where ProfilesPageTests reads its markup: the
    /// starter tiles add their profile, once for a double click, the active
    /// card alone is lit, and the cards, the drop tile and the starter tiles
    /// stand where the board and the narrower windows put them.
    /// </summary>
    [Collection("WpfApplicationSingleton")]
    public class ProfilesPageMadeTests
    {
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) yield return match;
                foreach (var below in Descendants<T>(child)) yield return below;
            }
        }

        private static void Lay(FrameworkElement page, double width)
        {
            page.Measure(new Size(width, 2400));
            page.Arrange(new Rect(0, 0, width, 2400));
            page.UpdateLayout();
        }

        /// <summary>An element's place on the page.</summary>
        private static Rect On(FrameworkElement page, FrameworkElement part)
            => part.TransformToAncestor(page).TransformBounds(new Rect(part.RenderSize));

        private static ProfileListItem Profile(string id, string name, bool active = false)
        {
            var item = new ProfileListItem { Id = id, Name = name, IsActive = active };
            item.SetTopology(new[] { true }, new[] { 0 });
            return item;
        }

        [Fact]
        public void TheActiveCardAlone_IsLit_AndTheTilesStandWhereTheBoardPutsThem()
        {
            PageRenderDumpPages.WithApp((app, dispatcher) =>
            {
                var vm = new SettingsViewModel();
                var standard = Profile(ProfileListItem.DefaultProfileId, "Default", active: true);
                var wheel = Profile("forza-wheel", "Forza Wheel");
                vm.ProfileItems.Add(standard);
                vm.ProfileItems.Add(wheel);
                var page = new ProfilesPage { DataContext = vm };

                // The board's page: 1176 wide with gutters of 36, so two
                // columns of the cards' grid and four starter tiles. Two
                // cards fill a line, and the drop tile starts the next one
                // at a card's size: a column wide and the board's 190 tall.
                Lay(page, 1176);
                double inner = 1176 - 72, column = (inner - 16) / 2;
                var cards = Descendants<Border>(page).Where(b => b.Name == "ProfileCard").ToList();
                Assert.Equal(2, cards.Count);
                var drop = (FrameworkElement)page.FindName("DropTile");
                Assert.Equal(36, On(page, cards[0]).X, 3);
                Assert.Equal(column, cards[0].ActualWidth, 3);
                Assert.Equal(36 + column + 16, On(page, cards[1]).X, 3);
                Assert.Equal(On(page, cards[0]).Y, On(page, cards[1]).Y, 3);
                Assert.Equal(36, On(page, drop).X, 3);
                Assert.Equal(column, drop.ActualWidth, 3);
                Assert.Equal(On(page, cards[0]).Bottom + 16, On(page, drop).Y, 3);
                Assert.Equal(190, drop.ActualHeight, 3);

                // The active card's light is on and its wash shows. The other
                // card has neither.
                var lights = cards.Select(c => Descendants<Halo>(c).Single(h => h.Name == "ActiveLight")).ToList();
                var washes = cards.Select(c => Descendants<Border>(c).Single(b => b.Name == "ActiveWash")).ToList();
                Assert.True(lights[0].IsLit);
                Assert.False(lights[1].IsLit);
                Assert.Equal(Visibility.Visible, washes[0].Visibility);
                Assert.Equal(Visibility.Collapsed, washes[1].Visibility);
                wheel.IsActive = true;
                standard.IsActive = false;
                Assert.False(lights[0].IsLit);
                Assert.True(lights[1].IsLit);
                wheel.IsActive = false;
                standard.IsActive = true;

                Assert.Null(page.FindName("StarterTiles"));

                // One profile: the drop tile stands beside its card, as
                // the board draws it, as wide and as tall as the card.
                vm.ProfileItems.Remove(wheel);
                Lay(page, 1176);
                var only = Descendants<Border>(page).Single(b => b.Name == "ProfileCard");
                Assert.Equal(36 + column + 16, On(page, drop).X, 3);
                Assert.Equal(column, drop.ActualWidth, 3);
                Assert.Equal(On(page, only).Y, On(page, drop).Y, 3);
                Assert.Equal(only.ActualHeight, drop.ActualHeight, 3);
                vm.ProfileItems.Add(wheel);

                // The window's own 1100: the page is 836 wide, which is one
                // column of cards. The cards stand one under the other, the
                // drop tile under them at a card's size, and the starter
                // tiles two and two.
                Lay(page, 836);
                inner = 836 - 72;
                cards = Descendants<Border>(page).Where(b => b.Name == "ProfileCard").ToList();
                Assert.Equal(inner, cards[0].ActualWidth, 3);
                Assert.Equal(On(page, cards[0]).Bottom + 16, On(page, cards[1]).Y, 3);
                Assert.Equal(36, On(page, drop).X, 3);
                Assert.Equal(inner, drop.ActualWidth, 3);
                Assert.Equal(On(page, cards[1]).Bottom + 16, On(page, drop).Y, 3);
                Assert.Equal(190, drop.ActualHeight, 3);
            }, TimeSpan.FromMinutes(2), "the Profiles layout test timed out");
        }
    }
}
