using System;
using System.Runtime.InteropServices;
using System.Text;

namespace LiteHUD
{
    public struct GpuMetrics
    {
        public bool Available;
        public string Name;
        public string ShortName;
        public int TemperatureC;
        public int UtilizationGpu;
        public int UtilizationMem;
        public double VramUsedGb;
        public double VramTotalGb;
        public double PowerWatts;
        public double PowerLimitWatts;
        public int ClockGraphicsMhz;
        public int ClockMemoryMhz;
        public int FanSpeedPercent;
        public bool HasFanSpeed;
    }

    public sealed class NvmlMonitor : IDisposable
    {
        private const int NVML_SUCCESS = 0;
        private const uint NVML_TEMPERATURE_GPU = 0;
        private const uint NVML_CLOCK_GRAPHICS = 0;
        private const uint NVML_CLOCK_MEM = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlUtilization
        {
            public uint gpu;
            public uint memory;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlMemory
        {
            public ulong total;
            public ulong free;
            public ulong used;
        }

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlInit_v2();

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlShutdown();

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetCount_v2(out uint deviceCount);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensorType, out uint temp);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization utilization);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NvmlMemory memory);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint powerMilliwatts);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetPowerManagementLimit(IntPtr device, out uint limitMilliwatts);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetClockInfo(IntPtr device, uint clockType, out uint clockMhz);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint speedPercent);

        private bool _initialized;
        private IntPtr _deviceHandle;
        private string _gpuName;
        private string _shortName;

        public bool IsAvailable { get { return _initialized && _deviceHandle != IntPtr.Zero; } }

        public NvmlMonitor()
        {
            _gpuName = "GPU N/A";
            _shortName = "GPU";
            try
            {
                if (nvmlInit_v2() == NVML_SUCCESS)
                {
                    _initialized = true;
                    uint count;
                    if (nvmlDeviceGetCount_v2(out count) == NVML_SUCCESS && count > 0)
                    {
                        if (nvmlDeviceGetHandleByIndex_v2(0, out _deviceHandle) == NVML_SUCCESS)
                        {
                            StringBuilder sb = new StringBuilder(128);
                            if (nvmlDeviceGetName(_deviceHandle, sb, 128) == NVML_SUCCESS)
                            {
                                _gpuName = sb.ToString().Trim();
                                _shortName = ShortenGpuName(_gpuName);
                            }
                        }
                    }
                }
            }
            catch
            {
                _initialized = false;
                _deviceHandle = IntPtr.Zero;
            }
        }

        private static string ShortenGpuName(string full)
        {
            if (string.IsNullOrEmpty(full)) return "GPU";
            string s = full;
            s = s.Replace("NVIDIA GeForce ", "");
            s = s.Replace("NVIDIA ", "");
            s = s.Replace("GeForce ", "");
            s = s.Replace("Laptop GPU", "M");
            if (s.Length > 18) s = s.Substring(0, 18);
            return s.Trim();
        }

        public GpuMetrics Sample()
        {
            GpuMetrics m = new GpuMetrics();
            m.Available = IsAvailable;
            m.Name = _gpuName;
            m.ShortName = _shortName;

            if (!IsAvailable) return m;

            try
            {
                uint temp;
                if (nvmlDeviceGetTemperature(_deviceHandle, NVML_TEMPERATURE_GPU, out temp) == NVML_SUCCESS)
                    m.TemperatureC = (int)temp;

                NvmlUtilization util;
                if (nvmlDeviceGetUtilizationRates(_deviceHandle, out util) == NVML_SUCCESS)
                {
                    m.UtilizationGpu = (int)util.gpu;
                    m.UtilizationMem = (int)util.memory;
                }

                NvmlMemory mem;
                if (nvmlDeviceGetMemoryInfo(_deviceHandle, out mem) == NVML_SUCCESS)
                {
                    const double GB = 1024.0 * 1024.0 * 1024.0;
                    m.VramUsedGb = mem.used / GB;
                    m.VramTotalGb = mem.total / GB;
                }

                uint powerMw;
                if (nvmlDeviceGetPowerUsage(_deviceHandle, out powerMw) == NVML_SUCCESS)
                    m.PowerWatts = powerMw / 1000.0;

                uint limitMw;
                if (nvmlDeviceGetPowerManagementLimit(_deviceHandle, out limitMw) == NVML_SUCCESS)
                    m.PowerLimitWatts = limitMw / 1000.0;

                uint gfxClk;
                if (nvmlDeviceGetClockInfo(_deviceHandle, NVML_CLOCK_GRAPHICS, out gfxClk) == NVML_SUCCESS)
                    m.ClockGraphicsMhz = (int)gfxClk;

                uint memClk;
                if (nvmlDeviceGetClockInfo(_deviceHandle, NVML_CLOCK_MEM, out memClk) == NVML_SUCCESS)
                    m.ClockMemoryMhz = (int)memClk;

                uint fan;
                if (nvmlDeviceGetFanSpeed(_deviceHandle, out fan) == NVML_SUCCESS)
                {
                    m.FanSpeedPercent = (int)fan;
                    m.HasFanSpeed = true;
                }
            }
            catch
            {
                // Keep last safe partial metrics
            }

            return m;
        }

        public void Dispose()
        {
            if (_initialized)
            {
                try { nvmlShutdown(); } catch { }
                _initialized = false;
                _deviceHandle = IntPtr.Zero;
            }
        }
    }
}
