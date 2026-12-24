using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PadForge.Common;
using PadForge.Engine.Data;

namespace PadForge.ViewModels
{
    /// <summary>
    /// Represents one thumbstick section in the dynamic Sticks group.
    /// For gamepad presets (Xbox / PlayStation): index 0 = Left, index 1 = Right.
    /// For custom Extended: index 0..N based on ThumbstickCount.
    /// </summary>
    public partial class StickConfigItem : FiniteObservableObject
    {
        public static string[] CurvePresetNames { get; private set; } =
            StickResponsePresets.Names();

        // Culture-stamped rebuild, no handler-order dependence: the previous
        // static-ctor lambda landed in CultureChanged's weak list (compiler
        // instance target) and could run AFTER the instance re-raises, so
        // the preset combo re-read the OLD-language list against the NEW
        // localized PresetName and the selection went blank (audit
        // 2026-07-16). The stamp is the culture's name: every language
        // Windows has no number for shares LCID 4096 (#505).
        private static string s_presetCulture = System.Globalization.CultureInfo.CurrentUICulture.Name;

        internal static void EnsurePresetsCultureCurrent()
        {
            string culture = System.Globalization.CultureInfo.CurrentUICulture.Name;
            if (culture == s_presetCulture) return;
            s_presetCulture = culture;
            CurvePresetNames = StickResponsePresets.Names();
        }

        public string PresetNameX => CurvePresetNames[ResponsePresetIndexX];
        public string PresetNameY => CurvePresetNames[ResponsePresetIndexY];

        public string Title { get; }
        public int Index { get; }
        public string IconLabel { get; }

        /// <summary>The card's screen-reader name, its title: the card is a
        /// list item, and ItemAutomationPeer.GetNameCore falls back to the
        /// item's ToString().</summary>
        public override string ToString() => Title ?? string.Empty;

        /// <summary>Per-card "Reset {Title}" tooltip — composes the localized
        /// section reset format with the stick's own localized name so the
        /// tooltip reads "Reset Left Stick" / "Reset Right Stick" / etc.
        /// matching the Pad_ResetLeftTrigger / Pad_ResetRightTrigger style
        /// used by the Adaptive Triggers group. Recomputed on culture change
        /// would require notification, but Title is set at construction
        /// from the localized resource and stays valid for the lifetime
        /// of the slot's stick set.</summary>
        public string ResetAllToolTip
            => string.Format(Resources.Strings.Strings.Instance.Pad_ResetSection_Format, Title);

        // ── Digit conversion helpers (stick axes use signed 16-bit: ±32768) ──
        private static int PctToDigit(double pct) => (int)Math.Round(pct / 100.0 * 32768.0);
        private static double DigitToPct(int digit) => digit / 32768.0 * 100.0;

        private double _deadZoneX;
        public double DeadZoneX
        {
            get => _deadZoneX;
            set
            {
                if (SetProperty(ref _deadZoneX, Math.Clamp(value, 0, 100)))
                {
                    OnPropertyChanged(nameof(DeadZoneXDigit));
                    InvalidateMonitorRegions();
                    OnPropertyChanged(nameof(DeadZoneSteelGeometry));
                    OnPropertyChanged(nameof(NewInnerShapeGeometry));
                    OnPropertyChanged(nameof(DiagonalDeadCenterGeometry));
                    RaiseDeadZoneBoth();
                    RebuildCurvePoints();
                }
            }
        }
        public int DeadZoneXDigit
        {
            get => PctToDigit(_deadZoneX);
            set => DeadZoneX = DigitToPct(value);
        }

        private double _deadZoneY;
        public double DeadZoneY
        {
            get => _deadZoneY;
            set
            {
                if (SetProperty(ref _deadZoneY, Math.Clamp(value, 0, 100)))
                {
                    OnPropertyChanged(nameof(DeadZoneYDigit));
                    InvalidateMonitorRegions();
                    OnPropertyChanged(nameof(DeadZoneSteelGeometry));
                    OnPropertyChanged(nameof(NewInnerShapeGeometry));
                    OnPropertyChanged(nameof(DiagonalDeadCenterGeometry));
                    RaiseDeadZoneBoth();
                    RebuildCurvePoints();
                }
            }
        }

        // ── The card's two up-front controls (#574) ──
        // A stick card opens on one Deadzone slider and one Sensitivity
        // preset. Each reads and writes the X and Y settings above, so
        // nothing new is stored and the per-axis rows under More stay the
        // truth.

        /// <summary>The stick's deadzone as one value: the larger of X and
        /// Y, which is the one fully in force along its axis. Setting it
        /// sets both.</summary>
        public double DeadZoneBoth
        {
            get => Math.Max(_deadZoneX, _deadZoneY);
            set
            {
                double both = Math.Clamp(value, 0, 100);
                DeadZoneX = both;
                DeadZoneY = both;
            }
        }

        private void RaiseDeadZoneBoth()
        {
            OnPropertyChanged(nameof(DeadZoneBoth));
        }

        /// <summary>The stick's sensitivity curve as one: the X curve, and
        /// setting it sets the Y curve too.</summary>
        public string SensitivityCurveBoth
        {
            get => _sensitivityCurveX;
            set
            {
                SensitivityCurveX = value;
                SensitivityCurveY = value;
            }
        }

        /// <summary>The preset both axes follow, or Custom when the two
        /// curves differ or follow none.</summary>
        public string PresetNameBoth => CurvePresetNames[ResponsePresetIndexBoth];

        public int ResponsePresetIndexBoth
        {
            get => ResponsePresetIndexX == ResponsePresetIndexY
                ? ResponsePresetIndexX : StickResponsePresets.CustomIndex;
            set
            {
                if (value is < 0 or > StickResponsePresets.CustomIndex) return;
                ResponsePresetIndexX = value;
                ResponsePresetIndexY = value;
            }
        }

        // The common preset at the top follows the currently active response
        // mode. It must not silently change inactive axis curves in radial mode.
        public int ActiveResponsePresetIndex
        {
            get => IsRadialCurve ? RadialPresetIndex : ResponsePresetIndexBoth;
            set
            {
                if (IsRadialCurve) RadialPresetIndex = value;
                else ResponsePresetIndexBoth = value;
            }
        }

        private ICommand _resetActiveResponsePresetCommand;
        public ICommand ResetActiveResponsePresetCommand => _resetActiveResponsePresetCommand ??=
            new RelayCommand(() =>
            {
                if (IsRadialCurve) ResetRadialCurveCommand.Execute(null);
                else ResetSensitivityBothCommand.Execute(null);
            });

        private void RaiseSensitivityBoth()
        {
            OnPropertyChanged(nameof(SensitivityCurveBoth));
            OnPropertyChanged(nameof(PresetNameBoth));
            OnPropertyChanged(nameof(ResponsePresetIndexBoth));
            OnPropertyChanged(nameof(ActiveResponsePresetIndex));
        }

        /// <summary>The key this stick's More row is stored under, so each
        /// stick opens and stays open on its own.</summary>
        public string MoreStateKey => "Pad.Sticks.Stick" + Index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".More";
        public int DeadZoneYDigit
        {
            get => PctToDigit(_deadZoneY);
            set => DeadZoneY = DigitToPct(value);
        }

        private double _antiDeadZoneX;
        public double AntiDeadZoneX
        {
            get => _antiDeadZoneX;
            set { if (SetProperty(ref _antiDeadZoneX, Math.Clamp(value, 0, 100))) OnPropertyChanged(nameof(AntiDeadZoneXDigit)); }
        }
        public int AntiDeadZoneXDigit
        {
            get => PctToDigit(_antiDeadZoneX);
            set => AntiDeadZoneX = DigitToPct(value);
        }

        private double _antiDeadZoneY;
        public double AntiDeadZoneY
        {
            get => _antiDeadZoneY;
            set { if (SetProperty(ref _antiDeadZoneY, Math.Clamp(value, 0, 100))) OnPropertyChanged(nameof(AntiDeadZoneYDigit)); }
        }
        public int AntiDeadZoneYDigit
        {
            get => PctToDigit(_antiDeadZoneY);
            set => AntiDeadZoneY = DigitToPct(value);
        }

        private double _linear;
        public double Linear
        {
            get => _linear;
            set { if (SetProperty(ref _linear, Math.Clamp(value, 0, 100))) RebuildCurvePoints(); }
        }

        private double _sensitivity = 1.0;
        /// <summary>Speed multiplier for the KEYBOARD AND MOUSE lane's two
        /// pointer sticks (mouse movement, scroll wheel), where the output is
        /// a rate and a multiplier is the natural control. Surfaced only when
        /// <see cref="IsPointerStick"/> is true.
        ///
        /// <para>Deliberately NOT offered on a gamepad stick. There the
        /// deadzone stage has already mapped full physical deflection to full
        /// scale, so a multiplier above 1 changes only partial deflections and
        /// clamps at the top, which reads as no effect when you test by
        /// pushing the stick to the corner. The per-axis response curves on
        /// the same tab do that job properly. See the 2026-07-27 ruling.</para>
        ///
        /// <para>Per-source Sensitivity on the mapping rows is a different
        /// field, live for mouse, gyro, IR pointer, and touchpad.</para>
        ///
        /// <para>Applied after the deadzone / range / curve stage, so it
        /// scales what the mapping table already produced. Lives here rather
        /// than in the mapping grid: per-row it made the grid's raw and out
        /// readouts agree (the scale was folded in before the readout) and
        /// its slider sat in a column too narrow to show it.</para></summary>
        public double Sensitivity
        {
            get => _sensitivity;
            set => SetProperty(ref _sensitivity, Math.Clamp(value, 0.1, 5.0));
        }

        private string _sensitivityCurveX = StickResponsePresets.Linear;
        private string _sensitivityCurveY = StickResponsePresets.Linear;
        // An explicitly selected Custom remains editable even before its
        // points differ from the last preset. Only the curve data is saved.
        private bool _customCurveX, _customCurveY, _customRadialCurve;

        public string SensitivityCurveX
        {
            get => _sensitivityCurveX;
            set => SetAxisCurve(true, value, false);
        }

        public string SensitivityCurveY
        {
            get => _sensitivityCurveY;
            set => SetAxisCurve(false, value, false);
        }

        // Separate editor bindings prevent a drag from relocking the editor
        // if a point briefly coincides with a preset. External/profile writes
        // still recognize the actual saved curve.
        public string EditableSensitivityCurveX
        {
            get => SensitivityCurveX;
            set { if (CanEditCurveX) SetAxisCurve(true, value, true); }
        }

        public string EditableSensitivityCurveY
        {
            get => SensitivityCurveY;
            set { if (CanEditCurveY) SetAxisCurve(false, value, true); }
        }

        public int ResponsePresetIndexX
        {
            get => _customCurveX ? StickResponsePresets.CustomIndex : StickResponsePresets.Match(SensitivityCurveX);
            set
            {
                if (value is < 0 or > StickResponsePresets.CustomIndex || value == ResponsePresetIndexX) return;
                SetAxisCurve(true, StickResponsePresets.ForSelection(value, SensitivityCurveX),
                    value == StickResponsePresets.CustomIndex);
            }
        }

