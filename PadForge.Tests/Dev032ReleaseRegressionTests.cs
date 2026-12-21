using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using Xunit;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public class Dev032ReleaseRegressionTests
    {
        private static PadSetting CombinedProfile() => new()
        {
            LeftThumbDeadZoneShape = ((int)DeadZoneShape.Axial).ToString(),
            LeftThumbDeadZoneX = "5", LeftThumbDeadZoneY = "7",
            LeftThumbOutputShape = ((int)StickOutputShape.VerticalHybrid).ToString(),
            LeftThumbHybridStrength = "85",
            LeftThumbHybridSideAngle = "23",
            LeftThumbHybridExpansionStart = "40",
            LeftThumbOuterWidthX = "12", LeftThumbOuterWidthY = "15",
            LeftThumbTemporaryEdgesEnabled = "1", LeftThumbTemporaryEdgeButton = "0",
            LeftThumbTemporaryWidthX = "40", LeftThumbTemporaryWidthY = "25",
            LeftThumbTemporaryDurationMs = "150",
            RightThumbDeadZoneShape = ((int)DeadZoneShape.ScaledRadial).ToString(),
            RightThumbDeadZoneX = "4", RightThumbDeadZoneY = "4",
            RightThumbOuterWidthX = "10", RightThumbOuterWidthY = "9",
            RightThumbTemporaryEdgesEnabled = "1", RightThumbTemporaryEdgeButton = "1",
            RightThumbTemporaryWidthX = "30", RightThumbTemporaryWidthY = "35",
            RightThumbTemporaryDurationMs = "120",
        };

        [Fact]
        public void TemporaryEdgeWindowsComposeWithBaseProfileAndNeverModifyButtons()
        {
            var profile = CombinedProfile();
            var session = new InputManager.StickTuningTestSession(profile);
            var alternatives = new PadSetting[4];
            for (int mask = 0; mask < alternatives.Length; mask++)
            {
                var copy = profile.CloneDeep();
                copy.LeftThumbTemporaryEdgesEnabled = copy.RightThumbTemporaryEdgesEnabled = "0";
                if ((mask & 1) != 0)
                {
                    copy.LeftThumbOuterWidthX = copy.LeftThumbTemporaryWidthX;
                    copy.LeftThumbOuterWidthY = copy.LeftThumbTemporaryWidthY;
                }
                if ((mask & 2) != 0)
                {
                    copy.RightThumbOuterWidthX = copy.RightThumbTemporaryWidthX;
                    copy.RightThumbOuterWidthY = copy.RightThumbTemporaryWidthY;
                }
                alternatives[mask] = copy;
            }

            // New, independently timed press edges every 256 ms. Every mask
            // appears, including the overlapping interval and expiry on a held input.
            var random = new Random(32);
            int masksSeen = 0;
            for (int t = 0; t < 4096; t++)
            {
                int phase = t % 256;
                ushort buttons = (ushort)(Gamepad.X | (phase is >= 1 and < 190 ? Gamepad.A : 0)
                    | (phase is >= 65 and < 210 ? Gamepad.B : 0));
                var raw = new Gamepad
                {
                    ThumbLX = (short)random.Next(-32768, 32768),
                    ThumbLY = (short)random.Next(-32768, 32768),
                    ThumbRX = (short)random.Next(-32768, 32768),
                    ThumbRY = (short)random.Next(-32768, 32768),
                    LeftTrigger = (ushort)random.Next(65536),
                    RightTrigger = (ushort)random.Next(65536),
                    Buttons = buttons,
                };
                int mask = (phase is >= 1 and < 151 ? 1 : 0)
                    | (phase is >= 65 and < 185 ? 2 : 0);
                masksSeen |= 1 << mask;
                var expected = raw;
                InputManager.ApplyPadSettingTuningForTest(ref expected, alternatives[mask]);
                var actual = raw;
                session.Apply(ref actual, t, 1000);
                Assert.Equal(mask, session.TemporaryEdgeMask);
                Assert.Equal(expected, actual);
                Assert.Equal(raw.Buttons, actual.Buttons);
                Assert.Equal(raw.LeftTrigger, actual.LeftTrigger);
                Assert.Equal(raw.RightTrigger, actual.RightTrigger);
            }
            Assert.Equal(0b1111, masksSeen);
        }

        [Fact]
        public void StatefulPipelineRefreshesCompiledTuningOnLiveEdits()
        {
            var profile = new PadSetting
            {
                LeftThumbTemporaryEdgesEnabled = "1",
                LeftThumbTemporaryWidthX = "40",
                LeftThumbTemporaryDurationMs = "150",
            };
            var session = new InputManager.StickTuningTestSession(profile);
            var raw = new Gamepad { ThumbLX = 32750, ThumbLY = 3000, ThumbRX = -20000, ThumbRY = 10000 };
            var actual = raw;
            session.Apply(ref actual, 0, 1000);
            Assert.Equal(raw, actual);

            actual = raw;
            actual.Buttons = Gamepad.A;
            session.Apply(ref actual, 1, 1000);
            Assert.Equal(1, session.TemporaryEdgeMask);

            // Edit while the button is still held. Changed options cancel the
            // old window; max output and the base shape must use the new revision.
            profile.LeftThumbTemporaryWidthX = "20";
            profile.LeftThumbMaxOutput = "50";
            profile.LeftThumbOutputShape = ((int)StickOutputShape.Circle).ToString();
            actual = raw;
            actual.Buttons = Gamepad.A;
            var expected = actual;
            InputManager.ApplyPadSettingTuningForTest(ref expected, profile);
            session.Apply(ref actual, 2, 1000);
            Assert.Equal(0, session.TemporaryEdgeMask);
            Assert.Equal(expected, actual);

            actual = raw;
            session.Apply(ref actual, 3, 1000);
            actual = raw;
            actual.Buttons = Gamepad.A;
            session.Apply(ref actual, 4, 1000);
            Assert.Equal(1, session.TemporaryEdgeMask);

            profile.LeftThumbTemporaryEdgesEnabled = "0";
            actual = raw;
            actual.Buttons = Gamepad.A;
            expected = actual;
            InputManager.ApplyPadSettingTuningForTest(ref expected, profile);
            session.Apply(ref actual, 5, 1000);
            Assert.Equal(0, session.TemporaryEdgeMask);
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void ReleaseScriptCannotPackageBeforeValidation()
        {
            string release = ExtrasPageTests.RepoText("tools", "release-vibeforge.ps1");
            int validation = release.IndexOf("& $validate", StringComparison.Ordinal);
            int packaging = release.IndexOf("& $package", StringComparison.Ordinal);
            Assert.True(validation >= 0 && packaging > validation);
            Assert.Contains("$ErrorActionPreference = 'Stop'", release);
            Assert.DoesNotContain("-SkipBenchmark", release);
            Assert.DoesNotContain("-NoBuild", release);

            string script = ExtrasPageTests.RepoText("tools", "package-vibeforge.ps1");
            Assert.Contains("Get-FileHash", script);
            Assert.Contains("Assert-LauncherArchitecture", script);
            Assert.Contains("LICENSE.txt", script);
        }
    }
}
