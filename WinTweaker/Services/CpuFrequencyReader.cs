using System;
using System.Runtime.InteropServices;

namespace WinTweaker.Services
{
    /// <summary>
    /// Reads the processor's real current speed from Windows performance counters
    /// (the same numbers Task Manager uses), so it works without any hardware driver.
    /// Speed = base frequency × "% Processor Performance" (which goes above 100 % with turbo boost).
    /// </summary>
    internal sealed class CpuFrequencyReader : IDisposable
    {
        private const uint PDH_FMT_DOUBLE = 0x00000200;

        private IntPtr _query;
        private IntPtr _performance;
        private IntPtr _frequency;
        private bool _ready;
        private bool _failed;

        /// <summary>Current speed in MHz, or null when Windows does not provide it.</summary>
        public double? TryRead()
        {
            if (_failed)
                return null;
            try
            {
                if (!_ready)
                {
                    if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0 ||
                        PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out _performance) != 0 ||
                        PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\Processor Frequency", IntPtr.Zero, out _frequency) != 0)
                    {
                        _failed = true;
                        return null;
                    }
                    PdhCollectQueryData(_query); // first sample; the rate counter needs two
                    _ready = true;
                    return null;
                }

                if (PdhCollectQueryData(_query) != 0)
                    return null;
                if (PdhGetFormattedCounterValue(_frequency, PDH_FMT_DOUBLE, out _, out var freq) != 0 || freq.CStatus > 1)
                    return null;
                if (freq.DoubleValue <= 0)
                    return null;
                if (PdhGetFormattedCounterValue(_performance, PDH_FMT_DOUBLE, out _, out var perf) != 0 || perf.CStatus > 1 || perf.DoubleValue <= 0)
                    return freq.DoubleValue; // at least the base speed

                return freq.DoubleValue * perf.DoubleValue / 100.0;
            }
            catch
            {
                _failed = true;
                return null;
            }
        }

        public void Dispose()
        {
            if (_query != IntPtr.Zero)
            {
                try { PdhCloseQuery(_query); } catch { }
                _query = IntPtr.Zero;
            }
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct PDH_FMT_COUNTERVALUE
        {
            [FieldOffset(0)] public uint CStatus;
            [FieldOffset(8)] public double DoubleValue;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
        private static extern int PdhAddEnglishCounter(IntPtr query, string counterPath, IntPtr userData, out IntPtr counter);

        [DllImport("pdh.dll")]
        private static extern int PdhCollectQueryData(IntPtr query);

        [DllImport("pdh.dll")]
        private static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);

        [DllImport("pdh.dll")]
        private static extern int PdhCloseQuery(IntPtr query);
    }
}