        public int ResponsePresetIndexY
        {
            get => _customCurveY ? StickResponsePresets.CustomIndex : StickResponsePresets.Match(SensitivityCurveY);
            set
            {
                if (value is < 0 or > StickResponsePresets.CustomIndex || value == ResponsePresetIndexY) return;
                SetAxisCurve(false, StickResponsePresets.ForSelection(value, SensitivityCurveY),
                    value == StickResponsePresets.CustomIndex);
            }
        }

        public bool CanEditCurveX => ResponsePresetIndexX == StickResponsePresets.CustomIndex;
        public bool CanEditCurveY => ResponsePresetIndexY == StickResponsePresets.CustomIndex;

        private void SetAxisCurve(bool x, string value, bool custom)
        {
            value ??= StickResponsePresets.Linear;
            bool previous = x ? _customCurveX : _customCurveY;
            if (x) _customCurveX = custom;
            else _customCurveY = custom;
            bool changed = x
                ? SetProperty(ref _sensitivityCurveX, value, nameof(SensitivityCurveX))
                : SetProperty(ref _sensitivityCurveY, value, nameof(SensitivityCurveY));
            if (!changed && previous == custom) return;
            if (changed) RebuildCurvePoints();
            OnPropertyChanged(x ? nameof(EditableSensitivityCurveX) : nameof(EditableSensitivityCurveY));
            OnPropertyChanged(x ? nameof(ResponsePresetIndexX) : nameof(ResponsePresetIndexY));
            OnPropertyChanged(x ? nameof(CanEditCurveX) : nameof(CanEditCurveY));
            OnPropertyChanged(x ? nameof(PresetNameX) : nameof(PresetNameY));
            RaiseSensitivityBoth();
        }

        public string CurveStateKey => MoreStateKey + ".ResponseCurve";

        private int _curveMode;
        public int CurveMode
        {
            get => _curveMode;
            set
            {
                if (value is < 0 or > 1) return;
                if (SetProperty(ref _curveMode, value))
                {
                    OnPropertyChanged(nameof(IsRadialCurve));
                    OnPropertyChanged(nameof(IsAxisCurve));
                    OnPropertyChanged(nameof(ActiveResponsePresetIndex));
                }
            }
        }

        public bool IsRadialCurve => SupportsOutputShape && CurveMode == 1;
        public bool IsAxisCurve => !IsRadialCurve;

        private string _radialCurve = RadialResponseCurve.Linear;
        public string RadialCurve
        {
            get => _radialCurve;
            set => SetRadialCurve(value, false);
        }

        public string EditableRadialCurve
        {
            get => RadialCurve;
            set { if (CanEditRadialCurve) SetRadialCurve(value, true); }
        }

        public int RadialPresetIndex
        {
            get => _customRadialCurve ? StickResponsePresets.CustomIndex : StickResponsePresets.Match(RadialCurve);
            set
            {
                if (value is < 0 or > StickResponsePresets.CustomIndex || value == RadialPresetIndex) return;
                SetRadialCurve(StickResponsePresets.ForSelection(value, RadialCurve),
                    value == StickResponsePresets.CustomIndex);
            }
        }

        public bool CanEditRadialCurve => RadialPresetIndex == StickResponsePresets.CustomIndex;

        private void SetRadialCurve(string value, bool custom)
        {
            bool previous = _customRadialCurve;
            _customRadialCurve = custom;
            bool changed = SetProperty(ref _radialCurve,
                string.IsNullOrEmpty(value) ? RadialResponseCurve.Linear : value, nameof(RadialCurve));
            if (!changed && previous == custom) return;
            OnPropertyChanged(nameof(EditableRadialCurve));
            OnPropertyChanged(nameof(RadialPresetIndex));
            OnPropertyChanged(nameof(CanEditRadialCurve));
            OnPropertyChanged(nameof(ActiveResponsePresetIndex));
        }

        private double _liveRadialInput;
        public double LiveRadialInput
        {
            get => _liveRadialInput;
            set => SetProperty(ref _liveRadialInput, double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0);
        }

        private ICommand _resetRadialCurveCommand;
        public ICommand ResetRadialCurveCommand => _resetRadialCurveCommand ??=
            new RelayCommand(() => RadialCurve = RadialResponseCurve.Linear);

        private double _maxRangeX = 100;
        public double MaxRangeX
        {
            get => _maxRangeX;
            set { if (SetProperty(ref _maxRangeX, Math.Clamp(value, 1, 100))) { OnPropertyChanged(nameof(MaxRangeXDigit)); RebuildCurvePoints(); } }
        }
        public int MaxRangeXDigit
        {
            get => PctToDigit(_maxRangeX);
            set => MaxRangeX = DigitToPct(value);
        }

        private double _maxRangeY = 100;
        public double MaxRangeY
        {
            get => _maxRangeY;
            set { if (SetProperty(ref _maxRangeY, Math.Clamp(value, 1, 100))) { OnPropertyChanged(nameof(MaxRangeYDigit)); RebuildCurvePoints(); } }
        }
        public int MaxRangeYDigit
        {
            get => PctToDigit(_maxRangeY);
            set => MaxRangeY = DigitToPct(value);
        }

        private double _maxRangeXNeg = 100;
        public double MaxRangeXNeg
        {
            get => _maxRangeXNeg;
            set { if (SetProperty(ref _maxRangeXNeg, Math.Clamp(value, 1, 100))) { OnPropertyChanged(nameof(MaxRangeXNegDigit)); RebuildCurvePoints(); } }
        }
        public int MaxRangeXNegDigit
        {
            get => PctToDigit(_maxRangeXNeg);
            set => MaxRangeXNeg = DigitToPct(value);
        }

        private double _maxRangeYNeg = 100;
        public double MaxRangeYNeg
        {
            get => _maxRangeYNeg;
            set
            {
                var clamped = Math.Clamp(value, 1, 100);
                if (SetProperty(ref _maxRangeYNeg, clamped))
                {
                    OnPropertyChanged(nameof(MaxRangeYNegDigit));
                    RebuildCurvePoints();
                }
            }
        }
        public int MaxRangeYNegDigit
        {
            get => PctToDigit(_maxRangeYNeg);
            set => MaxRangeYNeg = DigitToPct(value);
        }

        private double _centerOffsetX;
        public double CenterOffsetX
        {
            get => _centerOffsetX;
            set { if (SetProperty(ref _centerOffsetX, Math.Clamp(value, -100, 100))) OnPropertyChanged(nameof(CenterOffsetXDigit)); }
        }
        public int CenterOffsetXDigit
        {
            get => PctToDigit(_centerOffsetX);
            set => CenterOffsetX = DigitToPct(value);
        }

        private double _centerOffsetY;
        public double CenterOffsetY
        {
            get => _centerOffsetY;
            set { if (SetProperty(ref _centerOffsetY, Math.Clamp(value, -100, 100))) OnPropertyChanged(nameof(CenterOffsetYDigit)); }
        }
        public int CenterOffsetYDigit
        {
            get => PctToDigit(_centerOffsetY);
            set => CenterOffsetY = DigitToPct(value);
        }

        // Outer output geometry is independent of the inner deadzone shape.
        public bool SupportsOutputShape { get; init; }

        // Raw-HID (Nintendo/Extended) has its own existing deadzone/axis
        // curve pipeline, not the full VibeForge outer geometry pipeline.
        public bool SupportsRawStickTuning { get; init; }
        public bool SupportsInnerDeadzone => SupportsOutputShape || SupportsRawStickTuning;

        private StickOutputShape _outputShape;
        public StickOutputShape OutputShape
        {
            get => _outputShape;
            set
            {
                if (SetProperty(ref _outputShape, value))
                {
                    OnPropertyChanged(nameof(OutputShapeIndex));
                    OnPropertyChanged(nameof(IsHybridOutputShape));
                    RebuildOutputBoundary();
                }
            }
        }

        public int OutputShapeIndex
        {
            get => (int)_outputShape;
            set
            {
                if (value >= (int)StickOutputShape.Default && value <= (int)StickOutputShape.VerticalHybrid)
                    OutputShape = (StickOutputShape)value;
            }
        }

        public bool IsHybridOutputShape => SupportsOutputShape
            && OutputShape == StickOutputShape.VerticalHybrid;

        private double _hybridStrength = 100;
        public double HybridStrength
        {
            get => _hybridStrength;
            set
            {
                if (SetProperty(ref _hybridStrength, double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 100))
                    RebuildOutputBoundary();
            }
        }

        private double _gainX = 100;
        public double GainX
        {
            get => _gainX;
            set => SetProperty(ref _gainX, double.IsFinite(value) ? Math.Clamp(value, 0, 200) : 100);
        }

        private ICommand _resetGainXCommand;
        public ICommand ResetGainXCommand => _resetGainXCommand ??=
            new RelayCommand(() => GainX = 100);

        private double _gainY = 100;
        public double GainY
        {
            get => _gainY;
            set => SetProperty(ref _gainY, double.IsFinite(value) ? Math.Clamp(value, 0, 200) : 100);
        }

        private ICommand _resetGainYCommand;
        public ICommand ResetGainYCommand => _resetGainYCommand ??=
            new RelayCommand(() => GainY = 100);

        private bool _invertX = false;
        public bool InvertX
        {
            get => _invertX;
            set => SetProperty(ref _invertX, value);
        }

        private bool _invertY = false;
        public bool InvertY
        {
            get => _invertY;
            set => SetProperty(ref _invertY, value);
        }

        private double _hybridSideAngle = 30;
        public double HybridSideAngle
        {
            get => _hybridSideAngle;
            set
            {
                if (SetProperty(ref _hybridSideAngle, double.IsFinite(value) ? Math.Clamp(value, 0, 44) : 30))
                    RebuildOutputBoundary();
            }
        }

        private ICommand _resetHybridSideAngleCommand;
        public ICommand ResetHybridSideAngleCommand => _resetHybridSideAngleCommand ??=
            new RelayCommand(() => HybridSideAngle = 30);

        private double _hybridExpansionStart = 65;
        public double HybridExpansionStart
        {
            get => _hybridExpansionStart;
            set
            {
                if (SetProperty(ref _hybridExpansionStart, double.IsFinite(value) ? Math.Clamp(value, 0, 95) : 65))
                    RebuildOutputBoundary();
            }
        }

        private ICommand _resetHybridExpansionStartCommand;
        public ICommand ResetHybridExpansionStartCommand => _resetHybridExpansionStartCommand ??=
            new RelayCommand(() => HybridExpansionStart = 65);

        private bool _permanentEdgesEnabled = true;
        public bool PermanentEdgesEnabled
        {
            get => _permanentEdgesEnabled;
            set
            {
                if (SetProperty(ref _permanentEdgesEnabled, value))
                {
                    TemporaryEdgesActive = false;
                    OnPropertyChanged(nameof(OuterEdgeModeText));
                    OnPropertyChanged(nameof(HasPermanentEdgeRegion));
                    OnPropertyChanged(nameof(OuterEdgeRegionGeometry));
                    RebuildOutputBoundary();
                }
            }
        }

        // Two independent switches implement all four modes. Widths remain
        // stored even when a group is disabled. Active override replaces both.
        public double EffectiveOuterWidthX => TemporaryEdgesActive ? TemporaryWidthX : PermanentEdgesEnabled ? OuterWidthX : 0;
        public double EffectiveOuterWidthY => TemporaryEdgesActive ? TemporaryWidthY : PermanentEdgesEnabled ? OuterWidthY : 0;

