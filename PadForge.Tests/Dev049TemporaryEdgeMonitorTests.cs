using System;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public sealed class Dev049TemporaryEdgeMonitorTests(ITestOutputHelper output)
    {
        private static (int X, int Y) L(Gamepad gp) => (gp.ThumbLX, gp.ThumbLY);
        private static (int X, int Y) R(Gamepad gp) => (gp.ThumbRX, gp.ThumbRY);

        private static void Equal((int X, int Y) expected, (int X, int Y) actual, string label)
            => Assert.True(expected == actual, $"{label}: expected {expected}, got {actual} (signed 16-bit axes).");

        private static Gamepad Frame(int x, int y, int button, bool pressed)
        {
            var gp = new Gamepad
            {
                ThumbLX = (short)x, ThumbLY = (short)y,
                ThumbRX = (short)x, ThumbRY = (short)y
            };
            if (pressed)
            {
                if (button == (int)TemporaryEdgeButton.LeftTrigger)
                    gp.LeftTrigger = ushort.MaxValue;
                else if (button == (int)TemporaryEdgeButton.RightTrigger)
                    gp.RightTrigger = ushort.MaxValue;
                else
                    gp.Buttons = Gamepad.A;
            }
            return gp;
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(0, true)]
        [InlineData(12, false)]
        [InlineData(12, true)]
        [InlineData(13, false)]
        [InlineData(13, true)]
        public void TemporaryContactMatchesEquivalentPermanentModeAcrossAllCardinalsAndTriggerTypes(int button, bool baselineEnabled)
        {
            // Different baseline and temporary widths on purpose. In
            // particular, vertical ratios around 0.3 must stop snapping
            // while the temporary width is 20%, then snap again on expiry.
            string b = button.ToString(CultureInfo.InvariantCulture);
            var p = new PadSetting
            {
                LeftThumbPermanentEdgesEnabled = baselineEnabled ? "1" : "0",
                RightThumbPermanentEdgesEnabled = baselineEnabled ? "1" : "0",
                LeftThumbOuterWidthX = "10", RightThumbOuterWidthX = "10",
                LeftThumbOuterWidthY = "45", RightThumbOuterWidthY = "45",
                LeftThumbTemporaryEdgesEnabled = "1", RightThumbTemporaryEdgesEnabled = "1",
                LeftThumbTemporaryEdgeButton = b, RightThumbTemporaryEdgeButton = b,
                LeftThumbTemporaryWidthX = "38", RightThumbTemporaryWidthX = "38",
                LeftThumbTemporaryWidthY = "20", RightThumbTemporaryWidthY = "20",
                LeftThumbTemporaryDurationMs = "150", RightThumbTemporaryDurationMs = "150"
            };
            var permanentEquivalent = new PadSetting
            {
                LeftThumbPermanentEdgesEnabled = "1", RightThumbPermanentEdgesEnabled = "1",
                LeftThumbOuterWidthX = "38", RightThumbOuterWidthX = "38",
                LeftThumbOuterWidthY = "20", RightThumbOuterWidthY = "20"
            };
            int checks = 0;
            foreach (int sign in new[] { -1, 1 })
            foreach (int minorSign in new[] { -1, 1 })
            foreach (bool horizontal in new[] { true, false })
            {
                int end = sign < 0 ? short.MinValue : short.MaxValue;
                (int X, int Y) cardinal = horizontal ? (end, 0) : (0, end);
                // Explicit fixtures independent of the runtime geometry.
                // All near-edge ratios here are > 10%. The interior point
                // has radius < 1 and must be passed through in either mode.
                foreach (var sample in new[]
                {
                    (Name: "inside full-travel circle", Major: sign * 30000, Minor: minorSign * 5000,
                        Baseline: false, Temporary: false),
                    (Name: "at border in both vertical sectors", Major: end, Minor: minorSign * 5000,
                        Baseline: !horizontal, Temporary: true),
                    (Name: "at border in horizontal temporary / vertical baseline sector", Major: end, Minor: minorSign * 10000,
                        Baseline: !horizontal, Temporary: horizontal),
                    (Name: "at border outside both sectors", Major: end, Minor: minorSign * 18000,
                        Baseline: false, Temporary: false)
                })
                {
                    var input = Frame(horizontal ? sample.Major : sample.Minor,
                        horizontal ? sample.Minor : sample.Major, button, false);
                    var beforeExpected = baselineEnabled && sample.Baseline ? cardinal : L(input);
                    var activeExpected = sample.Temporary ? cardinal : L(input);
                    var session = new InputManager.StickTuningTestSession(p);
                    var equivalent = input;
                    InputManager.ApplyPadSettingTuningForTest(ref equivalent, permanentEquivalent);
                    Equal(activeExpected, L(equivalent), "Permanent reference: " + sample.Name);

                    foreach (var step in new[]
                    {
                        (Time: 0, Pressed: false, Active: false),
                        (Time: 10, Pressed: true, Active: true),
                        (Time: 11, Pressed: false, Active: true),
                        (Time: 159, Pressed: false, Active: true),
                        (Time: 160, Pressed: false, Active: false),
                        (Time: 161, Pressed: true, Active: true)
                    })
                    {
                        var frame = Frame(L(input).X, L(input).Y, button, step.Pressed);
                        var expected = step.Active ? activeExpected : beforeExpected;
                        string context = $"Button {button}, baseline {baselineEnabled}, {sample.Name}, input {L(input)}, t={step.Time}ms";
                        session.Apply(ref frame, step.Time, 1000);
                        Equal(expected, L(frame), "Left: " + context);
                        Equal(expected, R(frame), "Right: " + context);
                        Assert.Equal(step.Active ? 3 : 0, session.TemporaryEdgeMask);
                        checks += 2;
                    }
                }
            }
            output.WriteLine($"PASS: {checks} live-pipeline comparisons; temporary and equivalent permanent contact agree, release/expiry/retrigger preserve correct output.");
        }

        [Fact]
        public void TemporaryGuideUsesSameFilledFadeAndOnlyOpacityChangesWithActivation()
        {
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            var plot = Assert.Single(page.Descendants(), e => (string)e.Attribute("AutomationProperties.AutomationId") == "StickMonitorPlot");
            var permanent = Assert.Single(plot.Descendants(), e => (string)e.Attribute("Data") == "{Binding OuterEdgeRegionGeometry}");
            var temporary = Assert.Single(plot.Descendants(), e => (string)e.Attribute("Data") == "{Binding TemporaryEdgeRegionGeometry}");

            foreach (string attribute in new[] { "Fill", "OpacityMask", "Width", "Height", "Stretch" })
            {
                Assert.NotNull(permanent.Attribute(attribute));
                Assert.Equal((string)permanent.Attribute(attribute), (string)temporary.Attribute(attribute));
            }
            Assert.Equal("{DynamicResource DeadZoneFillBrush}", (string)temporary.Attribute("Fill"));
            Assert.Equal("{StaticResource OuterEdgeGuideFade}", (string)temporary.Attribute("OpacityMask"));
            Assert.Same(permanent.Parent, temporary.Parent);
            Assert.Same(temporary, permanent.ElementsAfterSelf().First());
            foreach (var path in new[] { permanent, temporary })
            {
                Assert.Null(path.Attribute("Stroke"));
                Assert.Null(path.Attribute("StrokeDashArray"));
                var trigger = Assert.Single(path.Descendants(), e => e.Name.LocalName == "DataTrigger");
                Assert.Equal("{Binding TemporaryEdgesActive}", (string)trigger.Attribute("Binding"));
                Assert.Equal("True", (string)trigger.Attribute("Value"));
                var setter = Assert.Single(trigger.Elements());
                Assert.Equal("Opacity", (string)setter.Attribute("Property"));
                Assert.Equal(ReferenceEquals(path, temporary) ? "1" : "0", (string)setter.Attribute("Value"));
                Assert.All(path.Descendants().Where(e => e.Name.LocalName == "Setter"),
                    e => Assert.Equal("Opacity", (string)e.Attribute("Property")));
            }
            output.WriteLine("PASS: both guides have identical fill, gradient and coordinates; temporary activation changes opacity only.");
        }

        [Fact]
        public void LiveMonitorLegendContainsNoTriggerDependentBindings()
        {
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            var pane = Assert.Single(page.Descendants(), e => (string)e.Attribute(xaml + "Name") == "StickLivePane");
            var legend = Assert.Single(pane.Descendants(), e => (string)e.Attribute("AutomationProperties.AutomationId") == "StickMonitorLegend");
            Assert.Equal("WrapPanel", legend.Name.LocalName);
            Assert.DoesNotContain(legend.DescendantsAndSelf(), e => e.Name.LocalName.EndsWith("Trigger", StringComparison.Ordinal));

            foreach (var attribute in legend.DescendantsAndSelf().SelectMany(e => e.Attributes()))
            {
                Assert.DoesNotContain("TemporaryEdgesActive", attribute.Value);
                Assert.DoesNotContain("TemporaryEdgesStatus", attribute.Value);
                Assert.DoesNotContain("PermanentEdgesStatus", attribute.Value);
                Assert.DoesNotContain("EffectiveOuterWidth", attribute.Value);
                if (attribute.Value.StartsWith("{Binding", StringComparison.Ordinal))
                {
                    // Localized static labels and configuration-only visibility are safe.
                    Assert.True(attribute.Value.StartsWith("{Binding VibeForge_", StringComparison.Ordinal)
                        || attribute.Value.StartsWith("{Binding HasPermanentEdgeRegion,", StringComparison.Ordinal)
                        || attribute.Value.StartsWith("{Binding TemporaryEdgesEnabled,", StringComparison.Ordinal)
                        || attribute.Value.StartsWith("{Binding DiagonalStabilityActive,", StringComparison.Ordinal),
                        $"Unexpected live binding in the stable legend: {attribute.Value}");
                }
            }

            // Status remains available in settings, but not inside the monitor.
            Assert.Contains(page.Descendants(), e => (string)e.Attribute("Text") == "{Binding TemporaryEdgesStatus}");
            Assert.DoesNotContain(pane.Descendants(), e => (string)e.Attribute("Text") == "{Binding TemporaryEdgesStatus}");
            output.WriteLine("PASS: legend contains only static labels and configuration visibility; no state-dependent reflow on a button press.");
        }
    }
}
