using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PadForge.Common;
using Xunit;

namespace PadForge.Tests
{
    // The test host's driver fence is active; all IOCTLs go to this fake and
    // the journal is exclusively in a temporary directory, never AppData.
    [Collection("SettingsManagerStatics")]
    public sealed class Dev052HidHideOwnershipTests : IDisposable
    {
        private const string Physical = @"HID\VID_F00D&PID_1001\7&1";
        private const string Foreign = @"HID\VID_F00D&PID_1002\7&2";
        private const string Another = @"USB\VID_F00D&PID_1003\7&3";
        private const uint GetBlacklist = 0x80016008;
        private const uint SetBlacklist = 0x8001600C;
        private const uint GetActive = 0x80016010;
        private const uint SetActive = 0x80016014;
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "VibeForge-Dev052-" + Guid.NewGuid().ToString("N"));
        private string Journal => Path.Combine(_folder, "ownership.txt");
        private readonly List<string> _blacklist = new();
        private bool _active;
        private bool _failRead;
        private bool _failWrite;
        private bool _ignoreWrite;
        private int _writes;
        private Action _afterSet;

        public Dev052HidHideOwnershipTests()
        {
            HidHideController.ResetManagedForTests();
            HidHideController.OwnershipJournalPathForTests = Journal;
            HidHideController.IoSeam = Io;
        }

        public void Dispose()
        {
            HidHideController.IoSeam = null;
            HidHideController.OwnershipJournalPathForTests = null;
            HidHideController.ResetManagedForTests();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        private (bool ok, int bytes) Io(uint ioctl, byte[] input, byte[] output)
        {
            switch (ioctl)
            {
                case GetBlacklist:
                    if (_failRead) return (false, 0);
                    var data = Encoding.Unicode.GetBytes(string.Concat(_blacklist.Select(id => id + '\0')) + '\0');
                    if (output == null || output.Length == 0) return (true, data.Length);
                    if (output.Length < data.Length) return (false, 0);
                    data.CopyTo(output, 0);
                    return (true, data.Length);
                case SetBlacklist:
                    _writes++;
                    if (_failWrite) return (false, 0);
                    if (!_ignoreWrite)
                    {
                        _blacklist.Clear();
                        _blacklist.AddRange(Encoding.Unicode.GetString(input).Split('\0', StringSplitOptions.RemoveEmptyEntries));
                    }
                    _afterSet?.Invoke();
                    return (true, input.Length);
                case GetActive:
                    output[0] = _active ? (byte)1 : (byte)0;
                    return (true, 1);
                case SetActive:
                    _active = input[0] != 0;
                    return (true, 0);
                default:
                    return (false, 0);
            }
        }

        private static bool Sync(params string[] ids)
            => HidHideController.SyncManagedDevices(new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase));

        [Fact]
        public void StartStopRestartRestoresExactOwnedIdsAndOriginalInactiveSwitch()
        {
            for (int i = 0; i < 2; i++)
            {
                Assert.True(Sync(Physical));
                Assert.True(HidHideController.ActivateOwnedCloaking());
                Assert.True(_active);
                Assert.Contains(Physical, _blacklist);
                Assert.True(HidHideController.ReleaseOwnedDevicesWithRetry(1));
                Assert.Empty(_blacklist);
                Assert.False(_active);
                Assert.False(HidHideController.HasManagedDevices);
                Assert.DoesNotContain(Physical, File.ReadAllText(Journal));
            }
        }