        public bool HasPermanentEdgeRegion => SupportsOutputShape && PermanentEdgesEnabled
            && (OuterWidthX > 0 || OuterWidthY > 0);

        public string PermanentEdgesStatus => TemporaryEdgesActive
            ? Resources.Strings.Strings.Instance.VibeForge_OuterBaselinePaused
            : Resources.Strings.Strings.Instance.VibeForge_TemporaryEdgesActive;

        public string OuterEdgeModeText => PermanentEdgesEnabled
            ? TemporaryEdgesEnabled
                ? Resources.Strings.Strings.Instance.VibeForge_OuterModeBoth
                : Resources.Strings.Strings.Instance.VibeForge_OuterModeAlways
            : TemporaryEdgesEnabled
                ? Resources.Strings.Strings.Instance.VibeForge_OuterModeTemporary
                : Resources.Strings.Strings.Instance.Common_Off;

        private double _outerWidthX = 0;
        public double OuterWidthX
        {
            get => _outerWidthX;
            set
            {
                if (SetProperty(ref _outerWidthX, double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 0))
                {
                    RebuildOutputBoundary();
                    OnPropertyChanged(nameof(HasPermanentEdgeRegion));
                    OnPropertyChanged(nameof(OuterEdgeRegionGeometry));
                }
            }
        }

        private ICommand _resetOuterWidthXCommand;
        public ICommand ResetOuterWidthXCommand => _resetOuterWidthXCommand ??= new RelayCommand(() => OuterWidthX = 0);

        private double _outerWidthY = 0;
        public double OuterWidthY
        {
            get => _outerWidthY;
            set
            {
                if (SetProperty(ref _outerWidthY, double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 0))
                {
                    RebuildOutputBoundary();
                    OnPropertyChanged(nameof(HasPermanentEdgeRegion));
                    OnPropertyChanged(nameof(OuterEdgeRegionGeometry));
                }
            }
        }

        private ICommand _resetOuterWidthYCommand;
        public ICommand ResetOuterWidthYCommand => _resetOuterWidthYCommand ??= new RelayCommand(() => OuterWidthY = 0);

        private double _maxOutput = 100;
        public double MaxOutput
        {
            get => _maxOutput;
            set
            {
                if (SetProperty(ref _maxOutput, double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 100))
                    RebuildOutputBoundary();
            }
        }

        private ICommand _resetMaxOutputCommand;
        public ICommand ResetMaxOutputCommand => _resetMaxOutputCommand ??= new RelayCommand(() => MaxOutput = 100);

        private bool _temporaryEdgesEnabled;
        public bool TemporaryEdgesEnabled
        {
            get => _temporaryEdgesEnabled;
            set
            {
                if (SetProperty(ref _temporaryEdgesEnabled, value))
                {
                    TemporaryEdgesActive = false;
                    OnPropertyChanged(nameof(TemporaryEdgeRegionGeometry));
                    OnPropertyChanged(nameof(TemporaryEdgesStatus));
                    OnPropertyChanged(nameof(OuterEdgeModeText));
                }
            }
        }

        private int _temporaryEdgeButton;
        public int TemporaryEdgeButton
        {
            get => _temporaryEdgeButton;
            set
            {
                if (SetProperty(ref _temporaryEdgeButton, Engine.TemporaryEdgeOptions.ClampButton(value)))
                    TemporaryEdgesActive = false;
            }
        }

        private double _temporaryWidthX;
        public double TemporaryWidthX
        {
            get => _temporaryWidthX;
            set
            {
                if (SetProperty(ref _temporaryWidthX, Engine.TemporaryEdgeOptions.ClampWidth(value)))
                {
                    TemporaryEdgesActive = false;
                    OnPropertyChanged(nameof(TemporaryEdgeRegionGeometry));
                }
            }
        }

        private double _temporaryWidthY;
        public double TemporaryWidthY
        {
            get => _temporaryWidthY;
            set
            {
                if (SetProperty(ref _temporaryWidthY, Engine.TemporaryEdgeOptions.ClampWidth(value)))
                {
                    TemporaryEdgesActive = false;
                    OnPropertyChanged(nameof(TemporaryEdgeRegionGeometry));
                }
            }
        }

        private int _temporaryDurationMs = Engine.TemporaryEdgeOptions.DefaultDurationMs;
        public int TemporaryDurationMs
        {
            get => _temporaryDurationMs;
            set
            {
                if (SetProperty(ref _temporaryDurationMs, Engine.TemporaryEdgeOptions.ClampDuration(value)))
                    TemporaryEdgesActive = false;
            }
        }

        private bool _temporaryEdgesActive;
        // Set only from the actual per-assignment polling snapshot.
        public bool TemporaryEdgesActive
        {
            get => _temporaryEdgesActive;
            set
            {
                if (SetProperty(ref _temporaryEdgesActive, value && TemporaryEdgesEnabled && SupportsOutputShape))
                {
                    OnPropertyChanged(nameof(TemporaryEdgesStatus));
                    OnPropertyChanged(nameof(PermanentEdgesStatus));
                    RebuildOutputBoundary();
                }
            }
        }

        public string TemporaryEdgesStatus => !TemporaryEdgesEnabled
            ? Resources.Strings.Strings.Instance.Common_Off
            : TemporaryEdgesActive
                ? Resources.Strings.Strings.Instance.VibeForge_TemporaryEdgesActive
                : Resources.Strings.Strings.Instance.VibeForge_TemporaryEdgesReady;

        private ICommand _resetTemporaryWidthXCommand, _resetTemporaryWidthYCommand, _resetTemporaryDurationMsCommand;
        public ICommand ResetTemporaryWidthXCommand => _resetTemporaryWidthXCommand ??= new RelayCommand(() => TemporaryWidthX = 0);
        public ICommand ResetTemporaryWidthYCommand => _resetTemporaryWidthYCommand ??= new RelayCommand(() => TemporaryWidthY = 0);
        public ICommand ResetTemporaryDurationMsCommand => _resetTemporaryDurationMsCommand ??= new RelayCommand(() => TemporaryDurationMs = Engine.TemporaryEdgeOptions.DefaultDurationMs);

        public string CleanupStateKey => MoreStateKey + ".Cleanup";

        private double _smoothingMs = 0;
        public double SmoothingMs
        {
            get => _smoothingMs;
            set => SetProperty(ref _smoothingMs, double.IsFinite(value) ? Math.Clamp(value, 0, 50) : 0);
        }

        private ICommand _resetSmoothingMsCommand;
        public ICommand ResetSmoothingMsCommand => _resetSmoothingMsCommand ??=
            new RelayCommand(() => SmoothingMs = 0);

        private double _centerDeadzoneSmoothing;
        public double CenterDeadzoneSmoothing
        {
            get => _centerDeadzoneSmoothing;
            set => SetProperty(ref _centerDeadzoneSmoothing, Engine.CenterDeadzoneSmoothing.ClampPercent(value));
        }

        internal double CenterBlendWidth => SupportsOutputShape && (ActiveDirectionalDeadzone.Enabled ? ActiveDirectionalDeadzone.HasWidth : DeadZoneX > 0 || DeadZoneY > 0)
            ? Engine.CenterDeadzoneSmoothing.Band(CenterDeadzoneSmoothing) : 0;

        private ICommand _resetCenterDeadzoneSmoothingCommand;
        public ICommand ResetCenterDeadzoneSmoothingCommand => _resetCenterDeadzoneSmoothingCommand ??=
            new RelayCommand(() => CenterDeadzoneSmoothing = 0);

        private double _antiSnapbackStrength = 0;
        public double AntiSnapbackStrength
        {
            get => _antiSnapbackStrength;
            set => SetProperty(ref _antiSnapbackStrength, double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 0);
        }

        private ICommand _resetAntiSnapbackStrengthCommand;
        public ICommand ResetAntiSnapbackStrengthCommand => _resetAntiSnapbackStrengthCommand ??=
            new RelayCommand(() => AntiSnapbackStrength = 0);

        private double _antiSnapbackWindowMs = 25;
        public double AntiSnapbackWindowMs
        {
            get => _antiSnapbackWindowMs;
            set => SetProperty(ref _antiSnapbackWindowMs, double.IsFinite(value) ? Math.Clamp(value, 5, 50) : 25);
        }

        private ICommand _resetAntiSnapbackWindowMsCommand;
        public ICommand ResetAntiSnapbackWindowMsCommand => _resetAntiSnapbackWindowMsCommand ??=
            new RelayCommand(() => AntiSnapbackWindowMs = 25);

        private double _jitterAmount = 0;
        public double JitterAmount
        {
            get => _jitterAmount;
            set => SetProperty(ref _jitterAmount, double.IsFinite(value) ? Math.Clamp(value, 0, 5) : 0);
        }

        private ICommand _resetJitterAmountCommand;
        public ICommand ResetJitterAmountCommand => _resetJitterAmountCommand ??=
            new RelayCommand(() => JitterAmount = 0);

        private int _jitterAxis = 2;
        public int JitterAxis
        {
            get => _jitterAxis;
            set => SetProperty(ref _jitterAxis, value is >= 0 and <= 2 ? value : 2);
        }

        private ICommand _resetJitterAxisCommand;
        public ICommand ResetJitterAxisCommand => _resetJitterAxisCommand ??=
            new RelayCommand(() => JitterAxis = 2);

        private PointCollection _outputBoundaryPoints = new();
        public PointCollection OutputBoundaryPoints
        {
            get => _outputBoundaryPoints;
            private set => SetProperty(ref _outputBoundaryPoints, value);
        }

        private const int BoundarySamples = 360;
        private static readonly (double X, double Y)[] BoundaryDirections = CreateBoundaryDirections();

        private static (double X, double Y)[] CreateBoundaryDirections()
        {
            var directions = new (double X, double Y)[BoundarySamples];
            for (int i = 0; i < directions.Length; i++)
            {
                double angle = i * (2 * Math.PI / BoundarySamples);
                directions[i] = (Math.Cos(angle), Math.Sin(angle));
            }
            return directions;
        }

        // Rebuild only when a tuning setting changes, never in the per-frame preview.
        private void RebuildOutputBoundary()
        {
            double widthX = EffectiveOuterWidthX;
            double widthY = EffectiveOuterWidthY;
            bool show = SupportsOutputShape && (OutputShape != StickOutputShape.Default || MaxOutput != 100 || widthX != 0 || widthY != 0 || DiagonalStabilityActive);
            var points = new PointCollection(show ? BoundarySamples : 0);
            if (show)
            {
                var geometry = Engine.StickOutputTransform.Prepare(OutputShape,
                    HybridStrength / 100.0, HybridSideAngle, HybridExpansionStart / 100.0);
                foreach (var direction in BoundaryDirections)
                {
                    double x = direction.X, y = direction.Y;
                    // Draw the envelope reached before the edge lock, not a
                    // polygon joining discontinuous snapped outputs. The filled
                    // cardinal sectors already indicate the lock directions.
                    Engine.DiagonalStability.ApplyNormalized(ref x, ref y, in _preparedDiagonal);
                    Engine.StickOutputTransform.ApplyNormalized(ref x, ref y, in geometry);
                    Engine.StickEdgeTuning.ApplyMaxOutputNormalized(ref x, ref y, MaxOutput);
                    points.Add(new Point(100 + x * 100, 100 - y * 100));
                }
            }
            points.Freeze();
            OutputBoundaryPoints = points;
        }

