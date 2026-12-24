using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PadForge.Common.Input;
using PadForge.Engine.Data;
using PadForge.Services;

namespace PadForge.Views
{
    public partial class StickDiagnosticsPanel : UserControl
    {
        private InputService _service;
        private StickTraceCapture _capture;
        private StickTraceDocument _document;
        private string _mechanicsReport;
        private PadSetting _capturedProfile;
        private StickTraceTarget _calibrationTarget;
        private PadSetting _calibrationProfile;
        private long _calibrationRevision;
        private int _calibrationSlot;
        private bool _calibrationRight;
        private StickCalibration _proposal, _undo;
        private bool _calibrationPreviewReady;
        private string _calibrationReport;

        private TracePoint[] _replay;
        private string _replayLabel;
        private readonly DispatcherTimer _timer;
        private bool _ready, _visible, _busy;
        private int _version;
        internal event Action ReportChanged;
        internal string Report => _document == null ? null : ReportText.Text;

        public StickDiagnosticsPanel()
        {
            InitializeComponent();
            _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += (_, _) => Tick();
            _ready = true;
        }

        internal void Attach(InputService service) => _service = service;

        internal void SetObservationEnabled(bool enabled, bool closing = false)
        {
            _visible = enabled;
            if (!_ready) return;
            if (!enabled)
            {
                // An explicitly started practice can finish its bounded capture
                // while the player switches to the game. Closing always cancels.
                if (!closing && _capture?.Practice == true) return;
                if (_capture != null) Finish("Capture paused because the diagnostics tab was hidden");
                _timer.Stop();
            }
            else if (_capture == null && SourcePicker.Items.Count == 0) RefreshSources();
        }

        private StickTraceTarget Target => SourcePicker.SelectedItem as StickTraceTarget;
        private bool Right => SidePicker.SelectedIndex == 1;
        private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshSources();
        private void RefreshSources()
        {
            var previous = Target;
            var rows = _service?.StickTraceTargets() ?? Array.Empty<StickTraceTarget>();
            SourcePicker.ItemsSource = rows;
            SourcePicker.SelectedIndex = rows.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(rows,
                t => previous != null && ReferenceEquals(t.Assignment, previous.Assignment)));
            if (rows.Length == 0) CaptureStatus.Text = "No active mapped standard gamepad. Start Vibing, connect a controller and refresh.";
            else if (_document == null) CaptureStatus.Text = "Ready. Choose a source and record.";
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool idle = _capture == null && !_busy;
            CaptureButton.IsEnabled = _capture != null || (idle && Target != null);
            CaptureButton.Content = _capture == null ? "Record 15 s" : "Stop";
            RefreshButton.IsEnabled = SourcePicker.IsEnabled = SidePicker.IsEnabled = idle;
            ImportTraceButton.IsEnabled = idle;
            SaveTraceButton.IsEnabled = idle && _document != null;
            ReplayOriginalButton.IsEnabled = idle && _document != null && _capturedProfile != null;
            ReplayCurrentButton.IsEnabled = idle && _document != null && Target != null;
            ReplayDefaultButton.IsEnabled = idle && _document != null;
            PracticeButton.IsEnabled = idle && Target != null;
            AnalyzeMechanicsButton.IsEnabled = idle && _document != null;
            CalibrationButton.IsEnabled = idle && Target != null;
            ApplyCalibrationButton.IsEnabled = idle && _proposal != null && _calibrationPreviewReady && CalibrationSelectionMatches();
            UndoCalibrationButton.IsEnabled = idle && _undo != null && CalibrationSelectionMatches();

        }

        private void Capture_Click(object sender, RoutedEventArgs e) => StartCapture(false);
        private void Calibration_Click(object sender, RoutedEventArgs e) => StartCapture(true);
        private void Practice_Click(object sender, RoutedEventArgs e) => StartCapture(false, true);

