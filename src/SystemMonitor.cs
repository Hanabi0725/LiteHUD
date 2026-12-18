using System;
using System.Runtime.InteropServices;

namespace LiteHUD
{
    public struct SystemMetrics
    {
        public int CpuUsagePercent;
        public double RamUsedGb;
        public double RamTotalGb;
    }

    public sealed class SystemMonitor
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
            public ulong ToUInt64() { return ((ulong)dwHighDateTime << 32) | dwLowDateTime; }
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

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        private ulong _prevIdle;
        private ulong _prevKernel;
        private ulong _prevUser;
        private bool _hasPrev;

        public SystemMonitor()
        {
            FILETIME idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                _prevIdle = idle.ToUInt64();
                _prevKernel = kernel.ToUInt64();
                _prevUser = user.ToUInt64();
                _hasPrev = true;
            }
        }

        public SystemMetrics Sample()
        {
            SystemMetrics m = new SystemMetrics();

            FILETIME idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                ulong curIdle = idle.ToUInt64();
                ulong curKernel = kernel.ToUInt64();
                ulong curUser = user.ToUInt64();

                if (_hasPrev)
                {
                    ulong idleDiff = curIdle - _prevIdle;
                    ulong total = (curKernel - _prevKernel) + (curUser - _prevUser);
                    if (total > 0)
                    {
                        double busy = (double)(total > idleDiff ? (total - idleDiff) : 0UL);
                        m.CpuUsagePercent = Math.Max(0, Math.Min(100, (int)Math.Round((busy / total) * 100.0)));
                    }
                }

                _prevIdle = curIdle;
                _prevKernel = curKernel;
                _prevUser = curUser;
                _hasPrev = true;
            }

            MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
            mem.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (GlobalMemoryStatusEx(ref mem))
            {
                const double GB = 1024.0 * 1024.0 * 1024.0;
                m.RamTotalGb = mem.ullTotalPhys / GB;
                m.RamUsedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / GB;
            }

            return m;
        }
    }
}