        private ICommand _resetOutputShapeCommand, _resetHybridStrengthCommand;
        public ICommand ResetOutputShapeCommand => _resetOutputShapeCommand ??=
            new RelayCommand(() => OutputShape = StickOutputShape.Default);
        public ICommand ResetHybridStrengthCommand => _resetHybridStrengthCommand ??=
            new RelayCommand(() => HybridStrength = 100);

        private Engine.DiagonalStabilityOptions _diagonalSettings = Engine.DiagonalStabilityOptions.Default;
        private Engine.PreparedDiagonalStability _preparedDiagonal;
        private string _diagonalStability = "";
        private Geometry _diagonalCoverageGeometry = Geometry.Empty, _diagonalCoreGeometry = Geometry.Empty,
            _diagonalGuideGeometry = Geometry.Empty;

        public string DiagonalStability
        {
            get => _diagonalStability;
            set
            {
                var options = Engine.DiagonalStabilityOptions.Parse(value);
                string canonical = options.ToStorage();
                if (canonical == _diagonalStability) return;
                _diagonalSettings = options;
                _preparedDiagonal = SupportsOutputShape ? new Engine.PreparedDiagonalStability(options) : default;
                (_diagonalCoverageGeometry, _diagonalCoreGeometry, _diagonalGuideGeometry) =
                    DiagonalStabilityRegions.Create(in _preparedDiagonal);
                if (SetProperty(ref _diagonalStability, canonical))
                {
                    OnPropertyChanged(nameof(DiagonalStabilityEnabled));
                    OnPropertyChanged(nameof(DiagonalCoverage));
                    OnPropertyChanged(nameof(DiagonalAngle));
                    OnPropertyChanged(nameof(DiagonalSmoothness));
                    OnPropertyChanged(nameof(DiagonalStabilityActive));
                    OnPropertyChanged(nameof(DiagonalCoverageGeometry));
                    OnPropertyChanged(nameof(DiagonalCoreGeometry));
                    OnPropertyChanged(nameof(DiagonalGuideGeometry));
                    RebuildOutputBoundary();
                }
            }
        }

        public string DiagonalStabilityStateKey => MoreStateKey + ".DiagonalStability";
        public bool DiagonalStabilityActive => SupportsOutputShape && _preparedDiagonal.Active;
        internal Engine.PreparedDiagonalStability PreparedDiagonal => _preparedDiagonal;
        public Geometry DiagonalCoverageGeometry => _diagonalCoverageGeometry;
        public Geometry DiagonalCoreGeometry => _diagonalCoreGeometry;
        public Geometry DiagonalGuideGeometry => _diagonalGuideGeometry;

        public bool DiagonalStabilityEnabled
        {
            get => _diagonalSettings.Enabled;
            set => DiagonalStability = new Engine.DiagonalStabilityOptions(value, DiagonalCoverage, DiagonalAngle, DiagonalSmoothness).ToStorage();
        }

        public double DiagonalCoverage
        {
            get => _diagonalSettings.Coverage;
            set => DiagonalStability = new Engine.DiagonalStabilityOptions(DiagonalStabilityEnabled, value, DiagonalAngle, DiagonalSmoothness).ToStorage();
        }

        public double DiagonalAngle
        {
            get => _diagonalSettings.Angle;
            set => DiagonalStability = new Engine.DiagonalStabilityOptions(DiagonalStabilityEnabled, DiagonalCoverage, value, DiagonalSmoothness).ToStorage();
        }

        public double DiagonalSmoothness
        {
            get => _diagonalSettings.Smoothness;
            set => DiagonalStability = new Engine.DiagonalStabilityOptions(DiagonalStabilityEnabled, DiagonalCoverage, DiagonalAngle, value).ToStorage();
        }

        private ICommand _resetDiagonalStabilityCommand;
        public ICommand ResetDiagonalStabilityCommand => _resetDiagonalStabilityCommand ??=
            new RelayCommand(() => DiagonalStability = "");

        private Engine.InnerArmCurve _innerArmSettings = Engine.InnerArmCurve.Default;
        private string _innerArmCurve = "";

        // Store a whole validated curve at once so dragging a point or linking
        // bends never exposes an invalid intermediate state to the poller.
        public string InnerArmCurve
        {
            get => _innerArmCurve;
            set
            {
                var curve = Engine.InnerArmCurve.Parse(value);
                string canonical = curve.ToStorage();
                if (_innerArmCurve == canonical) return;
                _innerArmSettings = curve;
                if (SetProperty(ref _innerArmCurve, canonical))
                {
                    InvalidateMonitorRegions();
                    OnPropertyChanged(nameof(InnerArmEnabled));
                    OnPropertyChanged(nameof(InnerArmLinked));
                    OnPropertyChanged(nameof(InnerArmCenterEase));
                    OnPropertyChanged(nameof(InnerArmEdgeEase));
                    OnPropertyChanged(nameof(InnerArmStartPosition));
                    OnPropertyChanged(nameof(InnerArmStartWidth));
                    OnPropertyChanged(nameof(InnerArmMidPosition));
                    OnPropertyChanged(nameof(InnerArmMidWidth));
                    OnPropertyChanged(nameof(InnerArmEndPosition));
                    OnPropertyChanged(nameof(InnerArmEndWidth));
                }
            }
        }

        private string _directionalDeadzone = "";
        private Engine.DirectionalDeadzoneOptions _directionalOptions;
        public string DirectionalDeadzone
        {
            get => _directionalDeadzone;
            set
            {
                var parsed = Engine.DirectionalDeadzoneOptions.Parse(value);
                if (_directionalDeadzone == parsed.ToStorage()) return;
                _directionalOptions = parsed;
                if (SetProperty(ref _directionalDeadzone, parsed.ToStorage()))
                {
                    InvalidateMonitorRegions();
                    OnPropertyChanged(nameof(DeadZoneSteelGeometry));
                    OnPropertyChanged(nameof(DirectionalEnabled));
                    OnPropertyChanged(nameof(SharedDeadzoneEnabled));
                    OnPropertyChanged(nameof(DirectionalLeft)); OnPropertyChanged(nameof(DirectionalRight));
                    OnPropertyChanged(nameof(DirectionalUp)); OnPropertyChanged(nameof(DirectionalDown));
                }
            }
        }
        public bool SupportsDirectionalDeadzone => SupportsOutputShape && Engine.DirectionalDeadzoneOptions.Supports(DeadZoneShape);
        internal Engine.DirectionalDeadzoneOptions ActiveDirectionalDeadzone => SupportsDirectionalDeadzone ? _directionalOptions.ActiveFor(DeadZoneShape) : default;
        public bool SharedDeadzoneEnabled => !ActiveDirectionalDeadzone.Enabled;
        public bool DirectionalEnabled
        {
            get => _directionalOptions.Enabled;
            set
            {
                var d = _directionalOptions;
                if (value && string.IsNullOrEmpty(DirectionalDeadzone)) d = new(true, DeadZoneX, DeadZoneX, DeadZoneY, DeadZoneY);
                DirectionalDeadzone = new Engine.DirectionalDeadzoneOptions(value, d.Left, d.Right, d.Up, d.Down).ToStorage();
            }
        }
        public double DirectionalLeft { get => _directionalOptions.Left; set => DirectionalDeadzone = new Engine.DirectionalDeadzoneOptions(DirectionalEnabled, value, _directionalOptions.Right, _directionalOptions.Up, _directionalOptions.Down).ToStorage(); }
        public double DirectionalRight { get => _directionalOptions.Right; set => DirectionalDeadzone = new Engine.DirectionalDeadzoneOptions(DirectionalEnabled, _directionalOptions.Left, value, _directionalOptions.Up, _directionalOptions.Down).ToStorage(); }
        public double DirectionalUp { get => _directionalOptions.Up; set => DirectionalDeadzone = new Engine.DirectionalDeadzoneOptions(DirectionalEnabled, _directionalOptions.Left, _directionalOptions.Right, value, _directionalOptions.Down).ToStorage(); }
        public double DirectionalDown { get => _directionalOptions.Down; set => DirectionalDeadzone = new Engine.DirectionalDeadzoneOptions(DirectionalEnabled, _directionalOptions.Left, _directionalOptions.Right, _directionalOptions.Up, value).ToStorage(); }
        private string _adaptiveSmoothing = "";
        private Engine.AdaptiveSmoothingOptions _adaptiveOptions = Engine.AdaptiveSmoothingOptions.Default;
        public string AdaptiveSmoothing
        {
            get => _adaptiveSmoothing;
            set
            {
                var parsed = Engine.AdaptiveSmoothingOptions.Parse(value);
                if (_adaptiveSmoothing == parsed.ToStorage()) return;
                _adaptiveOptions = parsed;
                if (SetProperty(ref _adaptiveSmoothing, parsed.ToStorage()))
                {
                    OnPropertyChanged(nameof(AdaptiveEnabled)); OnPropertyChanged(nameof(FixedSmoothingEnabled));
                    OnPropertyChanged(nameof(AdaptiveMinCutoff)); OnPropertyChanged(nameof(AdaptiveBeta));
                    OnPropertyChanged(nameof(AdaptiveDerivativeCutoff));
                }
            }
        }
        public bool AdaptiveEnabled { get => _adaptiveOptions.Enabled; set => AdaptiveSmoothing = new Engine.AdaptiveSmoothingOptions(value, AdaptiveMinCutoff, AdaptiveBeta, AdaptiveDerivativeCutoff).ToStorage(); }
        public bool FixedSmoothingEnabled => !AdaptiveEnabled;
        public double AdaptiveMinCutoff { get => _adaptiveOptions.MinCutoff; set => AdaptiveSmoothing = new Engine.AdaptiveSmoothingOptions(AdaptiveEnabled, value, AdaptiveBeta, AdaptiveDerivativeCutoff).ToStorage(); }
        public double AdaptiveBeta { get => _adaptiveOptions.Beta; set => AdaptiveSmoothing = new Engine.AdaptiveSmoothingOptions(AdaptiveEnabled, AdaptiveMinCutoff, value, AdaptiveDerivativeCutoff).ToStorage(); }
        public double AdaptiveDerivativeCutoff { get => _adaptiveOptions.DerivativeCutoff; set => AdaptiveSmoothing = new Engine.AdaptiveSmoothingOptions(AdaptiveEnabled, AdaptiveMinCutoff, AdaptiveBeta, value).ToStorage(); }

        public string InnerArmStateKey => MoreStateKey + ".InnerArm";
        public bool SupportsInnerArmTuning => SupportsOutputShape && Engine.InnerArmCurve.Supports(DeadZoneShape);
        internal Engine.InnerArmCurve ActiveInnerArmCurve => SupportsInnerArmTuning ? _innerArmSettings.ActiveFor(DeadZoneShape) : null;

        public bool InnerArmEnabled
        {
            get => _innerArmSettings.Enabled;
            set => InnerArmCurve = _innerArmSettings.WithEnabled(value).ToStorage();
        }

