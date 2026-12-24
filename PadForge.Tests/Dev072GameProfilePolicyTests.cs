using System;
using System.Collections.Generic;
using PadForge.Services;
using PadForge.Services.Automation;
using Xunit;

namespace PadForge.Tests
{
    public sealed class Dev072GameProfilePolicyTests
    {
        private sealed class Fixture
        {
            private readonly GameLaunchSession session = new();
            internal string Active = "original";
            internal long ManualVersion, EngineVersion;
            internal bool Auto = true, Pinned, FailStart;
            internal AutomationEngineState State = AutomationEngineState.Stopped;
            internal int Starts, Stops;
            internal List<string> Activations = new();

            internal void Observe(params string[] running) => session.Observe(running, Auto, Pinned, Active,
                ManualVersion, EngineVersion, State,
                id => { Activations.Add(id); return Active = id; },
                () => { Starts++; EngineVersion++; State = FailStart ? AutomationEngineState.Stopped : AutomationEngineState.Running; return (State, EngineVersion); },
                () => { Stops++; EngineVersion++; State = AutomationEngineState.Stopping; });
        }

        [Fact]
        public void MatchesFullExecutablePathsIgnoringCaseInsteadOfProcessNames()
        {
            var rules = new[] { ("A", @"C:\Games\RL\RocketLeague.exe|D:\RL\RocketLeague.exe"), ("B", @"C:\Other\RocketLeague.exe"), ("C", "") };
            Assert.Equal(new[] { "A" }, GameLaunchSession.Match(rules, new[] { @"d:\rl\ROCKETLEAGUE.EXE", @"E:\RL\RocketLeague.exe" }));
            Assert.Empty(GameLaunchSession.Match(rules, new[] { @"E:\RL\RocketLeague.exe", "RocketLeague.exe" }));
        }

        [Fact]
        public void AutomaticallyOwnedEngineStopsOnlyAfterConfirmedExitAndRestoresProfileAfterStop()
        {
            var f = new Fixture();
            f.Observe("A"); Assert.Equal("A", f.Active); Assert.Equal(1, f.Starts);
            f.Observe("A"); Assert.Equal(1, f.Starts);
            f.Observe(); Assert.Equal(0, f.Stops);
            f.Observe((string[])null); Assert.Equal(0, f.Stops);
            f.Observe("A"); f.Observe(); Assert.Equal(0, f.Stops);
            f.Observe(); Assert.Equal(1, f.Stops); Assert.Equal("A", f.Active);
            f.Observe(); Assert.Equal("A", f.Active);
            f.State = AutomationEngineState.Stopped;
            f.Observe(); Assert.Equal("original", f.Active); Assert.Equal(1, f.Stops);
        }

        [Fact]
        public void NeverStopsManuallyStartedEngineOnGameExit()
        {
            var f = new Fixture { State = AutomationEngineState.Running, EngineVersion = 4 };
            f.Observe("A"); Assert.Equal("A", f.Active); Assert.Equal(0, f.Starts);
            f.Observe(); f.Observe();
            Assert.Equal("original", f.Active); Assert.Equal(0, f.Stops);
            Assert.Equal(AutomationEngineState.Running, f.State);
        }

        [Fact]
        public void DebouncesSwitchEvenWhenInitialProfileWasAlreadyARunningGame()
        {
            var f = new Fixture { Active = "A", Auto = false };
            f.Observe("A", "B"); f.Observe("B");
            Assert.Equal("A", f.Active);
            f.Observe("A", "B"); f.Observe("B");
            Assert.Equal("A", f.Active);
            f.Observe("B"); Assert.Equal("B", f.Active);
            f.Observe(); f.Observe();
            Assert.Equal("A", f.Active);
            Assert.Equal(new[] { "B", "A" }, f.Activations);
        }

        [Fact]
        public void ManualProfileOrLifecycleChangesSuppressAutomationUntilNewSession()
        {
            var f = new Fixture();
            f.Observe("A");
            f.Active = "manual"; f.ManualVersion++;
            f.Observe("A"); f.Observe("B"); f.Observe(); f.Observe();
            Assert.Equal("manual", f.Active); Assert.Equal(0, f.Stops);
            f.Observe("B"); Assert.Equal("B", f.Active);
            f.EngineVersion++; f.State = AutomationEngineState.Stopped;
            f.Observe("B"); f.Observe("B");
            Assert.Equal(1, f.Starts);
            f.Observe(); f.Observe(); Assert.Equal("B", f.Active);
        }

        [Fact]
        public void PinnedProfileAndFailedStartAreNotRetriedWithinSession()
        {
            var f = new Fixture { Pinned = true };
            f.Observe("A"); f.Pinned = false; f.Observe("A");
            Assert.Equal("original", f.Active); Assert.Equal(0, f.Starts);
            f.Observe(); f.Observe();
            f.FailStart = true;
            f.Observe("A"); f.Observe("A"); f.Observe("B");
            Assert.Equal(1, f.Starts);
            f.Observe(); f.Observe(); f.FailStart = false; f.Observe("B");
            Assert.Equal("B", f.Active); Assert.Equal(2, f.Starts);
        }

        [Fact]
        public void ManualRestartDuringAutomaticTeardownDoesNotRestoreOrOverwriteSelection()
        {
            var f = new Fixture();
            f.Observe("A"); f.Observe(); f.Observe();
            f.State = AutomationEngineState.Running; f.EngineVersion++;
            f.Active = "manual"; f.ManualVersion++;
            f.Observe("B"); f.Observe("B");
            Assert.Equal("manual", f.Active); Assert.Equal(1, f.Starts); Assert.Equal(1, f.Stops);
        }
    }
}
