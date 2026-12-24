using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using PadForge.Common;
using PadForge.Common.Input;
using PadForge.Services;
using PadForge.Services.Automation;

namespace PadForge
{
    public partial class MainWindow
    {
        private DispatcherTimer _gameProfileTimer;
        private bool _gameScanBusy;
        private long _gameMonitorGeneration;
        private readonly GameLaunchSession _gameLaunchSession = new();

        private void StartGameProfileMonitor()
        {
            _gameProfileTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _gameProfileTimer.Tick += GameProfileTick;
            RefreshGameProfileMonitor();
        }

        private void RefreshGameProfileMonitor()
        {
            if (_gameProfileTimer == null) return;
            ++_gameMonitorGeneration;
            if (GameLaunchEnabled)
            {
                _gameProfileTimer.Start();
                GameProfileTick(null, EventArgs.Empty);
            }
            else
            {
                _gameProfileTimer.Stop();
                _gameLaunchSession.Clear();
            }
        }

        private bool GameLaunchEnabled => !_shutdownStarted &&
            _viewModel.Settings.EnableAutoProfileSwitching;

        private (string Id, string Paths)[] GameRules() =>
            SettingsManager.Profiles.Where(p => !string.IsNullOrWhiteSpace(p.ExecutableNames))
                .Select(p => (p.Id, p.ExecutableNames)).ToArray();

        private async void GameProfileTick(object sender, EventArgs e)
        {
            if (!GameLaunchEnabled) { _gameLaunchSession.Clear(); return; }
            if (_gameScanBusy) return;
            _gameScanBusy = true;
            try
            {
                var rules = GameRules();
                long generation = _gameMonitorGeneration;
                string[] running = rules.Length == 0 ? Array.Empty<string>() : await Task.Run(() =>
                {
                    var processes = RunningProcessList.Read();
                    return processes == null ? null : GameLaunchSession.Match(rules, processes.Select(p => p.Path));
                });
                // A disabled and subsequently re-enabled monitor must not
                // accept a discovery result from its previous session.
                if (!GameLaunchEnabled || generation != _gameMonitorGeneration ||
                    !rules.SequenceEqual(GameRules()) || running == null) return;
                _gameLaunchSession.Observe(running, _viewModel.Settings.AutoVibingOnGameLaunch,
                    SettingsManager.ExternalProfilePinActive, SettingsManager.ActiveProfileId,
                    _inputService.ManualProfileSwitchVersion, _inputService.EngineLifecycleVersion, ReadEngineState(),
                    ApplyGameLaunchProfile, () =>
                    {
                        StartEngine();
                        return (ReadEngineState(), _inputService.EngineLifecycleVersion);
                    }, StopEngine);
            }
            catch (Exception ex)
            {
                _gameLaunchSession.Pause();
                _viewModel.StatusText = "Game profile automation paused: " + ex.Message;
            }
            finally { _gameScanBusy = false; }
        }

        private string ApplyGameLaunchProfile(string id)
        {
            string target = SettingsManager.Profiles.Any(p => p.Id == id) ? id : null;
            if (target != SettingsManager.ActiveProfileId)
            {
                _inputService.ApplyGameLaunchProfile(target);
                _settingsService.MarkDirty();
            }
            return SettingsManager.ActiveProfileId;
        }
    }
}