        public bool InnerArmLinked
        {
            get => _innerArmSettings.Linked;
            set => InnerArmCurve = _innerArmSettings.WithLinked(value).ToStorage();
        }
        public double InnerArmCenterEase
        {
            get => _innerArmSettings.CenterEase;
            set => InnerArmCurve = _innerArmSettings.WithEase(true, value).ToStorage();
        }
        public double InnerArmEdgeEase
        {
            get => _innerArmSettings.EdgeEase;
            set => InnerArmCurve = _innerArmSettings.WithEase(false, value).ToStorage();
        }
        public double InnerArmStartPosition
        {
            get => _innerArmSettings.StartX;
            set => InnerArmCurve = _innerArmSettings.WithPoint(0, value, _innerArmSettings.StartY).ToStorage();
        }
        public double InnerArmStartWidth
        {
            get => _innerArmSettings.StartY;
            set => InnerArmCurve = _innerArmSettings.WithPoint(0, _innerArmSettings.StartX, value).ToStorage();
        }
        public double InnerArmMidPosition
        {
            get => _innerArmSettings.MidX;
            set => InnerArmCurve = _innerArmSettings.WithPoint(1, value, _innerArmSettings.MidY).ToStorage();
        }
        public double InnerArmMidWidth
        {
            get => _innerArmSettings.MidY;
            set => InnerArmCurve = _innerArmSettings.WithPoint(1, _innerArmSettings.MidX, value).ToStorage();
        }
        public double InnerArmEndPosition
        {
            get => _innerArmSettings.EndX;
            set => InnerArmCurve = _innerArmSettings.WithPoint(2, value, _innerArmSettings.EndY).ToStorage();
        }
        public double InnerArmEndWidth
        {
            get => _innerArmSettings.EndY;
            set => InnerArmCurve = _innerArmSettings.WithPoint(2, _innerArmSettings.EndX, value).ToStorage();
        }

        private ICommand _resetInnerArmCurveCommand;
        public ICommand ResetInnerArmCurveCommand => _resetInnerArmCurveCommand ??=
            new RelayCommand(() => InnerArmCurve = Engine.InnerArmCurve.Default.WithEnabled(InnerArmEnabled).ToStorage());

        private DeadZoneShape _deadZoneShape = DeadZoneShape.ScaledRadial;
        public DeadZoneShape DeadZoneShape
        {
            get => _deadZoneShape;
            set
            {
                if (SetProperty(ref _deadZoneShape, value))
                {
                    OnPropertyChanged(nameof(DeadZoneShapeIndex));
                    OnPropertyChanged(nameof(SupportsInnerArmTuning));
                    OnPropertyChanged(nameof(SupportsDirectionalDeadzone));
                    OnPropertyChanged(nameof(SharedDeadzoneEnabled));
                    OnPropertyChanged(nameof(IsAxialShape));
                    OnPropertyChanged(nameof(IsSquareInnerShape));
                    OnPropertyChanged(nameof(IsDiagonalCrossShape));
                    OnPropertyChanged(nameof(IsRadialShape));
                    OnPropertyChanged(nameof(IsSlopedShape));
                    OnPropertyChanged(nameof(IsHybridShape));
                    OnPropertyChanged(nameof(HasSlopedWedges));
                    InvalidateMonitorRegions();
                    OnPropertyChanged(nameof(DeadZoneSteelGeometry));
                    OnPropertyChanged(nameof(NewInnerShapeGeometry));
                    OnPropertyChanged(nameof(DiagonalDeadCenterGeometry));
                }
            }
        }

        /// <summary>Display order for the DZ shape dropdown (default first, then grouped by type).</summary>
        private static readonly DeadZoneShape[] ShapeDisplayOrder =
        {
            DeadZoneShape.ScaledRadial,      // 0 — default
            DeadZoneShape.Radial,            // 1
            DeadZoneShape.Axial,             // 2
            DeadZoneShape.Hybrid,            // 3
            DeadZoneShape.SlopedScaledAxial, // 4
            DeadZoneShape.SlopedAxial,       // 5
            DeadZoneShape.Square,            // 6
            DeadZoneShape.DiagonalCross,     // 7
        };

        /// <summary>Int wrapper for ComboBox SelectedIndex binding (maps display order ↔ enum).</summary>
        public int DeadZoneShapeIndex
        {
            get => Array.IndexOf(ShapeDisplayOrder, _deadZoneShape) is int i and >= 0 ? i : 0;
            set
            {
                if (value >= 0 && value < ShapeDisplayOrder.Length)
                    DeadZoneShape = ShapeDisplayOrder[value];
            }
        }

        /// <summary>True for Axial (independent per-axis, cross-shaped DZ region).</summary>
        public bool IsAxialShape => _deadZoneShape == DeadZoneShape.Axial;
        public bool IsSquareInnerShape => _deadZoneShape == DeadZoneShape.Square;
        public bool IsDiagonalCrossShape => _deadZoneShape == DeadZoneShape.DiagonalCross;

        /// <summary>True for Radial / Scaled Radial (circle/ellipse DZ gate only).</summary>
        public bool IsRadialShape => _deadZoneShape == DeadZoneShape.Radial
                                  || _deadZoneShape == DeadZoneShape.ScaledRadial;

        /// <summary>True for Sloped Axial / Sloped Scaled Axial (wedge-only DZ).</summary>
        public bool IsSlopedShape => _deadZoneShape == DeadZoneShape.SlopedAxial
                                  || _deadZoneShape == DeadZoneShape.SlopedScaledAxial;

        /// <summary>True for Hybrid (circle + wedges).</summary>
        public bool IsHybridShape => _deadZoneShape == DeadZoneShape.Hybrid;

        /// <summary>True for shapes with sloped wedge regions (Sloped, Sloped Scaled, Hybrid).</summary>
        public bool HasSlopedWedges => _deadZoneShape == DeadZoneShape.SlopedAxial
                                    || _deadZoneShape == DeadZoneShape.SlopedScaledAxial
                                    || _deadZoneShape == DeadZoneShape.Hybrid;

        /// <summary>Steel DZ fill for the radar (#175 competitor item 3): the
        /// dead region as one geometry the plot paints in ashen steel.
        /// Coordinates are fixed to the 200x200 plot (center 100,100 so
        /// 1% of deflection = 1px of radius, matching
        /// StickTrailBehavior.PlotSize). Radial shapes fill an ellipse
        /// (rx/ry = DZ X/Y%), axial shapes fill the cross-band (vertical
        /// band 2*DZX% wide, horizontal band 2*DZY% tall), Hybrid fills
        /// both. Sloped variants reuse the axial cross-band silhouette:
        /// their true wedge region tapers to zero at center, and the band
        /// is the honest at-a-glance stand-in. Frozen; recomputed via
        /// change notification from DeadZoneX/DeadZoneY/DeadZoneShape.</summary>
        public Geometry DeadZoneSteelGeometry
        {
            get
            {
                if (ActiveDirectionalDeadzone.Enabled)
                {
                    var combined = new CombinedGeometry(GeometryCombineMode.Union, MonitorCenterGate, MonitorDirectionalGate);
                    combined.Freeze();
                    return combined;
                }
                double rx = _deadZoneX;   // DZ% of the 100px plot radius == px
                double ry = _deadZoneY;
                Geometry g;
                if (IsRadialShape)
                {
                    g = new EllipseGeometry(new Point(100, 100), rx, ry);
                }
                else if (_deadZoneShape == DeadZoneShape.Square)
                {
                    g = new RectangleGeometry(new Rect(100 - rx, 100 - ry, rx * 2, ry * 2));
                }
                else if (_deadZoneShape == DeadZoneShape.DiagonalCross)
                {
                    // Rotated axes use half-sum/half-difference, so a full
                    // diagonal has unit length in that coordinate frame.
                    double dx = rx * Math.Sqrt(2), dy = ry * Math.Sqrt(2);
                    var group = new GeometryGroup { FillRule = FillRule.Nonzero };
                    group.Children.Add(new RectangleGeometry(new Rect(100 - dx, -100, dx * 2, 400)));
                    group.Children.Add(new RectangleGeometry(new Rect(-100, 100 - dy, 400, dy * 2)));
                    group.Transform = new RotateTransform(-45, 100, 100);
                    g = new CombinedGeometry(GeometryCombineMode.Intersect, group,
                        new RectangleGeometry(new Rect(0, 0, 200, 200)));
                }
                else if (HasSlopedWedges)
                {
                    // Sloped variants (user report 2026-07-04: the axial
                    // cross was wrong for these): four wedges from center
                    // to the plot edges, the exact silhouette the proven
                    // SlopedWedgeGeometryConverter drew. X dies inside the
                    // vertical wedge pair, Y inside the horizontal pair.
                    var geo = new PathGeometry();
                    AddDzWedge(geo, 100, 100, 100 - rx, 0, 100 + rx, 0);
                    AddDzWedge(geo, 100, 100, 100 - rx, 200, 100 + rx, 200);
                    AddDzWedge(geo, 100, 100, 200, 100 - ry, 200, 100 + ry);
                    AddDzWedge(geo, 100, 100, 0, 100 - ry, 0, 100 + ry);
                    g = geo;
                }
                else
                {
                    var group = new GeometryGroup { FillRule = FillRule.Nonzero };
                    group.Children.Add(new RectangleGeometry(new Rect(100 - rx, 0, rx * 2, 200)));
                    group.Children.Add(new RectangleGeometry(new Rect(0, 100 - ry, 200, ry * 2)));
                    if (IsHybridShape)
                        group.Children.Add(new EllipseGeometry(new Point(100, 100), rx, ry));
                    g = group;
                }
                g.Freeze();
                return g;
            }
        }

        private StickMonitorRegions _monitorRegions;
        private StickMonitorRegions MonitorRegions =>
            _monitorRegions ??= StickMonitorRegions.Create(DeadZoneShape, DeadZoneX, DeadZoneY, ActiveInnerArmCurve, ActiveDirectionalDeadzone);

        public Geometry MonitorCenterGate => MonitorRegions.CenterGate;
        public Geometry MonitorDirectionalGate => MonitorRegions.DirectionalGate;

        private void InvalidateMonitorRegions()
        {
            _monitorRegions = null;
            OnPropertyChanged(nameof(MonitorCenterGate));
            OnPropertyChanged(nameof(MonitorDirectionalGate));
        }

        public Geometry NewInnerShapeGeometry =>
            IsSquareInnerShape || IsDiagonalCrossShape ? DeadZoneSteelGeometry : Geometry.Empty;

        // The intersecting diagonal strips are completely dead; the
        // arms outside that center only constrain the direction.
        public Geometry DiagonalDeadCenterGeometry
        {
            get
            {
                if (!IsDiagonalCrossShape) return Geometry.Empty;
                double rx = _deadZoneX * Math.Sqrt(2), ry = _deadZoneY * Math.Sqrt(2);
                var center = new RectangleGeometry(new Rect(100 - rx, 100 - ry, rx * 2, ry * 2));
                center.Transform = new RotateTransform(-45, 100, 100);
                var clipped = new CombinedGeometry(GeometryCombineMode.Intersect, center,
                    new RectangleGeometry(new Rect(0, 0, 200, 200)));
                clipped.Freeze();
                return clipped;
            }
        }

