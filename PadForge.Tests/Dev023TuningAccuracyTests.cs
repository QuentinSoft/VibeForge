using System;
using PadForge.Common;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.ViewModels;
using Xunit;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public class Dev023TuningAccuracyTests
    {
        [Theory]
        [InlineData("0")]
        [InlineData("0,0;1,1")]
        [InlineData("0.000,0.000;1.000,1.000")]
        [InlineData("0,0;0.25,0.25;0.5,0.5;1,1")]
        [InlineData("0.4")]
        public void IdentityCurveNeverBuildsAnInterpolationTable(string curve)
        {
            Assert.Null(CurveLut.GetOrBuild(curve));
            Assert.Null(RadialResponseCurve.GetLut(curve));
            Assert.True(CurveLut.IsLinear(curve));
        }

        [Theory]
        [InlineData("0,0;0.5,0.5001;1,1")]
        [InlineData("0,0.001;1,1")]
        [InlineData("0,0;1,0.999")]
        public void NearLinearButAuthoredCurvesAreNotDiscarded(string curve)
        {
            Assert.NotNull(CurveLut.GetOrBuild(curve));
            Assert.False(CurveLut.IsLinear(curve));
        }

        [Fact]
        public void LiveDraftLutMatchesCommittedSpline()
        {
            const string text = "0,0;0.3,0.15;0.7,0.8;1,1";
            var cached = CurveLut.GetOrBuild(text);
            var draft = CurveLut.BuildUncached(CurveLut.Parse(text));
            Assert.NotNull(draft);
            Assert.Equal(cached, draft);
            Assert.Null(CurveLut.BuildUncached(CurveLut.Parse("0,0;0.5,0.5;1,1")));
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial)]
        [InlineData(DeadZoneShape.Radial)]
        [InlineData(DeadZoneShape.ScaledRadial)]
        [InlineData(DeadZoneShape.SlopedAxial)]
        [InlineData(DeadZoneShape.SlopedScaledAxial)]
        [InlineData(DeadZoneShape.Hybrid)]
        [InlineData(DeadZoneShape.Square)]
        [InlineData(DeadZoneShape.DiagonalCross)]
        public void LinearNeutralConfigurationIsAnExactSignedShortPassthrough(DeadZoneShape shape)
        {
            var ps = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)shape).ToString(),
                RightThumbDeadZoneShape = ((int)shape).ToString(),
                LeftThumbSensitivityCurveX = "0,0;0.5,0.5;1,1",
                LeftThumbSensitivityCurveY = "0.000,0.000;1.000,1.000",
                RightThumbCurveMode = "1",
                RightThumbRadialCurve = "0,0;0.25,0.25;1,1",
                LeftTriggerSensitivityCurve = "0,0;1,1",
                RightTriggerSensitivityCurve = "0,0;0.5,0.5;1,1",
                LeftThumbAxisGainX = "100.00",
                RightThumbAxisGainY = "100.00"
            };
            short[] values = { short.MinValue, -32767, -23170, -16384, -1, 0, 1, 42,
                8192, 16384, 23170, 32766, short.MaxValue };
            foreach (short x in values)
            foreach (short y in values)
            {
                var raw = new Gamepad
                {
                    ThumbLX = x, ThumbLY = y, ThumbRX = y, ThumbRY = x,
                    LeftTrigger = (ushort)(x - short.MinValue),
                    RightTrigger = (ushort)(y - short.MinValue), Buttons = Gamepad.A
                };
                var actual = raw;
                InputManager.ApplyPadSettingTuningForTest(ref actual, ps);
                Assert.Equal(raw, actual);
            }
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial)]
        [InlineData(DeadZoneShape.Radial)]
        [InlineData(DeadZoneShape.ScaledRadial)]
        [InlineData(DeadZoneShape.SlopedAxial)]
        [InlineData(DeadZoneShape.SlopedScaledAxial)]
        [InlineData(DeadZoneShape.Hybrid)]
        [InlineData(DeadZoneShape.Square)]
        [InlineData(DeadZoneShape.DiagonalCross)]
        public void LinearCurveModesAgreeEvenWithAsymmetricDeadzoneAndRanges(DeadZoneShape shape)
        {
            var axis = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)shape).ToString(),
                LeftThumbDeadZoneX = "15", LeftThumbDeadZoneY = "23.5",
                LeftThumbAntiDeadZoneX = "8", LeftThumbAntiDeadZoneY = "10",
                LeftThumbMaxRangeX = "90", LeftThumbMaxRangeXNeg = "80",
                LeftThumbMaxRangeY = "75", LeftThumbMaxRangeYNeg = "95",
                LeftThumbSensitivityCurveX = "0,0;1,1",
                LeftThumbSensitivityCurveY = "0.000,0.000;1.000,1.000",
                LeftThumbRadialCurve = "0,0;0.5,0.2;1,1" // inactive
            };
            var radial = axis.CloneDeep();
            radial.LeftThumbCurveMode = "1";
            radial.LeftThumbRadialCurve = "0,0;0.5,0.5;1,1";
            radial.LeftThumbSensitivityCurveX = "0,0;0.5,0.8;1,1"; // inactive
            radial.LeftThumbSensitivityCurveY = "0,0;0.5,0.8;1,1";
            var random = new Random(23);
            for (int i = 0; i < 2048; i++)
            {
                var a = new Gamepad
                {
                    ThumbLX = (short)random.Next(-32768, 32768),
                    ThumbLY = (short)random.Next(-32768, 32768)
                };
                var b = a;
                InputManager.ApplyPadSettingTuningForTest(ref a, axis);
                InputManager.ApplyPadSettingTuningForTest(ref b, radial);
                Assert.Equal(a, b);
            }
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial)]
        [InlineData(DeadZoneShape.Radial)]
        [InlineData(DeadZoneShape.ScaledRadial)]
        public void ExactInnerBoundaryDoesNotOpenWithAntiDeadzone(DeadZoneShape shape)
        {
            var curve = CurveLut.GetOrBuild("0,0.3;1,1");
            foreach (short sample in new short[] { -8192, 8192 })
            {
                short x = sample, y = 0;
                InputManager.ApplyDeadZoneForTest(ref x, ref y, 25, 25, 50, 50, 0,
                    100, 100, 100, 100, curve, curve, shape);
                Assert.Equal((short)0, x);
                Assert.Equal((short)0, y);
            }
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial)]
        [InlineData(DeadZoneShape.Radial)]
        [InlineData(DeadZoneShape.ScaledRadial)]
        public void FullCardinalTravelReachesBothEndpointsOrClosesAt100Percent(DeadZoneShape shape)
        {
            foreach (short endpoint in new[] { short.MinValue, short.MaxValue })
            {
                short x = endpoint, y = 0;
                InputManager.ApplyDeadZoneForTest(ref x, ref y, 25, 25, 0, 0, 0,
                    100, 100, 100, 100, null, null, shape);
                Assert.Equal(endpoint, x);
                Assert.Equal((short)0, y);

                x = endpoint;
                InputManager.ApplyDeadZoneForTest(ref x, ref y, 100, 100, 50, 50, 0,
                    100, 100, 100, 100, null, null, shape);
                Assert.Equal((short)0, x);
                Assert.Equal((short)0, y);
            }
        }

        [Fact]
        public void FullyClosedTriggerDoesNotEmitAntiDeadzoneOrCustomCurveEndpoint()
        {
            var lut = CurveLut.GetOrBuild("0,0.5;1,1");
            Assert.Equal((ushort)0, InputManager.ApplyTriggerDeadZone(ushort.MaxValue, 100, 50, 100, lut));
        }

        [Fact]
        public void LinearBlendCannotChangeOutputWhenFloorIsDisabled()
        {
            var random = new Random(2301);
            for (int i = 0; i < 2048; i++)
            {
                short x = (short)random.Next(-32768, 32768);
                short y = (short)random.Next(-32768, 32768);
                short a = x, b = y;
                InputManager.ApplyDeadZoneForTest(ref x, ref y, 15, 15, 0, 0, 0,
                    100, 100, 100, 100, null, null, DeadZoneShape.ScaledRadial);
                InputManager.ApplyDeadZoneForTest(ref a, ref b, 15, 15, 0, 0, 37,
                    100, 100, 100, 100, null, null, DeadZoneShape.ScaledRadial);
                Assert.Equal((x, y), (a, b));
            }
        }

        [Theory]
        [InlineData(short.MinValue, 0.0)]
        [InlineData((short)0, 0.5)]
        [InlineData(short.MaxValue, 1.0)]
        public void PlotPositionsHaveExactCenterAndEndpoints(short value, double expected)
            => Assert.Equal(expected, PadViewModel.StickPlotPosition(value));

        [Fact]
        public void XboxYEncodingRoundTripsTheEntireSigned16BitRange()
        {
            // Expected 16-bit unsigned HID word, and the inverse Y sign
            // convention. This checks our encoding math, not a live driver.
            for (int value = short.MinValue; value <= short.MaxValue; value++)
            {
                float normalized = HMaestroVirtualController.EncodeStickY((short)value, VirtualControllerType.Xbox);
                Assert.InRange(normalized, 0f, 1f);
                int encoded = (int)MathF.Round(normalized * 65535f);
                Assert.Equal(32767 - value, encoded);
                Assert.Equal(value, 32767 - encoded);
            }

            Assert.Equal(32767f / 65535f, HMaestroVirtualController.EncodeStickY(0, VirtualControllerType.Xbox));
            Assert.Equal(0f, HMaestroVirtualController.EncodeStickY(short.MaxValue, VirtualControllerType.Xbox));
            Assert.Equal(1f, HMaestroVirtualController.EncodeStickY(short.MinValue, VirtualControllerType.Xbox));
        }

        [Theory]
        [InlineData(VirtualControllerType.PlayStation)]
        [InlineData(VirtualControllerType.Extended)]
        public void XboxYCorrectionDoesNotChangeOtherControllerFamilies(VirtualControllerType type)
        {
            foreach (short value in new short[] { short.MinValue, -1, 0, 1, short.MaxValue })
                Assert.Equal((32768f - value) / 65535f, HMaestroVirtualController.EncodeStickY(value, type));
        }

        [Theory]
        [InlineData(-32750, 3000, true)]
        [InlineData(32750, -3000, true)]
        [InlineData(3000, -32750, false)]
        [InlineData(-3000, 32750, false)]
        public void FullTravelOuterEdgeCoreProducesExactCardinalCommandsOnBothSticks(int x, int y, bool horizontal)
        {
            var ps = new PadSetting
            {
                LeftThumbOuterWidthX = "40", LeftThumbOuterWidthY = "40",
                RightThumbOuterWidthX = "40", RightThumbOuterWidthY = "40"
            };
            var gp = new Gamepad
            {
                ThumbLX = (short)x, ThumbLY = (short)y,
                ThumbRX = (short)x, ThumbRY = (short)y
            };
            InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
            short expectedMajor = (horizontal ? x : y) < 0 ? short.MinValue : short.MaxValue;
            Assert.Equal(horizontal ? expectedMajor : (short)0, gp.ThumbLX);
            Assert.Equal(horizontal ? (short)0 : expectedMajor, gp.ThumbLY);
            Assert.Equal(gp.ThumbLX, gp.ThumbRX);
            Assert.Equal(gp.ThumbLY, gp.ThumbRY);
        }

        [Theory]
        [InlineData(VirtualControllerType.Xbox)]
        [InlineData(VirtualControllerType.PlayStation)]
        public void StickMonitorPrefersCombinedCommandButKeepsSelectedRawInputAndTriggerPreview(VirtualControllerType outputType)
        {
            var pad = new PadViewModel(0) { OutputType = outputType, LinkStickTuning = false };
            var raw = new Gamepad { ThumbLX = -30000, ThumbLY = 500, ThumbRX = 700, ThumbRY = 29000 };
            var assignment = new Gamepad { ThumbLX = -27000, ThumbLY = 0, ThumbRX = 0, ThumbRY = 28000, LeftTrigger = 12345 };
            var combined = new Gamepad { ThumbLX = -27000, ThumbLY = 321, ThumbRX = 456, ThumbRY = 28000, LeftTrigger = 50000 };
            pad.UpdateDeviceState(raw, assignment, combinedStickOutput: combined);

            Assert.Equal(raw.ThumbLX, pad.StickConfigs[0].HardwareRawX);
            Assert.Equal(raw.ThumbLY, pad.StickConfigs[0].HardwareRawY);
            Assert.Equal(raw.ThumbRX, pad.StickConfigs[1].HardwareRawX);
            Assert.Equal(raw.ThumbRY, pad.StickConfigs[1].HardwareRawY);
            Assert.Equal(combined.ThumbLX, pad.StickConfigs[0].RawX);
            Assert.Equal(combined.ThumbLY, pad.StickConfigs[0].RawY);
            Assert.Equal(combined.ThumbRX, pad.StickConfigs[1].RawX);
            Assert.Equal(combined.ThumbRY, pad.StickConfigs[1].RawY);
            Assert.Equal(1.0 - PadViewModel.StickPlotPosition(321), pad.StickConfigs[0].LiveY);
            Assert.Equal(assignment.LeftTrigger / 65535.0, pad.TriggerConfigs[0].LiveValue);

            // Without a combined command the existing per-assignment and
            // mathematical fallback behaviors remain available.
            pad.UpdateDeviceState(raw, assignment);
            Assert.Equal((short)0, pad.StickConfigs[0].RawY);
            Assert.Equal((short)0, pad.StickConfigs[1].RawX);
        }

        [Fact]
        public void ActiveGamepadMonitorGetsSlotCommandAtItsCallSite()
        {
            var service = ExtrasPageTests.RepoText("PadForge.App", "Services", "InputService.cs");
            Assert.Contains("Gamepad? combinedStickOutput = _inputManager.IsRunning", service);
            Assert.Contains("is VirtualControllerType.Xbox or VirtualControllerType.PlayStation", service);
            Assert.Contains("edgeMask, combinedStickOutput, monitorOnly: monitorOnly);", service);
        }

        [Fact]
        public void GamepadFallbackPreviewMatchesTheActualStaticPipeline()
        {
            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var stick = pad.StickConfigs[0];
            Assert.True(stick.SupportsOutputShape);
            stick.DeadZoneShape = DeadZoneShape.ScaledRadial;
            stick.DeadZoneX = 12.5;
            stick.DeadZoneY = 8.5;
            stick.MaxRangeXNeg = 78;
            stick.CenterOffsetY = -3;
            stick.GainX = 115;
            stick.InvertY = true;
            stick.OutputShape = StickOutputShape.VerticalHybrid;
            stick.HybridStrength = 80;
            stick.CurveMode = 1;
            stick.RadialCurve = "0,0;0.5,0.3;1,1";

            var ps = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)DeadZoneShape.ScaledRadial).ToString(),
                LeftThumbDeadZoneX = "12.5", LeftThumbDeadZoneY = "8.5",
                LeftThumbMaxRangeXNeg = "78", LeftThumbCenterOffsetY = "-3",
                LeftThumbAxisGainX = "115", LeftThumbOutputInvertY = "1",
                LeftThumbOutputShape = "3", LeftThumbHybridStrength = "80",
                LeftThumbCurveMode = "1", LeftThumbRadialCurve = stick.RadialCurve
            };
            var raw = new Gamepad { ThumbLX = -18000, ThumbLY = 21000, LeftTrigger = 30000 };
            var expected = raw;
            InputManager.ApplyPadSettingTuningForTest(ref expected, ps);
            pad.UpdateDeviceState(raw);
            Assert.Equal(expected.ThumbLX, stick.RawX);
            Assert.Equal(expected.ThumbLY, stick.RawY);

            // Prefer a real filtered/combined assignment sample even if it is
            // different from the mathematical fallback.
            var actual = new Gamepad { ThumbLX = -20, ThumbLY = 100, LeftTrigger = 12345 };
            pad.UpdateDeviceState(raw, actual);
            Assert.Equal((short)-20, stick.RawX);
            Assert.Equal((short)100, stick.RawY);
            Assert.Equal(actual.LeftTrigger / 65535.0, pad.TriggerConfigs[0].LiveValue);
            Assert.Equal(PadViewModel.StickPlotPosition(-20), stick.LiveX);
            Assert.Equal(1.0 - PadViewModel.StickPlotPosition(100), stick.LiveY);
            Assert.StartsWith("21000", stick.InDisplayY);

            pad.TriggerConfigs[0].DeadZone = 100;
            pad.TriggerConfigs[0].AntiDeadZone = 50;
            pad.UpdateDeviceState(new Gamepad { LeftTrigger = ushort.MaxValue });
            Assert.Equal(0.0, pad.TriggerConfigs[0].LiveValue);
        }
    }
}
