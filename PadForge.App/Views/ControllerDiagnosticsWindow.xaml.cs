using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using PadForge.Common.Input;
using PadForge.Services;

namespace PadForge.Views
{
    public partial class ControllerDiagnosticsWindow : DialogWindow
    {
        private readonly InputService _service;
        private readonly DispatcherTimer _timer;
        private LivePerformanceSession _session;
        private LivePerformanceSession.Snapshot _lastPerformance;
        private string _lastConnectionReport;
        private DateTime _nextConnections, _lastUpdate;
        private bool _ready, _closed, _busy;
        private Window _observedOwner;

        public ControllerDiagnosticsWindow(InputService service)
        {
            _service = service;
            InitializeComponent();
            StickPanel.Attach(service);
            StickPanel.ReportChanged += UpdateExportButton;
            _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _timer.Tick += Timer_Tick;
            Loaded += (_, _) =>
            {
                if (_ready) return;
                _ready = true;
                _observedOwner = Owner;
                if (_observedOwner != null)
                {
                    _observedOwner.StateChanged += VisibilityChanged;
                    _observedOwner.IsVisibleChanged += OwnerVisibilityChanged;
                }
                UpdateCollection();
            };
            IsVisibleChanged += (_, _) => UpdateCollection();
            StateChanged += VisibilityChanged;
            Closed += (_, _) =>
            {
                _closed = true;
                _timer.Stop();
                _timer.Tick -= Timer_Tick;
                if (_observedOwner != null)
                {
                    _observedOwner.StateChanged -= VisibilityChanged;
                    _observedOwner.IsVisibleChanged -= OwnerVisibilityChanged;
                    _observedOwner = null;
                }
                StopCollection();
                StickPanel.SetObservationEnabled(false, closing: true);
            };
        }

        private bool CanObserve => _ready && !_closed && IsVisible && WindowState != WindowState.Minimized &&
            (Owner == null || (Owner.IsVisible && Owner.WindowState != WindowState.Minimized));

        private void VisibilityChanged(object sender, EventArgs e) => UpdateCollection();
        private void OwnerVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateCollection();

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready || !ReferenceEquals(e.Source, Tabs)) return;
            _nextConnections = DateTime.MinValue;
            if (ConnectionsTab.IsSelected) ConnectionState.Text = "Refreshing controller inventory…";
            UpdateCollection();
            UpdateExportButton();
        }

        private void LiveEnabled_Changed(object sender, RoutedEventArgs e) => UpdateCollection();

        private void UpdateCollection()
        {
            if (!_ready || _closed) return;
            StickPanel.SetObservationEnabled(CanObserve && StickTab.IsSelected);
            bool collect = CanObserve && PerformanceTab.IsSelected && LiveEnabled.IsChecked == true;
            if (collect || (CanObserve && ConnectionsTab.IsSelected)) _timer.Start();
            else _timer.Stop();
            if (collect && _session == null)
            {
                _session = LivePerformanceSession.Start();
                _lastUpdate = DateTime.UtcNow;
                _lastPerformance = null;
                MetricRows.ItemsSource = null;
                PerformanceSummary.Text = "";
                PerformanceState.Text = "Waiting for active polling samples…";
            }
            else if (!collect)
            {
                StopCollection();
                PerformanceState.Text = LiveEnabled.IsChecked == true ? "Collection paused." : "Collection is off.";
                if (_lastPerformance != null) PerformanceSummary.Text = "Last completed window:\n" + _lastPerformance.Status;
            }
            UpdateExportButton();
        }

        private void StopCollection()
        {
            _session?.Stop();
            _session = null;
        }

        private async void Timer_Tick(object sender, EventArgs e)
        {
            if (!CanObserve || _busy) return;
            _busy = true;
            try
            {
                if (PerformanceTab.IsSelected && _session is { } session)
                {
                    var snapshot = await Task.Run(session.TakeSnapshot);
                    if (_closed || !ReferenceEquals(session, _session)) return;
                    if (snapshot != null)
                    {
                        _lastPerformance = snapshot;
                        _lastUpdate = DateTime.UtcNow;
                        PerformanceState.Text = "Latest completed polling window";
                        PerformanceSummary.Text = snapshot.Status;
                        MetricRows.ItemsSource = snapshot.Metrics;
                    }
                    else if (DateTime.UtcNow - _lastUpdate > TimeSpan.FromSeconds(3))
                    {
                        PerformanceState.Text = "No fresh polling data. Start Vibing or reconnect a controller.";
                    }
                }
                else if (ConnectionsTab.IsSelected && DateTime.UtcNow >= _nextConnections)
                {
                    _nextConnections = DateTime.UtcNow.AddSeconds(3);
                    DiagnosticInventory inventory = _service?.CaptureControllerDiagnostics();
                    if (inventory == null) { ConnectionState.Text = "Engine inventory unavailable or busy; retrying…"; return; }
                    string report = await Task.Run(() => ControllerDiagnostics.ReadReport(inventory));
                    if (_closed || !CanObserve || !ConnectionsTab.IsSelected) return;
                    _lastConnectionReport = report;
                    ConnectionReport.Text = report;
                    ConnectionState.Text = "Updated " + DateTime.Now.ToString("HH:mm:ss") + " • refreshes every 3 seconds";
                }
            }
            catch (Exception ex)
            {
                if (!_closed)
                {
                    if (PerformanceTab.IsSelected) PerformanceState.Text = "Diagnostics unavailable: " + ex.GetType().Name;
                    else ConnectionState.Text = "Diagnostics unavailable: " + ex.GetType().Name;
                }
            }
            finally
            {
                _busy = false;
                if (!_closed) UpdateExportButton();
            }
        }

        private void UpdateExportButton()
        {
            if (!_ready || _closed) return;
            ExportButton.IsEnabled = StickTab.IsSelected ? StickPanel.Report != null :
                PerformanceTab.IsSelected ? _lastPerformance != null : _lastConnectionReport != null;
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            bool performance = PerformanceTab.IsSelected;
            string report = StickTab.IsSelected ? StickPanel.Report : performance ? _lastPerformance?.Report : _lastConnectionReport;
            if (string.IsNullOrEmpty(report)) return;
            var dialog = new SaveFileDialog { Filter = "Text report (*.txt)|*.txt",
                FileName = "VibeForge-" + (StickTab.IsSelected ? "stick-" : performance ? "performance-" : "connections-") + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt" };
            if (dialog.ShowDialog(this) != true) return;
            try { File.WriteAllText(dialog.FileName, report); }
            catch (Exception ex) { System.Windows.MessageBox.Show(this, "Could not save report: " + ex.Message, "VibeForge diagnostics"); }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