        // Angular guide for the pre-output-shape cardinal sector (not an inner gate).
        public Geometry OuterEdgeRegionGeometry =>
            HasPermanentEdgeRegion ? BuildEdgeRegion(OuterWidthX, OuterWidthY) : Geometry.Empty;

        // Same angular geometry as permanent outer edges. The monitor draws
        // a faint filled preview while armed and the full fill during activation;
        // the preview itself never changes the live output.
        public Geometry TemporaryEdgeRegionGeometry =>
            SupportsOutputShape && TemporaryEdgesEnabled
                ? BuildEdgeRegion(TemporaryWidthX, TemporaryWidthY) : Geometry.Empty;

        private static Geometry BuildEdgeRegion(double wx, double wy)
        {
            if (wx == 0 && wy == 0) return Geometry.Empty;
            var wedges = new PathGeometry { FillRule = FillRule.Nonzero };
            if (wx > 0)
            {
                AddDzWedge(wedges, 100, 100, 200, 100 - wx, 200, 100 + wx);
                AddDzWedge(wedges, 100, 100, 0, 100 + wx, 0, 100 - wx);
            }
            if (wy > 0)
            {
                AddDzWedge(wedges, 100, 100, 100 - wy, 0, 100 + wy, 0);
                AddDzWedge(wedges, 100, 100, 100 + wy, 200, 100 - wy, 200);
            }
            // The wedge shows the configured angular sector all the way to
            // the center. The plot fades it inward as a visual direction guide;
            // runtime correction starts only at the calibrated full-travel rim.
            wedges.Freeze();
            return wedges;
        }

        private static void AddDzWedge(PathGeometry geo,
            double cx, double cy, double x1, double y1, double x2, double y2)
        {
            var fig = new PathFigure { StartPoint = new Point(cx, cy), IsClosed = true, IsFilled = true };
            fig.Segments.Add(new LineSegment(new Point(x1, y1), true));
            fig.Segments.Add(new LineSegment(new Point(x2, y2), true));
            geo.Figures.Add(fig);
        }

        private bool _isCalibrating;
        public bool IsCalibrating
        {
            get => _isCalibrating;
            set => SetProperty(ref _isCalibrating, value);
        }

        // Live preview values (0.0-1.0 normalized for Canvas positioning)
        private double _liveX = 0.5;
        public double LiveX
        {
            get => _liveX;
            set => SetProperty(ref _liveX, value);
        }

        private double _liveY = 0.5;
        public double LiveY
        {
            get => _liveY;
            set => SetProperty(ref _liveY, value);
        }

        private short _rawX;
        public short RawX
        {
            get => _rawX;
            set { if (SetProperty(ref _rawX, value)) { OnPropertyChanged(nameof(OutDisplayX)); OnPropertyChanged(nameof(MonitorOutputX)); OnPropertyChanged(nameof(MonitorOutputAngle)); } }
        }

        private short _rawY;
        public short RawY
        {
            get => _rawY;
            set { if (SetProperty(ref _rawY, value)) { OnPropertyChanged(nameof(OutDisplayY)); OnPropertyChanged(nameof(MonitorOutputY)); OnPropertyChanged(nameof(MonitorOutputAngle)); } }
        }

        /// <summary>The stick's reading before PadForge's pipeline, one axis
        /// each (#175): the axis's own units and its share of the range,
        /// "-644 (49.0%)". Derived from RawPosX and RawPosY. The live view's
        /// table has a column for each axis, so each has its own text.</summary>
        public string InDisplayX => SupportsOutputShape
            ? AxisText(HardwareRawX, (HardwareRawX + 32768.0) / 655.35)
            : AxisText(_rawPosX * 65535.0 - 32768.0, _rawPosX * 100.0);
        public string InDisplayY => SupportsOutputShape
            ? AxisText(HardwareRawY, (HardwareRawY + 32768.0) / 655.35)
            : AxisText(_rawPosY * 65535.0 - 32768.0, _rawPosY * 100.0);

        /// <summary>The stick's output, one axis each, in the same form:
        /// "5678 (58.7%)".</summary>
        public string OutDisplayX => AxisText(_rawX, (_rawX + 32768.0) / 655.35);
        public string OutDisplayY => AxisText(_rawY, (_rawY + 32768.0) / 655.35);

        public string MonitorInputX => SupportsOutputShape
            ? FormatMonitorAxis(HardwareRawX) : FormatMonitorCoordinate((_rawPosX - 0.5) * 2);
        public string MonitorInputY => SupportsOutputShape
            ? FormatMonitorAxis(HardwareRawY) : FormatMonitorCoordinate((0.5 - _rawPosY) * 2);
        public string MonitorOutputX => FormatMonitorAxis(_rawX);
        public string MonitorOutputY => FormatMonitorAxis(_rawY);

        internal static string FormatMonitorAxis(short value)
            => FormatMonitorCoordinate(value < 0 ? value / 32768.0 : value / 32767.0);

        private static string FormatMonitorCoordinate(double value)
        {
            value = double.IsFinite(value) ? Math.Clamp(value, -1, 1) : 0;
            return value.ToString("F5", System.Globalization.CultureInfo.CurrentCulture);
        }

        internal static string AxisText(double units, double percent)
            => $"{(int)Math.Round(units)} ({percent:F1}%)";

        /// <summary>Unprocessed hardware value for calibration (not affected by offset/deadzone).</summary>
        // Raw-stage dot position (0-1, pre-pipeline) for the two-stage
        // XY plot (#175). LiveX/LiveY hold the processed stage.
        public double RawPosX
        {
            get => _rawPosX;
            set { if (SetProperty(ref _rawPosX, value)) { OnPropertyChanged(nameof(InDisplayX)); OnPropertyChanged(nameof(MonitorInputX)); OnPropertyChanged(nameof(MonitorInputAngle)); } }
        }
        private double _rawPosX = 0.5;
        public double RawPosY
        {
            get => _rawPosY;
            set { if (SetProperty(ref _rawPosY, value)) { OnPropertyChanged(nameof(InDisplayY)); OnPropertyChanged(nameof(MonitorInputY)); OnPropertyChanged(nameof(MonitorInputAngle)); } }
        }
        private double _rawPosY = 0.5;

        public short HardwareRawX { get; set; }

        /// <summary>Unprocessed hardware value for calibration (not affected by offset/deadzone).</summary>
        public short HardwareRawY { get; set; }

        // Diagnostic observation only. Never used as an input to tuning.
        // Set alongside HardwareRawX/Y on the UI update path.
        internal StickDiagnosticAxes? MonitorDeviceCommand { get; private set; }
        internal StickDiagnosticAxes? MonitorCombinedCommand { get; private set; }
        internal long MonitorSampleTimestamp { get; private set; }