        private void AnalyzeMechanics_Click(object sender, RoutedEventArgs e)
        {
            if (_document == null || _capture != null || _busy) return;
            if (!double.TryParse(MechanicTolerance.Text, out double tolerance) ||
                !double.IsFinite(tolerance) || tolerance < 0 || tolerance > 45)
            {
                CaptureStatus.Text = "Enter an angle tolerance between 0 and 45 degrees.";
                return;
            }
            static ushort Mask(ComboBox picker) =>
                ushort.TryParse((picker.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var mask) ? mask : (ushort)0;
            try
            {
                _mechanicsReport = RocketLeagueMechanicsAnalysis.Describe(_document, Right,
                    MechanicPicker.SelectedIndex, tolerance, Mask(JumpPicker), Mask(RollPicker));
                Render();
            }
            catch (Exception ex) { CaptureStatus.Text = ex.Message; }
        }

        private void StartCapture(bool calibration, bool practice = false)
        {
            if (_capture != null) { Finish("Stopped early"); return; }
            if (!_visible || _busy || Target is not { } target) return;
            try
            {
                // Refuse stale selection rather than record a previously
                // assigned device that is no longer being evaluated.
                if (!_service.StickTraceTargets().Any(t => ReferenceEquals(t.Assignment, target.Assignment) &&
                    ReferenceEquals(t.Device, target.Device))) throw new InvalidOperationException("Controller assignment changed. Refresh sources.");
                if (_undo != null && MessageBox.Show("Starting a new recording discards the previous calibration undo. Continue?",
                    "VibeForge", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                _proposal = _undo = null; _calibrationReport = null; _calibrationPreviewReady = false;
                _capture = StickTraceCapture.Start(target.Assignment, target.Device, calibration, practice);
                _calibrationTarget = target; _calibrationProfile = _capture.LiveProfile;
                _calibrationRevision = _capture.Revision; _calibrationRight = Right; _calibrationSlot = _capture.Slot;
                _document = null; _mechanicsReport = null; _capturedProfile = null; _replay = null; ++_version;
                ReportText.Text = "Recording…";
                ReportChanged?.Invoke();
                PhysicalLine.Points = MappedLine.Points = ProcessedLine.Points = ReplayLine.Points = null;
                _timer.Start(); Tick(); UpdateButtons();
            }
            catch (Exception ex) { CaptureStatus.Text = ex.Message; }
        }

        private void Tick()
        {
            if (_capture == null) return;
            double seconds = _capture.Elapsed;
            if (!_capture.IsCollecting) { Finish(seconds >= _capture.DurationSeconds ? "Completed" : "Capture ended"); return; }
            string phase = seconds < 3 ? "1/3 — keep the chosen stick centered" :
                seconds < 10 ? "2/3 — rotate slowly around the outer rim" : "3/3 — flick and release repeatedly";
            if (_capture.Calibration)
                phase = seconds < 3 ? "1/7 — leave the selected stick centered" :
                    seconds < 10 ? "2/7 — rotate around its entire outer rim" :
                    seconds < 12 ? "3/7 — hold fully LEFT" : seconds < 14 ? "4/7 — hold fully RIGHT" :
                    seconds < 16 ? "5/7 — hold fully UP" : seconds < 18 ? "6/7 — hold fully DOWN" : "7/7 — release and leave centered";
            if (_capture.Practice) phase = "Practice your selected mechanic freely";
            CaptureStatus.Text = $"{phase} • {seconds:F1}/{_capture.DurationSeconds} s • {_capture.Count:N0} samples";
        }

        private void Finish(string reason)
        {
            var capture = _capture;
            if (capture == null) return;
            _capture = null; _timer.Stop();
            capture.Stop(reason);
            var doc = capture.Snapshot();
            if (doc.Frames.Length == 0)
            {
                CaptureStatus.Text = "No fresh mapped samples. Start Vibing, verify the assignment, then record again.";
                ReportText.Text = "No trace recorded.";
                ReportChanged?.Invoke();
                UpdateButtons();
                return;
            }
            _capturedProfile = capture.ProfileSnapshot;
            SetDocument(doc);
            if (capture.Calibration)
            {
                try
                {
                    _proposal = StickCalibration.Recommend(doc, _capturedProfile, _calibrationRight);
                    _calibrationReport = "CALIBRATION — proposal only; nothing applied\nBefore:\n" +
                        StickCalibration.Read(_capturedProfile, _calibrationRight).Describe() +
                        "\nAfter:\n" + _proposal.Describe();
                    var preview = _capturedProfile.CloneDeep();
                    _proposal.Write(preview, _calibrationRight);
                    Render();
                    RunReplay(preview, "proposed calibration");
                }
                catch (Exception ex)
                {
                    _proposal = null; _calibrationReport = "Calibration withheld: " + ex.Message;
                    Render(); UpdateButtons();
                }
            }
        }

        private bool CalibrationSelectionMatches() => _calibrationTarget != null && Target != null &&
            Right == _calibrationRight && ReferenceEquals(Target.Assignment, _calibrationTarget.Assignment) &&
            ReferenceEquals(Target.Device, _calibrationTarget.Device) && Target.Assignment.MapTo == _calibrationSlot;

        private void ApplyCalibration_Click(object sender, RoutedEventArgs e)
        {
            if (_proposal == null || !_calibrationPreviewReady || !CalibrationSelectionMatches()) return;
            if (MessageBox.Show("Apply these center, directional range and inner deadzone corrections to this device and stick? Other tuning remains unchanged.",
                "VibeForge calibration", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try
            {
                var original = StickCalibration.Read(_calibrationProfile, _calibrationRight);
                _calibrationRevision = _service.ApplyStickCalibration(_calibrationTarget, _calibrationProfile, _calibrationRevision, _proposal, _calibrationRight);
                _undo = original; _proposal = null;
                _calibrationReport = "Calibration applied. Selected stick settings updated."; Render();
                CaptureStatus.Text = "Calibration applied. Undo is available until the profile changes or a new capture starts.";
            }
            catch (Exception ex) { CaptureStatus.Text = ex.Message; }
            UpdateButtons();
        }

        private void UndoCalibration_Click(object sender, RoutedEventArgs e)
        {
            if (_undo == null || !CalibrationSelectionMatches()) return;
            try
            {
                _calibrationRevision = _service.ApplyStickCalibration(_calibrationTarget, _calibrationProfile, _calibrationRevision, _undo, _calibrationRight);
                _undo = null; CaptureStatus.Text = "Previous calibration settings restored.";
                _calibrationReport = "Calibration undone. Original settings restored."; Render();
            }
            catch (Exception ex) { CaptureStatus.Text = ex.Message; }
            UpdateButtons();
        }


        private void SetDocument(StickTraceDocument doc)
        {
            _document = doc; _mechanicsReport = null; _replay = null; ++_version;
            CaptureStatus.Text = $"{doc.Completion} • {doc.Frames.Length:N0} samples";
            Render(); UpdateButtons();
        }

        private void SourceChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready) return;
            UpdateButtons();
            if (_document != null) Render();
        }

        private void SideChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready || _busy || _capture != null || _document == null) return;
            _replay = null; _mechanicsReport = null; ++_version; Render(); UpdateButtons();
        }

        private void Render()
        {
            if (_document == null) return;
            var doc = _document;
            bool right = Right;
            // Decimation affects display only; metrics/replay retain all samples.
            int step = Math.Max(1, (doc.Frames.Length + 2999) / 3000);
            PointCollection Create(Func<int, TracePoint> get)
            {
                var points = new PointCollection();
                for (int i = 0; i < doc.Frames.Length; i += step)
                {
                    var p = get(i); points.Add(new Point(140 + 139 * p.Nx, 140 - 139 * p.Ny));
                }
                points.Freeze(); return points;
            }
            PhysicalLine.Points = Create(i => StickTraceAnalysis.Point(doc.Frames[i], right, 0));
            MappedLine.Points = Create(i => StickTraceAnalysis.Point(doc.Frames[i], right, 1));
            ProcessedLine.Points = Create(i => StickTraceAnalysis.Point(doc.Frames[i], right, 2));
            ReplayLine.Points = _replay == null ? null : Create(i => _replay[i]);
            ReportText.Text = (_mechanicsReport == null ? "" : _mechanicsReport + "\n\n") + (CalibrationSelectionMatches() && _calibrationReport != null ? _calibrationReport + "\n\n" : "") + StickTraceAnalysis.Describe(doc, right) +
                (_replay == null ? "" : "\n" + StickTraceAnalysis.Compare(doc, _replay, right, _replayLabel));
            ReportChanged?.Invoke();
        }

        private async void Import_Click(object sender, RoutedEventArgs e)
        {
            var picker = new OpenFileDialog { Filter = "VibeForge trace (*.json)|*.json" };
            if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
            _busy = true; UpdateButtons();
            try
            {
                var doc = await Task.Run(() => StickTraceDocument.Load(picker.FileName));
                _capturedProfile = null; _proposal = null; _calibrationReport = null; _calibrationPreviewReady = false; SetDocument(doc);
            }
            catch (Exception ex) { CaptureStatus.Text = "Trace import failed: " + ex.Message; }
            finally { _busy = false; UpdateButtons(); }
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            var doc = _document;
            if (doc == null) return;
            var picker = new SaveFileDialog { Filter = "VibeForge trace (*.json)|*.json", FileName = "VibeForge-stick-trace.json" };
            if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
            _busy = true; UpdateButtons();
            try { await Task.Run(() => doc.Save(picker.FileName)); CaptureStatus.Text = "Trace saved."; }
            catch (Exception ex) { CaptureStatus.Text = "Trace export failed: " + ex.Message; }
            finally { _busy = false; UpdateButtons(); }
        }

        private void ReplayDefault_Click(object sender, RoutedEventArgs e) => RunReplay(new PadSetting(), "default settings");
        private void ReplayOriginal_Click(object sender, RoutedEventArgs e) => RunReplay(_capturedProfile, "captured settings");
        private void ReplayCurrent_Click(object sender, RoutedEventArgs e)
        {
            try { RunReplay(Target?.Assignment.GetPadSetting()?.CloneDeep(), "selected settings"); }
            catch (Exception ex) { CaptureStatus.Text = ex.Message; }
        }

        private async void RunReplay(PadSetting settings, string label)
        {
            if (settings == null || _document == null || _busy) return;
            var doc = _document; int version = _version; bool right = Right;
            _busy = true; UpdateButtons(); CaptureStatus.Text = "Replaying offline…";
            try
            {
                var results = await Task.Run(() => StickTraceAnalysis.Replay(doc, settings, right));
                if (version != _version) return;
                _replay = results; _replayLabel = label;
                if (label == "proposed calibration") _calibrationPreviewReady = true;
                Render(); CaptureStatus.Text = "Offline replay complete. No controller output was sent.";
            }
            catch (Exception ex) { CaptureStatus.Text = "Replay failed: " + ex.Message; }
            finally { _busy = false; UpdateButtons(); }
        }
    }
}
