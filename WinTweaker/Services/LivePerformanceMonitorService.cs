using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using LibreHardwareMonitor.Hardware;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    public sealed class LivePerformanceMonitorService : IDisposable
    {
        public static LivePerformanceMonitorService Instance { get; } = new LivePerformanceMonitorService();

        /// <summary>Only one snapshot runs at a time; also guards <see cref="_computer"/> and the network counters.</summary>
        private readonly SemaphoreSlim _snapshotGate = new SemaphoreSlim(1, 1);

        /// <summary>LibreHardwareMonitor root. Created lazily on a worker thread; null when unavailable.</summary>
        private Computer? _computer;
        private bool _computerInitAttempted;

        private LivePerformanceSnapshot? _lastSnapshot;

        private long _lastBytesSent;
        private long _lastBytesReceived;
        private DateTime _lastNetworkSampleTime = DateTime.MinValue;
        private volatile bool _disposed;

        private LivePerformanceMonitorService()
        {
            // Intentionally empty: opening LibreHardwareMonitor loads a kernel driver and enumerates hardware,
            // which can take seconds. It happens on the first snapshot, on a thread-pool thread.
        }

        public Task<LivePerformanceSnapshot> GetSnapshotAsync()
        {
            return Task.Run(GetSnapshotSerialized);
        }

        /// <summary>
        /// Returns a snapshot with only RAM fields filled (GlobalMemoryStatusEx). Fast; does not call LibreHardwareMonitor.
        /// Use for live RAM polling so UI updates within ~1s without blocking on WMI or hardware.
        /// </summary>
        public Task<LivePerformanceSnapshot> GetMemoryOnlySnapshotAsync()
        {
            return Task.Run(() =>
            {
                var snapshot = new LivePerformanceSnapshot();
                try
                {
                    ReadMemory(snapshot);
                }
                catch
                {
                    // Ignore; snapshot keeps nulls.
                }
                return snapshot;
            });
        }

        /// <summary>
        /// Runs one snapshot at a time. When a snapshot is already in progress (slow sensors, several pages polling),
        /// the caller gets the most recent finished snapshot instead of starting an overlapping hardware scan.
        /// </summary>
        private LivePerformanceSnapshot GetSnapshotSerialized()
        {
            var entered = false;
            try
            {
                entered = _snapshotGate.Wait(0);
            }
            catch
            {
                // Disposed semaphore etc.
            }

            if (!entered)
            {
                return Volatile.Read(ref _lastSnapshot) ?? CreateBasicSnapshot();
            }

            try
            {
                var snapshot = GetSnapshotInternal();
                Volatile.Write(ref _lastSnapshot, snapshot);
                return snapshot;
            }
            catch
            {
                return Volatile.Read(ref _lastSnapshot) ?? CreateBasicSnapshot();
            }
            finally
            {
                try
                {
                    _snapshotGate.Release();
                }
                catch
                {
                }
            }
        }

        private readonly CpuFrequencyReader _cpuFrequency = new();

        /// <summary>Snapshot without any sensor/driver access (RAM + drives only).</summary>
        private LivePerformanceSnapshot CreateBasicSnapshot()
        {
            var snapshot = new LivePerformanceSnapshot();
            try
            {
                ReadMemory(snapshot);
            }
            catch
            {
            }

            try
            {
                ReadStorage(snapshot);
            }
            catch
            {
            }

            return snapshot;
        }

        /// <summary>Must be called while holding <see cref="_snapshotGate"/>.</summary>
        private LivePerformanceSnapshot GetSnapshotInternal()
        {
            var snapshot = new LivePerformanceSnapshot();

            try
            {
                var computer = EnsureComputer();
                if (computer != null)
                {
                    var hardware = UpdateHardware(computer);
                    ReadCpu(hardware, snapshot);
                    ReadGpu(hardware, snapshot);
                }
            }
            catch
            {
                // Hardware-level failures (blocked/unsigned driver, missing access) just leave sensor values null.
            }

            // No sensor driver (or it reports nothing): take the speed from Windows itself.
            if (snapshot.CpuClockMHz is not > 0)
            {
                snapshot.CpuClockMHz = _cpuFrequency.TryRead();
            }

            try
            {
                ReadMemory(snapshot);
            }
            catch
            {
            }

            try
            {
                ReadNetwork(snapshot);
            }
            catch
            {
            }

            try
            {
                ReadStorage(snapshot);
            }
            catch
            {
            }

            return snapshot;
        }

        /// <summary>
        /// Opens LibreHardwareMonitor once, on the calling (worker) thread. Returns null when it could not be opened;
        /// the attempt is not repeated so a blocked driver does not cost time on every poll.
        /// </summary>
        private Computer? EnsureComputer()
        {
            if (_disposed)
            {
                return null;
            }

            if (_computerInitAttempted)
            {
                return _computer;
            }

            _computerInitAttempted = true;

            Computer? computer = null;
            try
            {
                computer = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                    IsMotherboardEnabled = true,
                    // Fan/pump controllers are probed over USB/HID and can disturb vendor software; not needed here.
                    IsControllerEnabled = false
                };

                computer.Open();
                _computer = computer;
            }
            catch
            {
                // Driver could not be loaded (e.g. blocked by Windows) or hardware enumeration failed.
                _computer = null;
                try
                {
                    computer?.Close();
                }
                catch
                {
                }
            }

            return _computer;
        }

        /// <summary>Refreshes all hardware nodes and returns a flat list (top-level hardware followed by its sub-hardware).</summary>
        private static List<IHardware> UpdateHardware(Computer computer)
        {
            var all = new List<IHardware>();

            try
            {
                var roots = computer.Hardware;
                if (roots == null)
                {
                    return all;
                }

                foreach (var hardware in roots)
                {
                    CollectAndUpdate(hardware, all, 0);
                }
            }
            catch
            {
                // Ignore; hardware data will simply be missing.
            }

            return all;
        }

        private static void CollectAndUpdate(IHardware? hardware, List<IHardware> all, int depth)
        {
            if (hardware == null || depth > 3)
            {
                return;
            }

            try
            {
                hardware.Update();
            }
            catch
            {
                // A single failing node must not stop the others.
            }

            all.Add(hardware);

            try
            {
                var subs = hardware.SubHardware;
                if (subs == null)
                {
                    return;
                }

                foreach (var sub in subs)
                {
                    CollectAndUpdate(sub, all, depth + 1);
                }
            }
            catch
            {
            }
        }

        private static IEnumerable<ISensor> SensorsOf(IHardware hardware, SensorType type)
        {
            ISensor[]? sensors;
            try
            {
                sensors = hardware.Sensors;
            }
            catch
            {
                sensors = null;
            }

            if (sensors == null)
            {
                yield break;
            }

            foreach (var sensor in sensors)
            {
                var match = false;
                try
                {
                    match = sensor != null && sensor.SensorType == type;
                }
                catch
                {
                }

                if (match)
                {
                    yield return sensor!;
                }
            }
        }

        private static string NameOf(ISensor sensor)
        {
            try
            {
                return sensor.Name ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>Sensor value as double, or null when missing / NaN / unreadable.</summary>
        private static double? ValueOf(ISensor? sensor)
        {
            if (sensor == null)
            {
                return null;
            }

            try
            {
                var value = sensor.Value;
                if (!value.HasValue || float.IsNaN(value.Value) || float.IsInfinity(value.Value))
                {
                    return null;
                }

                return value.Value;
            }
            catch
            {
                return null;
            }
        }

        private static bool NameHas(ISensor sensor, string text)
        {
            return NameOf(sensor).Contains(text, StringComparison.OrdinalIgnoreCase);
        }

        private static void ReadCpu(List<IHardware> hardware, LivePerformanceSnapshot snapshot)
        {
            try
            {
                var cpu = hardware.FirstOrDefault(h => SafeType(h) == HardwareType.Cpu);
                if (cpu != null)
                {
                    // Load
                    var loads = SensorsOf(cpu, SensorType.Load).ToList();
                    snapshot.CpuUsagePercent =
                        ValueOf(loads.FirstOrDefault(s => NameHas(s, "CPU Total"))) ??
                        ValueOf(loads.FirstOrDefault(s => NameHas(s, "Total")));

                    // Temperature
                    snapshot.CpuTemperatureC = PickCpuTemperature(SensorsOf(cpu, SensorType.Temperature).ToList());

                    // Clock
                    var clocks = SensorsOf(cpu, SensorType.Clock).ToList();
                    snapshot.CpuClockMHz =
                        ValueOf(clocks.FirstOrDefault(s => NameHas(s, "Core #1"))) ??
                        ValueOf(clocks.FirstOrDefault(s => !NameHas(s, "Bus") && ValueOf(s).HasValue));
                }

                snapshot.CpuFanRpm = PickCpuFan(hardware, cpu);
            }
            catch
            {
            }
        }

        /// <summary>
        /// Intel exposes "CPU Package"; AMD exposes "Core (Tctl/Tdie)" (or "Tctl" / "Tdie"). When neither exists, use the
        /// hottest per-core reading, then any plausible temperature on the CPU node.
        /// </summary>
        private static double? PickCpuTemperature(List<ISensor> temps)
        {
            if (temps.Count == 0)
            {
                return null;
            }

            static bool Plausible(double? v) => v.HasValue && v.Value > 0 && v.Value < 150;

            // 1) Package temperature (Intel, some AMD).
            foreach (var s in temps)
            {
                if (NameHas(s, "Package") && !NameHas(s, "Distance"))
                {
                    var v = ValueOf(s);
                    if (Plausible(v))
                    {
                        return v;
                    }
                }
            }

            // 2) AMD Tctl/Tdie.
            foreach (var s in temps)
            {
                if (NameHas(s, "Tctl") || NameHas(s, "Tdie"))
                {
                    var v = ValueOf(s);
                    if (Plausible(v))
                    {
                        return v;
                    }
                }
            }

            // 3) Hottest core ("Core Max", "Core #n", "CPU Core #n"), ignoring "Distance to TjMax" sensors.
            double? max = null;
            foreach (var s in temps)
            {
                if (!NameHas(s, "Core") || NameHas(s, "Distance") || NameHas(s, "Average"))
                {
                    continue;
                }

                var v = ValueOf(s);
                if (Plausible(v) && (!max.HasValue || v!.Value > max.Value))
                {
                    max = v;
                }
            }

            if (max.HasValue)
            {
                return max;
            }

            // 4) Anything else on the CPU node.
            foreach (var s in temps)
            {
                if (NameHas(s, "Distance"))
                {
                    continue;
                }

                var v = ValueOf(s);
                if (Plausible(v) && (!max.HasValue || v!.Value > max.Value))
                {
                    max = v;
                }
            }

            return max;
        }

        /// <summary>
        /// Fan tachometers live on the motherboard's Super I/O chip (sub-hardware of the motherboard node) or on the
        /// embedded controller, not on the CPU node. Prefer a fan named "CPU", then "Fan #1" (the CPU header on most
        /// boards), then the first spinning fan.
        /// </summary>
        private static double? PickCpuFan(List<IHardware> hardware, IHardware? cpu)
        {
            var fans = new List<ISensor>();

            foreach (var node in hardware)
            {
                var type = SafeType(node);
                if (type == HardwareType.Motherboard ||
                    type == HardwareType.SuperIO ||
                    type == HardwareType.EmbeddedController)
                {
                    fans.AddRange(SensorsOf(node, SensorType.Fan));
                }
            }

            static bool Spinning(double? v) => v.HasValue && v.Value > 0;

            foreach (var fan in fans)
            {
                if (NameHas(fan, "CPU") && !NameHas(fan, "OPT"))
                {
                    var v = ValueOf(fan);
                    if (Spinning(v))
                    {
                        return v;
                    }
                }
            }

            foreach (var fan in fans)
            {
                if (NameHas(fan, "CPU") || string.Equals(NameOf(fan).Trim(), "Fan #1", StringComparison.OrdinalIgnoreCase))
                {
                    var v = ValueOf(fan);
                    if (Spinning(v))
                    {
                        return v;
                    }
                }
            }

            foreach (var fan in fans)
            {
                var v = ValueOf(fan);
                if (Spinning(v))
                {
                    return v;
                }
            }

            // Last resort: some laptops/AIOs report a fan directly on the CPU node.
            if (cpu != null)
            {
                foreach (var fan in SensorsOf(cpu, SensorType.Fan))
                {
                    var v = ValueOf(fan);
                    if (Spinning(v))
                    {
                        return v;
                    }
                }
            }

            return null;
        }

        private static HardwareType? SafeType(IHardware hardware)
        {
            try
            {
                return hardware.HardwareType;
            }
            catch
            {
                return null;
            }
        }

        private static void ReadGpu(List<IHardware> hardware, LivePerformanceSnapshot snapshot)
        {
            try
            {
                // Prefer a discrete card over the integrated GPU.
                var gpu =
                    hardware.FirstOrDefault(h => SafeType(h) == HardwareType.GpuNvidia) ??
                    hardware.FirstOrDefault(h => SafeType(h) == HardwareType.GpuAmd) ??
                    hardware.FirstOrDefault(h => SafeType(h) == HardwareType.GpuIntel);

                if (gpu == null)
                {
                    return;
                }

                var loads = SensorsOf(gpu, SensorType.Load).ToList();
                snapshot.GpuUsagePercent =
                    ValueOf(loads.FirstOrDefault(s => NameHas(s, "GPU Core"))) ??
                    ValueOf(loads.FirstOrDefault(s => NameHas(s, "D3D 3D")));

                var temps = SensorsOf(gpu, SensorType.Temperature).ToList();
                snapshot.GpuTemperatureC =
                    ValueOf(temps.FirstOrDefault(s => NameHas(s, "GPU Core"))) ??
                    ValueOf(temps.FirstOrDefault(s => ValueOf(s).HasValue));

                var clocks = SensorsOf(gpu, SensorType.Clock).ToList();
                snapshot.GpuClockMHz = ValueOf(clocks.FirstOrDefault(s => NameHas(s, "GPU Core")));

                var fans = SensorsOf(gpu, SensorType.Fan).ToList();
                snapshot.GpuFanRpm = ValueOf(fans.FirstOrDefault(s => ValueOf(s).HasValue));
            }
            catch
            {
            }
        }

        private void ReadMemory(LivePerformanceSnapshot snapshot)
        {
            var status = new MEMORYSTATUSEX
            {
                dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX))
            };

            if (!GlobalMemoryStatusEx(ref status))
            {
                return;
            }

            var total = (long)status.ullTotalPhys;
            var free = (long)status.ullAvailPhys;
            var used = total - free;

            snapshot.RamTotalBytes = total;
            snapshot.RamUsedBytes = used;
            snapshot.RamUsagePercent = total > 0 ? used * 100.0 / total : null;
        }

        private void ReadNetwork(LivePerformanceSnapshot snapshot)
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(ni =>
                    ni.OperationalStatus == OperationalStatus.Up &&
                    (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                     ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                     ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet))
                .ToList();

            long totalBytesSent = 0;
            long totalBytesReceived = 0;

            foreach (var ni in interfaces)
            {
                try
                {
                    var stats = ni.GetIPv4Statistics();
                    totalBytesSent += stats.BytesSent;
                    totalBytesReceived += stats.BytesReceived;
                }
                catch
                {
                }
            }

            var now = DateTime.UtcNow;
            if (_lastNetworkSampleTime != DateTime.MinValue)
            {
                var deltaSeconds = (now - _lastNetworkSampleTime).TotalSeconds;
                if (deltaSeconds > 0.2)
                {
                    var deltaSent = totalBytesSent - _lastBytesSent;
                    var deltaReceived = totalBytesReceived - _lastBytesReceived;

                    snapshot.NetworkUploadBytesPerSec = deltaSent / deltaSeconds;
                    snapshot.NetworkDownloadBytesPerSec = deltaReceived / deltaSeconds;
                }
            }

            _lastBytesSent = totalBytesSent;
            _lastBytesReceived = totalBytesReceived;
            _lastNetworkSampleTime = now;
        }

        private void ReadStorage(LivePerformanceSnapshot snapshot)
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady)
                    {
                        continue;
                    }

                    if (drive.DriveType != DriveType.Fixed)
                    {
                        continue;
                    }

                    var total = drive.TotalSize;
                    var free = drive.AvailableFreeSpace;
                    var used = total - free;

                    snapshot.Drives.Add(new StorageDriveSnapshot
                    {
                        Name = drive.Name,
                        TotalBytes = total,
                        UsedBytes = used
                    });
                }
                catch
                {
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            // Wait briefly for a running snapshot so the driver is not closed underneath it.
            var entered = false;
            try
            {
                entered = _snapshotGate.Wait(TimeSpan.FromSeconds(3));
            }
            catch
            {
            }

            try
            {
                _computer?.Close();
            }
            catch
            {
            }
            finally
            {
                _computer = null;
                if (entered)
                {
                    try
                    {
                        _snapshotGate.Release();
                    }
                    catch
                    {
                    }
                }
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
    }
}