        internal void RecordMonitorSources(short? deviceX, short? deviceY, short? combinedX, short? combinedY)
        {
            MonitorDeviceCommand = deviceX.HasValue && deviceY.HasValue
                ? new StickDiagnosticAxes(deviceX.Value, deviceY.Value) : null;
            MonitorCombinedCommand = combinedX.HasValue && combinedY.HasValue
                ? new StickDiagnosticAxes(combinedX.Value, combinedY.Value) : null;
            MonitorSampleTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        /// <summary>Raw axis index for X in RawHidState.Axes (custom Extended only, -1 for gamepad).</summary>
        public int AxisXIndex { get; }

        /// <summary>Raw axis index for Y in RawHidState.Axes (custom Extended only, -1 for gamepad).</summary>
        public int AxisYIndex { get; }

        // ── Sensitivity curve charts (using CurveEditor UserControl now) ──

        // Live input values for the CurveEditor's LiveInput binding (normalized 0-1 unsigned).
        private double _liveInputX;
        public double LiveInputX { get => _liveInputX; set => SetProperty(ref _liveInputX, value); }
        private double _liveInputY;
        public double LiveInputY { get => _liveInputY; set => SetProperty(ref _liveInputY, value); }

        public void RebuildCurvePoints() { /* CurveEditor redraws via CurveString binding */ }

        /// <summary>Apply curve using spline LUT. Used by preview and Extended processing.</summary>
        internal static double ApplyCurve(double magnitude, string curveString)
        {
            var lut = CurveLut.GetOrBuild(curveString);
            if (lut == null) return magnitude;
            return CurveLut.Lookup(lut, Math.Clamp(magnitude, 0, 1));
        }

        /// <summary>True on a keyboard-and-mouse slot, where stick 0 is
        /// mouse movement and stick 1 is the scroll wheel. Those are rate
        /// outputs, so the speed multiplier row applies there and only
        /// there: on a gamepad stick the per-axis response curves own the
        /// shaping and a flat multiplier can only clip.</summary>
        public bool IsPointerStick { get; init; }

        /// <summary>True only for the KBM slot's stick 0 (mouse movement).
        /// Gates the Momentum rows: the scroll stick (index 1) is also a
        /// pointer stick but a coasting scroll wheel is kinetic scrolling,
        /// deliberately out of #291's scope.</summary>
        public bool IsMouseStick { get; init; }

        private bool _momentumEnabled;
        /// <summary>Stick trackball (#291): flick the mouse stick and
        /// release, and the cursor keeps traveling on the fling, coasting
        /// to a stop on the same constant-deceleration physics the
        /// touchpad's Momentum uses. Off by default.</summary>
        public bool MomentumEnabled
        {
            get => _momentumEnabled;
            set => SetProperty(ref _momentumEnabled, value);
        }

        private double _momentumGlide = 0.90;
        /// <summary>The coast's friction band, identical to the touchpad's
        /// Momentum Glide: 0.80 full friction, 1.00 frictionless (only
        /// moving the stick stops the cursor), default at the midpoint.</summary>
        public double MomentumGlide
        {
            get => _momentumGlide;
            set => SetProperty(ref _momentumGlide, Math.Clamp(value, 0.80, 1.00));
        }

        private RelayCommand _resetMomentumCommand, _resetMomentumGlideCommand;
        public RelayCommand ResetMomentumCommand =>
            _resetMomentumCommand ??= new RelayCommand(() => MomentumEnabled = false);
        public RelayCommand ResetMomentumGlideCommand =>
            _resetMomentumGlideCommand ??= new RelayCommand(() => MomentumGlide = 0.90);

        public StickConfigItem(int index, string title, int axisXIndex = -1, int axisYIndex = -1,
            string iconLabel = "", bool supportsBoundaryCalibration = false)
        {
            Index = index;
            Title = title;
            AxisXIndex = axisXIndex;
            AxisYIndex = axisYIndex;
            IconLabel = iconLabel ?? string.Empty;
            SupportsBoundaryCalibration = supportsBoundaryCalibration;
            PropertyChanged += OnPresentationSettingChanged;
            // Weak event: no unsubscribe needed.
            Resources.Strings.Strings.CultureChanged += OnCultureChanged;
        }

        /// <summary>Instance accessor over <see cref="CurvePresetNames"/>.
        /// The XAML previously bound the static via x:Static, which WPF
        /// evaluates exactly once, so the static-ctor rebuild above never
        /// reached open views and the preset dropdown kept the old language
        /// after a live switch (owner report 2026-07-16).</summary>
        public string[] CurvePresetChoices => CurvePresetNames;

        private void OnCultureChanged()
        {
            OnPropertyChanged(nameof(TemporaryEdgesStatus));
            OnPropertyChanged(nameof(PermanentEdgesStatus));
            OnPropertyChanged(nameof(OuterEdgeModeText));
            EnsurePresetsCultureCurrent();
            OnPropertyChanged(nameof(CurvePresetChoices));
            OnPropertyChanged(nameof(ResponsePresetIndexX));
            OnPropertyChanged(nameof(ResponsePresetIndexY));
            OnPropertyChanged(nameof(ResponsePresetIndexBoth));
            OnPropertyChanged(nameof(RadialPresetIndex));
            OnPropertyChanged(nameof(ActiveResponsePresetIndex));
            OnPropertyChanged(nameof(PresetNameX));
            OnPropertyChanged(nameof(PresetNameY));
            OnPropertyChanged(nameof(PresetNameBoth));
        }

        // ── Steering mode (v3.4 #94) ──
        // Per-stick steering source kind + tunables. SteeringKind is the
        // MappingSource.Kind the engine dispatches on; the params feed the matching
        // Param* fields on the stick's MappingSet rows at build time.
        // Motion Lean is no longer a per-stick mode — it's the "Motion Lean" INPUT
        // descriptor (picked from the input dropdown like any gyro input; tuning
        // lives on the Gyro group's Motion Steering card). The engine MotionLeanX
        // kind still backs that descriptor's evaluation. A stored "MotionLeanX"
        // here falls back to Linear via IndexOf.
        private static readonly string[] SteeringModeKinds =
            { "Direct", "WindingStick", "AngleToAxisX", "AngleToAxisY" };

        private int _steeringModeIndex; // 0 = Linear (Direct)
        public int SteeringModeIndex
        {
            get => _steeringModeIndex;
            set
            {
                if (SetProperty(ref _steeringModeIndex, Math.Clamp(value, 0, SteeringModeKinds.Length - 1)))
                {
                    OnPropertyChanged(nameof(SteeringKind));
                    OnPropertyChanged(nameof(IsSteeringActive));
                    OnPropertyChanged(nameof(IsWindingMode));
                    OnPropertyChanged(nameof(IsAngleMode));
                }
            }
        }

        /// <summary>The MappingSource.Kind this stick's steering mode maps to
        /// ("Direct" when Linear).</summary>
        public string SteeringKind => SteeringModeKinds[Math.Clamp(_steeringModeIndex, 0, SteeringModeKinds.Length - 1)];

        /// <summary>Sets the mode index from a MappingSource.Kind string (load path).</summary>
        public void SetSteeringKind(string kind)
        {
            int i = Array.IndexOf(SteeringModeKinds, kind ?? "Direct");
            SteeringModeIndex = i >= 0 ? i : 0;
        }

        public bool IsSteeringActive => _steeringModeIndex != 0;
        public bool IsWindingMode => _steeringModeIndex == 1;
        public bool IsAngleMode => _steeringModeIndex == 2 || _steeringModeIndex == 3;

        private double _windRangeDeg = 900;
        public double WindRangeDeg { get => _windRangeDeg; set => SetProperty(ref _windRangeDeg, Math.Clamp(value, 90, 2520)); }
        private double _windPower = 1;
        public double WindPower { get => _windPower; set => SetProperty(ref _windPower, Math.Clamp(value, 0, 4)); }
        private double _windUnwindRate = 1800;
        public double WindUnwindRate { get => _windUnwindRate; set => SetProperty(ref _windUnwindRate, Math.Clamp(value, 0, 10000)); }

        private double _angleInnerDz;
        public double AngleInnerDz { get => _angleInnerDz; set => SetProperty(ref _angleInnerDz, Math.Clamp(value, 0, 89)); }
        private double _angleOuterDz = 10;
        public double AngleOuterDz { get => _angleOuterDz; set => SetProperty(ref _angleOuterDz, Math.Clamp(value, 0, 89)); }

        private double _steerStickDeadZone = 15;
        /// <summary>The stick's radial dead zone for both steering modes, in
        /// percent of full deflection: below it the stick reads as centered,
        /// so no wind accrues and no angle is output. The steering source
        /// reads it as MappingSource.ParamStickDeadzone, since the raw-axis
        /// read under the steering math applies none.</summary>
        public double SteerStickDeadZone { get => _steerStickDeadZone; set => SetProperty(ref _steerStickDeadZone, Math.Clamp(value, 0, 90)); }

        // Motion-lean deadzones + controller orientation moved to PadViewModel's
        // Motion Steering (Gyro group); the per-stick steering modes here are Winding
        // and Angle only, which use the Wind*/Angle* params above.

        private ICommand _resetSteeringModeCommand;
        public ICommand ResetSteeringModeCommand => _resetSteeringModeCommand ??= new RelayCommand(() => SteeringModeIndex = 0);
        private ICommand _resetWindRangeCommand, _resetWindPowerCommand, _resetWindUnwindRateCommand;
        public ICommand ResetWindRangeCommand => _resetWindRangeCommand ??= new RelayCommand(() => WindRangeDeg = 900);
        public ICommand ResetWindPowerCommand => _resetWindPowerCommand ??= new RelayCommand(() => WindPower = 1);
        public ICommand ResetWindUnwindRateCommand => _resetWindUnwindRateCommand ??= new RelayCommand(() => WindUnwindRate = 1800);
        private ICommand _resetAngleInnerDzCommand, _resetAngleOuterDzCommand;
        public ICommand ResetAngleInnerDzCommand => _resetAngleInnerDzCommand ??= new RelayCommand(() => AngleInnerDz = 0);
        public ICommand ResetAngleOuterDzCommand => _resetAngleOuterDzCommand ??= new RelayCommand(() => AngleOuterDz = 10);
        private ICommand _resetSteerStickDeadZoneCommand;
        public ICommand ResetSteerStickDeadZoneCommand => _resetSteerStickDeadZoneCommand ??= new RelayCommand(() => SteerStickDeadZone = 15);

        // ── Reset commands ──

        private ICommand _resetAllCommand;
        public ICommand ResetAllCommand => _resetAllCommand ??= new RelayCommand(() =>
        {
            DeadZoneShape = DeadZoneShape.ScaledRadial;
            InnerArmCurve = "";
            DirectionalDeadzone = "";
            AdaptiveSmoothing = "";
            if (SupportsOutputShape)
            {
                DiagonalStability = "";
                OutputShape = StickOutputShape.Default;
                HybridStrength = 100;
                GainX = 100;
                GainY = 100;
                InvertX = false;
                InvertY = false;
                HybridSideAngle = 30;
                HybridExpansionStart = 65;
                PermanentEdgesEnabled = true;
                OuterWidthX = 0;
                OuterWidthY = 0;
                MaxOutput = 100;
                TemporaryEdgesEnabled = false;
                TemporaryEdgeButton = 0;
                TemporaryWidthX = TemporaryWidthY = 0;
                TemporaryDurationMs = Engine.TemporaryEdgeOptions.DefaultDurationMs;
                SmoothingMs = 0;
                CenterDeadzoneSmoothing = 0;
                AntiSnapbackStrength = 0;
                AntiSnapbackWindowMs = 25;
                JitterAmount = 0;
                JitterAxis = 2;
                CurveMode = 0;
                RadialCurve = RadialResponseCurve.Linear;
            }
            CenterOffsetX = 0; CenterOffsetY = 0;
            if (IsCalibratingBoundary) StopBoundaryCalibration(commit: false);
            // Center calibration is the other in-flight run this reset has to
            // cancel, and it was the one that got missed.
            if (IsCalibrating) StopCalibration();
            BoundaryMap = ""; // #174: Reset All clears the boundary calibration too
            DeadZoneX = 0; DeadZoneY = 0;
            AntiDeadZoneX = 0; AntiDeadZoneY = 0;
            Linear = 0;
            Sensitivity = 1.0;
            SensitivityCurveX = "0,0;1,1"; SensitivityCurveY = "0,0;1,1";
            MaxRangeX = 100; MaxRangeY = 100;
            MaxRangeXNeg = 100; MaxRangeYNeg = 100;
            SteeringModeIndex = 0;
            WindRangeDeg = 900; WindPower = 1; WindUnwindRate = 1800;
            AngleInnerDz = 0; AngleOuterDz = 10;
            SteerStickDeadZone = 15;
            MomentumEnabled = false; MomentumGlide = 0.90;
        });

        private ICommand _resetDeadZoneShapeCommand;
        public ICommand ResetDeadZoneShapeCommand => _resetDeadZoneShapeCommand ??= new RelayCommand(() => DeadZoneShape = DeadZoneShape.ScaledRadial);

        private ICommand _resetCenterOffsetXCommand, _resetCenterOffsetYCommand;
        public ICommand ResetCenterOffsetXCommand => _resetCenterOffsetXCommand ??= new RelayCommand(() => CenterOffsetX = 0);
        public ICommand ResetCenterOffsetYCommand => _resetCenterOffsetYCommand ??= new RelayCommand(() => CenterOffsetY = 0);
        private ICommand _resetDeadZoneXCommand, _resetDeadZoneYCommand;
        public ICommand ResetDeadZoneXCommand => _resetDeadZoneXCommand ??= new RelayCommand(() => DeadZoneX = 0);
        public ICommand ResetDeadZoneYCommand => _resetDeadZoneYCommand ??= new RelayCommand(() => DeadZoneY = 0);
        private ICommand _resetAntiDeadZoneXCommand, _resetAntiDeadZoneYCommand;
        public ICommand ResetAntiDeadZoneXCommand => _resetAntiDeadZoneXCommand ??= new RelayCommand(() => AntiDeadZoneX = 0);
        public ICommand ResetAntiDeadZoneYCommand => _resetAntiDeadZoneYCommand ??= new RelayCommand(() => AntiDeadZoneY = 0);
        private ICommand _resetLinearCommand;
        public ICommand ResetLinearCommand => _resetLinearCommand ??= new RelayCommand(() => Linear = 0);
        private ICommand _resetSensitivityXCommand, _resetSensitivityYCommand;
        private ICommand _resetStickSensitivityCommand;
        public ICommand ResetStickSensitivityCommand => _resetStickSensitivityCommand ??= new RelayCommand(() => Sensitivity = 1.0);
        public ICommand ResetSensitivityXCommand => _resetSensitivityXCommand ??= new RelayCommand(() => SensitivityCurveX = "0,0;1,1");
        public ICommand ResetSensitivityYCommand => _resetSensitivityYCommand ??= new RelayCommand(() => SensitivityCurveY = "0,0;1,1");
        // The up-front pair (#574) resets both axes to the defaults the
        // two per-axis resets above give.
        private ICommand _resetDeadZoneBothCommand, _resetSensitivityBothCommand;
        public ICommand ResetDeadZoneBothCommand => _resetDeadZoneBothCommand ??= new RelayCommand(() => DeadZoneBoth = 0);
        public ICommand ResetSensitivityBothCommand => _resetSensitivityBothCommand ??= new RelayCommand(() => SensitivityCurveBoth = "0,0;1,1");
        private ICommand _resetMaxRangeXCommand, _resetMaxRangeYCommand;
        public ICommand ResetMaxRangeXCommand => _resetMaxRangeXCommand ??= new RelayCommand(() => MaxRangeX = 100);
        public ICommand ResetMaxRangeYCommand => _resetMaxRangeYCommand ??= new RelayCommand(() => MaxRangeY = 100);
        private ICommand _resetMaxRangeXNegCommand, _resetMaxRangeYNegCommand;
        public ICommand ResetMaxRangeXNegCommand => _resetMaxRangeXNegCommand ??= new RelayCommand(() => MaxRangeXNeg = 100);
        public ICommand ResetMaxRangeYNegCommand => _resetMaxRangeYNegCommand ??= new RelayCommand(() => MaxRangeYNeg = 100);

        /// <summary>
        /// Starts center calibration by sampling RawX/RawY over ~0.5s (15 frames)
        /// and setting CenterOffsetX/Y to negate the average drift.
        /// </summary>
        public void StartCalibration()
        {
            if (IsCalibrating) return;
            IsCalibrating = true;

            var samplesX = new List<short>(15);
            var samplesY = new List<short>(15);
            // Held in a field so StopCalibration can reach it. As a local, the
            // run was unstoppable: Reset All zeroed CenterOffsetX/Y and the
            // still-ticking timer wrote its averaged drift back about half a
            // second later, silently undoing the reset.
            var timer = _centerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            timer.Tick += (s, e) =>
            {
                try
                {
                    samplesX.Add(HardwareRawX);
                    samplesY.Add(HardwareRawY);
                    if (samplesX.Count >= 15)
                    {
                        timer.Stop();
                        double avgX = 0, avgY = 0;
                        for (int i = 0; i < samplesX.Count; i++)
                        {
                            avgX += samplesX[i];
                            avgY += samplesY[i];
                        }
                        avgX /= samplesX.Count;
                        avgY /= samplesY.Count;

                        // Negate the drift and convert to percentage of full range
                        CenterOffsetX = Math.Round(-avgX / 32768.0 * 100.0, 1);
                        CenterOffsetY = Math.Round(-avgY / 32768.0 * 100.0, 1);
                        IsCalibrating = false;
                    }
                }
                catch
                {
                    timer.Stop();
                    IsCalibrating = false;
                }
            };
            timer.Start();
        }

        private DispatcherTimer _centerTimer;

        /// <summary>Aborts an in-flight center calibration without committing
        /// its samples. Twin of StopBoundaryCalibration(commit: false).</summary>
        public void StopCalibration()
        {
            if (_centerTimer != null)
            {
                try { _centerTimer.Stop(); } catch { }
                _centerTimer = null;
            }
            IsCalibrating = false;
        }

        // ────────────────────────────────────────────────
        //  Boundary calibration (#174)
        // ────────────────────────────────────────────────

        private string _boundaryMap = "";
        /// <summary>Serialized measured boundary (StickBoundary format). Empty =
        /// uncalibrated, no reshaping. The setter rebuilds the radar overlay and
        /// the circularity readout.</summary>
        public string BoundaryMap
        {
            get => _boundaryMap;
            set
            {
                if (SetProperty(ref _boundaryMap, value ?? ""))
                {
                    RebuildBoundaryVisuals();
                    OnPropertyChanged(nameof(HasBoundaryCalibration));
                    OnPropertyChanged(nameof(BoundaryButtonText));
                }
            }
        }

        public bool HasBoundaryCalibration => !string.IsNullOrEmpty(_boundaryMap);

        /// <summary>Boundary calibration is offered only for the two primary
        /// physical thumbsticks the runtime warp actually covers (Step 3
        /// reshapes sticks 0/1). Set at construction: true for the Xbox/
        /// PlayStation two-stick grid and the Extended primary sticks 0/1,
        /// false for the KBM mouse/scroll pseudo-sticks and Extended custom
        /// sticks 2+ (warp deferred). NOT derived from AxisXIndex, which is -1
        /// for gamepad output and would wrongly hide the default case.</summary>
        public bool SupportsBoundaryCalibration { get; }

        private bool _isCalibratingBoundary;
        public bool IsCalibratingBoundary
        {
            get => _isCalibratingBoundary;
            set { if (SetProperty(ref _isCalibratingBoundary, value)) OnPropertyChanged(nameof(BoundaryButtonText)); }
        }

        private int _boundarySectorsRemaining;
        public int BoundarySectorsRemaining
        {
            get => _boundarySectorsRemaining;
            set { if (SetProperty(ref _boundarySectorsRemaining, value)) OnPropertyChanged(nameof(BoundaryButtonText)); }
        }

        /// <summary>Button caption: idle prompt (Calibrate / Recalibrate), the
        /// live "N sectors left" countdown during a sweep, or the second-lap
        /// prompt once every sector is covered but the two-rotation error-
        /// reduction pass is still running.</summary>
        public string BoundaryButtonText => _isCalibratingBoundary
            ? (_boundarySectorsRemaining > 0
                ? string.Format(Resources.Strings.Strings.Instance.Pad_Sticks_Boundary_Sweeping, _boundarySectorsRemaining)
                : Resources.Strings.Strings.Instance.Pad_Sticks_Boundary_SecondLap)
            : (HasBoundaryCalibration
                ? Resources.Strings.Strings.Instance.Pad_Sticks_Boundary_Recalibrate
                : Resources.Strings.Strings.Instance.Pad_Sticks_Boundary_Calibrate);

        private PointCollection _boundaryPolygonPoints = new();
        /// <summary>Measured boundary as a polygon in the 200x200 radar plot,
        /// bound by the card overlay so the calibration reads as part of the
        /// existing instrument.</summary>
        public PointCollection BoundaryPolygonPoints
        {
            get => _boundaryPolygonPoints;
            private set => SetProperty(ref _boundaryPolygonPoints, value);
        }

        private string _boundaryCircularityText = "";
        public string BoundaryCircularityText
        {
            get => _boundaryCircularityText;
            private set => SetProperty(ref _boundaryCircularityText, value);
        }

        private void RebuildBoundaryVisuals()
        {
            // Convex outline so the radar overlay and the circularity readout
            // reflect the same wedge-free boundary the warp uses.
            var data = StickBoundary.Convexify(StickBoundary.Parse(_boundaryMap));
            BoundaryPolygonPoints = StickBoundary.PlotPolygon(data);
            BoundaryCircularityText = data == null
                ? string.Empty
                : string.Format(Resources.Strings.Strings.Instance.Pad_Sticks_Boundary_Circularity,
                    StickBoundary.Circularity(data));
        }

        private DispatcherTimer _boundaryTimer;
        private double[] _boundaryCapture;
        private bool _boundaryHavePrev;
        private double _boundaryPrevX, _boundaryPrevY;
        private int _boundaryElapsedTicks;
        // Angular travel accumulated near the rim, for the two-rotation
        // requirement. The map is max-only, so a second full lap re-visits
        // every sector and corrects any that lap one only grazed below the
        // true rim (undersampling the auto-commit-on-first-coverage allowed).
        private double _boundaryTravel;
        private double _boundaryPrevAngle;
        private bool _boundaryPrevAngleValid;

        /// <summary>Runs a coverage-driven boundary sweep on a ~60 Hz timer,
        /// growing the map from consecutive raw-position pairs (HardwareRawX/Y,
        /// the pre-tuning source the center calibration also uses) and updating
        /// the live radar. Auto-completes only when every sector is covered AND
        /// at least two full rotations have been swept (the second pass reduces
        /// error: max-only samples can only rise toward the true rim), with a
        /// 30 s safety cap. Clicking again while sweeping commits early.</summary>
        public void StartBoundaryCalibration()
        {
            if (IsCalibratingBoundary) { StopBoundaryCalibration(commit: true); return; }
            IsCalibratingBoundary = true;
            _boundaryCapture = StickBoundary.NewMap();
            _boundaryHavePrev = false;
            _boundaryElapsedTicks = 0;
            _boundaryTravel = 0.0;
            _boundaryPrevAngleValid = false;
            BoundarySectorsRemaining = StickBoundary.SampleCount;

            _boundaryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _boundaryTimer.Tick += (s, e) =>
            {
                try
                {
                    double x = HardwareRawX / 32768.0, y = HardwareRawY / 32768.0;
                    if (_boundaryHavePrev)
                        StickBoundary.UpdateFromSegment(_boundaryCapture, _boundaryPrevX, _boundaryPrevY, x, y);
                    _boundaryPrevX = x; _boundaryPrevY = y; _boundaryHavePrev = true;

                    // Accumulate rim travel: only positions well away from
                    // center count toward the rotation total, so wiggling at
                    // center cannot fake a lap.
                    double r = Math.Sqrt(x * x + y * y);
                    if (r > 0.35)
                    {
                        double a = Math.Atan2(y, x);
                        if (_boundaryPrevAngleValid)
                        {
                            double d = a - _boundaryPrevAngle;
                            if (d > Math.PI) d -= 2 * Math.PI;
                            if (d < -Math.PI) d += 2 * Math.PI;
                            _boundaryTravel += Math.Abs(d);
                        }
                        _boundaryPrevAngle = a;
                        _boundaryPrevAngleValid = true;
                    }
                    else
                    {
                        _boundaryPrevAngleValid = false;
                    }

                    // Show the convex outline live, so the notch a fast transit
                    // paints never appears and snaps out; the user sees a clean
                    // boundary grow.
                    BoundaryPolygonPoints = StickBoundary.PlotPolygon(StickBoundary.Convexify(_boundaryCapture));
                    BoundarySectorsRemaining = StickBoundary.RemainingSectors(_boundaryCapture);

                    _boundaryElapsedTicks++;
                    bool covered = BoundarySectorsRemaining == 0;
                    bool twoLaps = _boundaryTravel >= 4 * Math.PI;
                    if ((covered && twoLaps) || _boundaryElapsedTicks > 1875)
                        StopBoundaryCalibration(commit: true);
                }
                catch { StopBoundaryCalibration(commit: false); }
            };
            _boundaryTimer.Start();
        }

        private void StopBoundaryCalibration(bool commit)
        {
            _boundaryTimer?.Stop();
            _boundaryTimer = null;
            IsCalibratingBoundary = false;
            if (commit && _boundaryCapture != null)
            {
                int filled = StickBoundary.BackfillGaps(_boundaryCapture);
                // Require a genuine sweep (at least half the rim reached) before
                // committing, so a stray click can't save a spike. Store the
                // convex outline so the saved map is wedge-free from the start.
                if (filled >= StickBoundary.SampleCount / 2)
                    BoundaryMap = StickBoundary.Serialize(StickBoundary.Convexify(_boundaryCapture));
                else
                    RebuildBoundaryVisuals(); // discard the partial overlay
            }
            else
            {
                RebuildBoundaryVisuals();
            }
            _boundaryCapture = null;
            _boundaryHavePrev = false;
        }

        private ICommand _calibrateBoundaryCommand;
        public ICommand CalibrateBoundaryCommand =>
            _calibrateBoundaryCommand ??= new RelayCommand(StartBoundaryCalibration);

        private ICommand _resetBoundaryCommand;
        public ICommand ResetBoundaryCommand => _resetBoundaryCommand ??= new RelayCommand(() =>
        {
            if (IsCalibratingBoundary) StopBoundaryCalibration(commit: false);
            BoundaryMap = string.Empty;
        });
    }
}
