using System;
using System.Reflection;
using System.Threading;
using PadForge.Common.Input;
using PadForge.Engine.Data;
using PadForge.Services;
using Xunit;

namespace PadForge.Tests
{
    // Audio scheduling helper and device online notification behavior.
    [Collection("SettingsManagerStatics")]
    public class VoiceWorkerWaitTests
    {
        [Fact]
        public void TheWait_IsTheSoonestDueTime_OrNone()
        {
            Assert.Equal(Timeout.Infinite, VoiceMacroService.NextWaitMs(1000, Array.Empty<long>()));
            Assert.Equal(Timeout.Infinite, VoiceMacroService.NextWaitMs(1000, new long[] { 0 }));
            Assert.Equal(4000, VoiceMacroService.NextWaitMs(1000, new long[] { 9000, 5000, 0 }));
            // A due time already passed makes the next turn at once.
            Assert.Equal(1, VoiceMacroService.NextWaitMs(1000, new long[] { 500 }));
        }

        [Fact]
        public void ARowsOnlineChange_ReachesEveryListener_Once()
        {
            int thread = Environment.CurrentManagedThreadId;
            int ui = 0, voice = 0;
            Action uiWake = () => { if (Environment.CurrentManagedThreadId == thread) ui++; };
            Action thrower = () => { if (Environment.CurrentManagedThreadId == thread) throw new InvalidOperationException(); };
            Action voiceWake = () => { if (Environment.CurrentManagedThreadId == thread) voice++; };
            UserDevice.OnlineNotice += uiWake;
            UserDevice.OnlineNotice += thrower;
            UserDevice.OnlineNotice += voiceWake;
            try
            {
                var ud = new UserDevice();
                ud.IsOnline = true;
                ud.IsOnline = true;
                ud.IsOnline = false;
                Assert.Equal(2, ui);
                Assert.Equal(2, voice);
            }
            finally
            {
                UserDevice.OnlineNotice -= uiWake;
                UserDevice.OnlineNotice -= thrower;
                UserDevice.OnlineNotice -= voiceWake;
            }
            Assert.Null(typeof(UserDevice).GetField("OnlineChanged"));
        }

    }
}
