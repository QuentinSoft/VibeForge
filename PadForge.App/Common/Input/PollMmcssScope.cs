using System;
using System.Runtime.InteropServices;

namespace PadForge.Common.Input
{
    // Experiment, not a new default. MMCSS registration belongs to the
    // individual polling thread, and is reverted on that same thread.
    // No realtime priority, affinity changes, or system/GC policy changes.
    internal sealed class PollMmcssScope : IDisposable
    {
        private IntPtr _registration;
        internal string Status { get; private set; }

        internal static bool Requested(string value) =>
            string.Equals(value, "games", StringComparison.OrdinalIgnoreCase);

        internal static PollMmcssScope Enter()
        {
            var scope = new PollMmcssScope { Status = "Default scheduling (MMCSS experiment off)" };
            if (!Requested(Environment.GetEnvironmentVariable("VIBEFORGE_POLL_MMCSS"))) return scope;
            try
            {
                uint index = 0;
                scope._registration = AvSetMmThreadCharacteristicsW("Games", ref index);
                if (scope._registration == IntPtr.Zero)
                    scope.Status = $"MMCSS Games refused by Windows ({Marshal.GetLastWin32Error()}); existing scheduling retained";
                else
                    scope.Status = "MMCSS Games registered; default task priority";
            }
            catch (Exception ex) { scope.Status = "MMCSS unavailable: " + ex.GetType().Name; }
            return scope;
        }

        public void Dispose()
        {
            if (_registration == IntPtr.Zero) return;
            var h = _registration;
            _registration = IntPtr.Zero;
            try { AvRevertMmThreadCharacteristics(h); }
            catch (Exception) { /* Thread exit also retires the registration. */ }
        }

        [DllImport("avrt.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr AvSetMmThreadCharacteristicsW(string taskName, ref uint taskIndex);
        [DllImport("avrt.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
    }
}