        [Fact]
        public void PreexistingMatchingAndUnrelatedEntriesAreNeverClaimed()
        {
            _active = true;
            _blacklist.Add(Foreign);
            _blacklist.Add(Another);
            Assert.True(Sync(Foreign, Physical));
            Assert.False(HidHideController.IsManagedDevice(Foreign));
            Assert.True(HidHideController.IsManagedDevice(Physical));
            Assert.True(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            Assert.Equal(new[] { Foreign, Another }, _blacklist);
            Assert.True(_active);
        }

        [Fact]
        public void JournalExistsBeforeSetAndCrashRecoveryPreservesForeignNodes()
        {
            _active = true;
            _blacklist.Add(Foreign);
            _afterSet = () => Assert.Contains(Physical, File.ReadAllText(Journal));
            Assert.True(Sync(Physical));
            _afterSet = null;
            HidHideController.ResetManagedForTests(); // Process memory is lost, disk and driver persist.
            _blacklist.Add(Another);
            Assert.True(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            Assert.Equal(new[] { Foreign, Another }, _blacklist);
            Assert.True(_active);
        }

        [Fact]
        public void CrashAfterDriverSetBeforeReadbackStillRecovers()
        {
            _blacklist.Add(Foreign);
            _afterSet = () => throw new InvalidOperationException("simulated process termination after SET");
            Assert.Throws<InvalidOperationException>(() => Sync(Physical));
            Assert.Contains(Physical, File.ReadAllText(Journal));
            _afterSet = null;
            HidHideController.ResetManagedForTests();
            Assert.True(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            Assert.Equal(new[] { Foreign }, _blacklist);
        }

        [Fact]
        public void InvalidOwnershipJournalNeverClearsOrAddsDevices()
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Journal, "invalid ownership format");
            _blacklist.Add(Foreign);
            Assert.False(Sync(Physical));
            Assert.False(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            Assert.Equal(0, _writes);
            Assert.Equal(new[] { Foreign }, _blacklist);
        }

        [Fact]
        public void FailedReadNeverWritesAndNextLaunchCanRetry()
        {
            Assert.True(Sync(Physical));
            _blacklist.Add(Foreign);
            _failRead = true;
            int writes = _writes;
            Assert.False(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            Assert.Equal(writes, _writes);
            Assert.Contains(Physical, File.ReadAllText(Journal));
            HidHideController.ResetManagedForTests();
            _failRead = false;
            Assert.True(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            Assert.Equal(new[] { Foreign }, _blacklist);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FailedOrSilentlyDroppedRemovalDoesNotForgetOwnership(bool explicitFailure)
        {
            Assert.True(Sync(Physical));
            _failWrite = explicitFailure;
            _ignoreWrite = !explicitFailure;
            Assert.False(Sync());
            Assert.Contains(Physical, _blacklist);
            Assert.Contains(Physical, File.ReadAllText(Journal));
            Assert.False(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            _failWrite = _ignoreWrite = false;
            HidHideController.ResetManagedForTests();
            Assert.True(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            Assert.Empty(_blacklist);
        }

        [Fact]
        public void FailedJournalWritePreventsNewHiding()
        {
            Directory.CreateDirectory(_folder);
            // Destination exists as a directory; atomic replacement must fail.
            Directory.CreateDirectory(Journal);
            Assert.False(Sync(Physical));
            Assert.Equal(0, _writes);
            Assert.Empty(_blacklist);
        }

        [Fact]
        public void RecoveryRestoresOnlyOwnedGlobalActivation()
        {
            Assert.True(Sync(Physical));
            Assert.True(HidHideController.ActivateOwnedCloaking());
            HidHideController.ResetManagedForTests();
            Assert.True(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            Assert.False(_active);
        }

        [Fact]
        public void SharedSwitchIsNotTurnedOffWhenAnotherApplicationAddsAnEntry()
        {
            Assert.True(Sync(Physical));
            Assert.True(HidHideController.ActivateOwnedCloaking());
            _blacklist.Add(Foreign);
            Assert.True(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            Assert.Equal(new[] { Foreign }, _blacklist);
            Assert.True(_active);
        }

        [Fact]
        public void InactiveForeignBlacklistIsNotActivatedByVibeForge()
        {
            _blacklist.Add(Foreign);
            Assert.True(Sync(Physical));
            Assert.False(HidHideController.ActivateOwnedCloaking());
            Assert.False(_active);
            Assert.True(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            Assert.Equal(new[] { Foreign }, _blacklist);
        }

        [Fact]
        public void UnknownLegacyEntriesAreNotGuessedOrPurged()
        {
            _blacklist.Add(Physical);
            _active = true;
            Assert.True(HidHideController.ReleaseOwnedDevicesWithRetry(1));
            Assert.Equal(new[] { Physical }, _blacklist);
            Assert.Equal(0, _writes);
            Assert.True(_active);
        }
    }
}
