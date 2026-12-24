using PadForge.Common.Input;
using PadForge.Engine.Data;
using Xunit;

namespace PadForge.Tests
{
    public sealed class Dev056CompiledTuningPublicationTests
    {
        private static object Cache(PadSetting profile)
            => InputManager.CompiledGamepadTuningIdentityForTest(profile);

        [Fact]
        public void LiveEditKeepsPreviousSnapshotUntilEntireEditCompletes()
        {
            var profile = new PadSetting { LeftThumbDeadZoneX = "5", RightThumbDeadZoneY = "5" };
            InputManager.TryPrewarmGamepadTuning(profile);
            object previous = Cache(profile);
            using (InputManager.BeginGamepadTuningEdit(profile))
            {
                profile.LeftThumbDeadZoneX = "12";
                Assert.Same(previous, Cache(profile));
                using (InputManager.BeginGamepadTuningEdit(profile))
                {
                    profile.RightThumbDeadZoneY = "21";
                    Assert.Same(previous, Cache(profile));
                }
                Assert.Same(previous, Cache(profile));
            }
            object current = Cache(profile);
            Assert.NotSame(previous, current);
            Assert.Same(current, Cache(profile));
        }

        [Fact]
        public void UnchangedEditDoesNotRecompile()
        {
            var profile = new PadSetting { LeftThumbDeadZoneX = "5" };
            object previous = Cache(profile);
            using (InputManager.BeginGamepadTuningEdit(profile))
                profile.LeftThumbDeadZoneX = new string(new[] { '5' });
            Assert.Same(previous, Cache(profile));
        }

        [Fact]
        public void DisposingAfterExceptionReleasesTheEditGate()
        {
            var profile = new PadSetting { LeftThumbDeadZoneX = "5" };
            object previous = Cache(profile);
            Assert.Throws<System.InvalidOperationException>((System.Action)delegate
            {
                using var edit = InputManager.BeginGamepadTuningEdit(profile);
                profile.LeftThumbDeadZoneX = "9";
                throw new System.InvalidOperationException();
            });
            Assert.NotSame(previous, Cache(profile));
        }
    }
}
