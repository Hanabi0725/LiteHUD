using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LiteHUD
{
    public struct FpsMetrics
    {
        public bool EtwActive;
        public string StatusMessage;
        public bool HasFrames;
        public double CurrentFps;
        public double OnePercentLowFps;
        public double FrameTimeMs;
        public string TargetProcessName;
        public uint TargetPid;
        public float[] FrameTimeHistory; // recent frametimes in ms for sparkline
    }

    public sealed class EtwFpsMonitor : IDisposable
    {
        private const string SESSION_NAME = "LiteHUD_PresentTrace";

        // Provider GUIDs
        private static readonly Guid GUID_DXGI = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
        private static readonly Guid GUID_D3D9 = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9");
        private static readonly Guid GUID_DXGKRNL = new Guid("802EC45A-1E99-4B83-9920-87C98277BA9D");

        // ETW Constants
        private const uint WNODE_FLAG_TRACED_GUID = 0x00020000;
        private const uint EVENT_TRACE_REAL_TIME_MODE = 0x00000100;
        private const uint PROCESS_TRACE_MODE_REAL_TIME = 0x00000100;
        private const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;
        private const uint EVENT_TRACE_CONTROL_STOP = 1;
        private const uint EVENT_TRACE_CONTROL_FLUSH = 3;
        private const uint EVENT_CONTROL_CODE_ENABLE_PROVIDER = 1;
        private const byte TRACE_LEVEL_INFORMATION = 4;
        private const byte TRACE_LEVEL_VERBOSE = 5;
        private const uint EVENT_FILTER_TYPE_EVENT_ID = 0x80000200;
        private const uint ERROR_ALREADY_EXISTS = 183;
        private const uint ERROR_ACCESS_DENIED = 5;
        private const ulong INVALID_PROCESSTRACE_HANDLE = 0xFFFFFFFFFFFFFFFFUL;

        // DXGI Event IDs
        private const ushort DXGI_PRESENT_START = 42;
        private const ushort DXGI_PRESENT_MPO_START = 55;
        private const uint DXGI_PRESENT_TEST = 0x00000001;

        // D3D9 Event IDs
        private const ushort D3D9_PRESENT_START = 1;

        // DxgKrnl Event IDs
        private const ushort DXGKRNL_PRESENT_INFO = 184;

        #region Win32 & ETW P/Invoke

        [StructLayout(LayoutKind.Sequential)]
        private struct WNODE_HEADER
        {
            public uint BufferSize;
            public uint ProviderId;
            public ulong HistoricalContext;
            public long TimeStamp;
            public Guid Guid;
            public uint ClientContext;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_TRACE_PROPERTIES
        {
            public WNODE_HEADER Wnode;
            public uint BufferSize;
            public uint MinimumBuffers;
            public uint MaximumBuffers;
            public uint MaximumFileSize;
            public uint LogFileMode;
            public uint FlushTimer;
            public uint EnableFlags;
            public int AgeLimit;
            public uint NumberOfBuffers;
            public uint FreeBuffers;
            public uint EventsLost;
            public uint BuffersWritten;
            public uint LogBuffersLost;
            public uint RealTimeBuffersLost;
            public IntPtr LoggerThreadId;
            public uint LogFileNameOffset;
            public uint LoggerNameOffset;
        }

        [StructLayout(LayoutKind.Explicit, Size = 448)]
        private struct EVENT_TRACE_LOGFILEW
        {
            [FieldOffset(0)] public IntPtr LogFileName;
            [FieldOffset(8)] public IntPtr LoggerName;
            [FieldOffset(28)] public uint ProcessTraceMode;
            [FieldOffset(376)] public long PerfFreq;
            [FieldOffset(400)] public IntPtr BufferCallback;
            [FieldOffset(424)] public IntPtr EventRecordCallback;
            [FieldOffset(440)] public IntPtr Context;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct EVENT_RECORD
        {
            [FieldOffset(12)] public uint ProcessId;
            [FieldOffset(16)] public long TimeStamp;
            [FieldOffset(24)] public Guid ProviderId;
            [FieldOffset(40)] public ushort EventId;
            [FieldOffset(45)] public byte Opcode;
            [FieldOffset(46)] public ushort Task;
            [FieldOffset(86)] public ushort UserDataLength;
            [FieldOffset(96)] public IntPtr UserData;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_FILTER_DESCRIPTOR
        {
            public long Ptr;
            public uint Size;
            public uint Type;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ENABLE_TRACE_PARAMETERS
        {
            public uint Version;
            public uint EnableProperty;
            public uint ControlFlags;
            public Guid SourceId;
            public IntPtr EnableFilterDesc;
            public uint FilterDescCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_FILTER_EVENT_ID_SINGLE
        {
            public byte FilterIn;
            public byte Reserved;
            public ushort Count;
            public ushort EventId0;
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void EventRecordCallbackDelegate(ref EVENT_RECORD eventRecord);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate uint BufferCallbackDelegate(IntPtr logfile);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint StartTraceW(out ulong sessionHandle, string sessionName, IntPtr properties);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ControlTraceW(ulong sessionHandle, string sessionName, IntPtr properties, uint controlCode);

        [DllImport("advapi32.dll")]
        private static extern uint EnableTraceEx2(
            ulong traceHandle,
            ref Guid providerId,
            uint controlCode,
            byte level,
            ulong matchAnyKeyword,
            ulong matchAllKeyword,
            uint timeout,
            IntPtr enableParameters);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern ulong OpenTraceW(ref EVENT_TRACE_LOGFILEW logfile);

        [DllImport("advapi32.dll")]
        private static extern uint ProcessTrace(
            [In] ulong[] handleArray,
            uint handleCount,
            IntPtr startTime,
            IntPtr endTime);

        [DllImport("advapi32.dll")]
        private static extern uint CloseTrace(ulong traceHandle);

        [DllImport("kernel32.dll")]
        private static extern bool QueryPerformanceFrequency(out long lpFrequency);

        [DllImport("kernel32.dll")]
        private static extern bool QueryPerformanceCounter(out long lpPerformanceCount);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        #endregion

        private sealed class PidFrameData
        {
            public const int MAX_TIMESTAMPS = 1200;
            public const int MAX_HISTORY = 64;

            public long[] Timestamps = new long[MAX_TIMESTAMPS];
            public int TsHead;
            public int TsCount;

            public float[] FrameTimes = new float[MAX_HISTORY];
            public int FtHead;
            public int FtCount;

            public long LastPrimaryTs;   // Last DXGI/D3D9 timestamp
            public long LastAnyTs;       // Last timestamp (any source)
            public long PrevAcceptedTs;  // For dt calculation
        }

        private readonly object _lock = new object();
        private readonly Dictionary<uint, PidFrameData> _pidMap = new Dictionary<uint, PidFrameData>();
        private readonly Dictionary<uint, string> _pidNameCache = new Dictionary<uint, string>();
        private readonly uint _selfPid;

        private ulong _sessionHandle;
        private ulong _traceHandle = INVALID_PROCESSTRACE_HANDLE;
        private Thread _traceThread;
        private volatile bool _running;
        private volatile bool _etwActive;
        private string _statusMessage = "Initializing";
        private long _qpcFreq;

        // Keep delegates rooted to prevent GC collection while native ETW calls back
        private EventRecordCallbackDelegate _recordCallback;
        private BufferCallbackDelegate _bufferCallback;

        private long _totalEventsReceived;
        public long TotalEventsReceived { get { return Interlocked.Read(ref _totalEventsReceived); } }

        private uint _lastActivePid;
        private long _lastActiveSeenQpc;

        public bool IsEtwActive { get { return _etwActive; } }
        public string StatusMessage { get { return _statusMessage; } }

        public EtwFpsMonitor()
        {
            _selfPid = (uint)Process.GetCurrentProcess().Id;
            QueryPerformanceFrequency(out _qpcFreq);
            if (_qpcFreq <= 0) _qpcFreq = 10000000L;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;

            if (!StartSession())
            {
                _running = false;
                return;
            }

            _traceThread = new Thread(TraceWorker);
            _traceThread.IsBackground = true;
            _traceThread.Name = "LiteHUD-ETW";
            _traceThread.Start();
        }

        private IntPtr AllocProperties(out int totalSize)
        {
            int structSize = Marshal.SizeOf(typeof(EVENT_TRACE_PROPERTIES));
            int nameBytes = (SESSION_NAME.Length + 1) * 2;
            totalSize = structSize + nameBytes + 64;
            IntPtr mem = Marshal.AllocHGlobal(totalSize);
            byte[] zeros = new byte[totalSize];
            Marshal.Copy(zeros, 0, mem, totalSize);

            EVENT_TRACE_PROPERTIES props = new EVENT_TRACE_PROPERTIES();
            props.Wnode.BufferSize = (uint)totalSize;
            props.Wnode.ClientContext = 1; // QPC timestamps
            props.Wnode.Flags = WNODE_FLAG_TRACED_GUID;
            props.BufferSize = 16;         // 16 KB buffers for low-latency delivery
            props.MinimumBuffers = 4;
            props.MaximumBuffers = 24;
            props.LogFileMode = EVENT_TRACE_REAL_TIME_MODE;
            props.FlushTimer = 1;          // 1s kernel flush timer
            props.LoggerNameOffset = (uint)structSize;
            props.LogFileNameOffset = 0;

            Marshal.StructureToPtr(props, mem, false);
            return mem;
        }

        private bool StartSession()
        {
            int totalSize;
            IntPtr propsPtr = AllocProperties(out totalSize);
            try
            {
                // Clean up any leftover session from an unclean previous exit
                ControlTraceW(0, SESSION_NAME, propsPtr, EVENT_TRACE_CONTROL_STOP);

                // Re-initialize properties before StartTraceW
                Marshal.FreeHGlobal(propsPtr);
                propsPtr = AllocProperties(out totalSize);

                uint status = StartTraceW(out _sessionHandle, SESSION_NAME, propsPtr);
                if (status == ERROR_ALREADY_EXISTS)
                {
                    ControlTraceW(0, SESSION_NAME, propsPtr, EVENT_TRACE_CONTROL_STOP);
                    Marshal.FreeHGlobal(propsPtr);
                    propsPtr = AllocProperties(out totalSize);
                    status = StartTraceW(out _sessionHandle, SESSION_NAME, propsPtr);
                }

                if (status != 0)
                {
                    _etwActive = false;
                    if (status == ERROR_ACCESS_DENIED)
                        _statusMessage = "需要管理员权限或加入性能日志用户组";
                    else
                        _statusMessage = "ETW Error " + status;
                    return false;
                }

                // 1. Enable Microsoft-Windows-DXGI (DX10/11/12 + modern Vulkan/DXGI swapchains)
                Guid dxgi = GUID_DXGI;
                EnableTraceEx2(_sessionHandle, ref dxgi, EVENT_CONTROL_CODE_ENABLE_PROVIDER,
                    TRACE_LEVEL_INFORMATION, 0, 0, 0, IntPtr.Zero);

                // 2. Enable Microsoft-Windows-D3D9 (Legacy DX9 games)
                Guid d3d9 = GUID_D3D9;
                EnableTraceEx2(_sessionHandle, ref d3d9, EVENT_CONTROL_CODE_ENABLE_PROVIDER,
                    TRACE_LEVEL_INFORMATION, 0, 0, 0, IntPtr.Zero);

                // 3. Enable Microsoft-Windows-DxgKrnl with kernel-side Event ID filter (only Event 184 Present_Info)
                //    This catches pure OpenGL / Vulkan / Android Emulators without kernel spam!
                EnableDxgKrnlFiltered();

                _etwActive = true;
                _statusMessage = "ETW Active";
                return true;
            }
            finally
            {
                if (propsPtr != IntPtr.Zero) Marshal.FreeHGlobal(propsPtr);
            }
        }

        private void EnableDxgKrnlFiltered()
        {
            IntPtr eventIdFilterPtr = IntPtr.Zero;
            IntPtr filterDescPtr = IntPtr.Zero;
            IntPtr enableParamsPtr = IntPtr.Zero;
            try
            {
                EVENT_FILTER_EVENT_ID_SINGLE idFilter = new EVENT_FILTER_EVENT_ID_SINGLE();
                idFilter.FilterIn = 1;
                idFilter.Reserved = 0;
                idFilter.Count = 1;
                idFilter.EventId0 = DXGKRNL_PRESENT_INFO;

                int idFilterSize = Marshal.SizeOf(typeof(EVENT_FILTER_EVENT_ID_SINGLE));
                eventIdFilterPtr = Marshal.AllocHGlobal(idFilterSize);
                Marshal.StructureToPtr(idFilter, eventIdFilterPtr, false);

                EVENT_FILTER_DESCRIPTOR desc = new EVENT_FILTER_DESCRIPTOR();
                desc.Ptr = eventIdFilterPtr.ToInt64();
                desc.Size = (uint)idFilterSize;
                desc.Type = EVENT_FILTER_TYPE_EVENT_ID;

                int descSize = Marshal.SizeOf(typeof(EVENT_FILTER_DESCRIPTOR));
                filterDescPtr = Marshal.AllocHGlobal(descSize);
                Marshal.StructureToPtr(desc, filterDescPtr, false);

                ENABLE_TRACE_PARAMETERS param = new ENABLE_TRACE_PARAMETERS();
                param.Version = 2; // ENABLE_TRACE_PARAMETERS_VERSION_2
                param.EnableProperty = 0;
                param.ControlFlags = 0;
                param.SourceId = Guid.Empty;
                param.EnableFilterDesc = filterDescPtr;
                param.FilterDescCount = 1;

                int paramSize = Marshal.SizeOf(typeof(ENABLE_TRACE_PARAMETERS));
                enableParamsPtr = Marshal.AllocHGlobal(paramSize);
                Marshal.StructureToPtr(param, enableParamsPtr, false);

                Guid dxg = GUID_DXGKRNL;
                // Keyword 0x1 = Base (contains Present_Info 184)
                EnableTraceEx2(_sessionHandle, ref dxg, EVENT_CONTROL_CODE_ENABLE_PROVIDER,
                    TRACE_LEVEL_VERBOSE, 0x1UL, 0, 0, enableParamsPtr);
            }
            catch
            {
                // Non-fatal; DXGI and D3D9 are already enabled
            }
            finally
            {
                if (enableParamsPtr != IntPtr.Zero) Marshal.FreeHGlobal(enableParamsPtr);
                if (filterDescPtr != IntPtr.Zero) Marshal.FreeHGlobal(filterDescPtr);
                if (eventIdFilterPtr != IntPtr.Zero) Marshal.FreeHGlobal(eventIdFilterPtr);
            }
        }

        private void TraceWorker()
        {
            _recordCallback = new EventRecordCallbackDelegate(OnEventRecord);
            _bufferCallback = new BufferCallbackDelegate(OnBufferCallback);

            IntPtr sessionNamePtr = Marshal.StringToHGlobalUni(SESSION_NAME);
            try
            {
                EVENT_TRACE_LOGFILEW log = new EVENT_TRACE_LOGFILEW();
                log.LogFileName = IntPtr.Zero;
                log.LoggerName = sessionNamePtr;
                log.ProcessTraceMode = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD;
                log.BufferCallback = Marshal.GetFunctionPointerForDelegate(_bufferCallback);
                log.EventRecordCallback = Marshal.GetFunctionPointerForDelegate(_recordCallback);
                log.Context = IntPtr.Zero;

                _traceHandle = OpenTraceW(ref log);
                if (_traceHandle == INVALID_PROCESSTRACE_HANDLE)
                {
                    _etwActive = false;
                    _statusMessage = "OpenTrace Failed";
                    return;
                }

                ulong[] handles = new ulong[] { _traceHandle };
                ProcessTrace(handles, 1, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                _etwActive = false;
                _statusMessage = "ETW: " + ex.Message;
            }
            finally
            {
                if (_traceHandle != INVALID_PROCESSTRACE_HANDLE)
                {
                    CloseTrace(_traceHandle);
                    _traceHandle = INVALID_PROCESSTRACE_HANDLE;
                }
                Marshal.FreeHGlobal(sessionNamePtr);
            }
        }

        private uint OnBufferCallback(IntPtr logfile)
        {
            return _running ? 1u : 0u;
        }

        private void OnEventRecord(ref EVENT_RECORD rec)
        {
            uint pid = rec.ProcessId;
            if (pid == 0 || pid == _selfPid) return;

            bool isPrimary = false;
            bool accept = false;

            if (rec.ProviderId == GUID_DXGI)
            {
                if (rec.EventId == DXGI_PRESENT_START || rec.EventId == DXGI_PRESENT_MPO_START)
                {
                    // Skip DXGI_PRESENT_TEST (Flags bit 0) if UserData is present
                    if (rec.EventId == DXGI_PRESENT_START && rec.UserData != IntPtr.Zero && rec.UserDataLength >= 12)
                    {
                        uint flags = (uint)Marshal.ReadInt32(rec.UserData, 8);
                        if ((flags & DXGI_PRESENT_TEST) != 0) return;
                    }
                    isPrimary = true;
                    accept = true;
                }
            }
            else if (rec.ProviderId == GUID_D3D9)
            {
                if (rec.EventId == D3D9_PRESENT_START)
                {
                    isPrimary = true;
                    accept = true;
                }
            }
            else if (rec.ProviderId == GUID_DXGKRNL)
            {
                if (rec.EventId == DXGKRNL_PRESENT_INFO)
                {
                    isPrimary = false;
                    accept = true;
                }
            }

            if (!accept) return;

            Interlocked.Increment(ref _totalEventsReceived);
            long ts = rec.TimeStamp;
            lock (_lock)
            {
                PidFrameData data;
                if (!_pidMap.TryGetValue(pid, out data))
                {
                    data = new PidFrameData();
                    _pidMap[pid] = data;
                }

                if (isPrimary)
                {
                    data.LastPrimaryTs = ts;
                }
                else
                {
                    // Avoid double counting if this PID is already emitting DXGI/D3D9 presents
                    if (data.LastPrimaryTs > 0 && (ts - data.LastPrimaryTs) < (_qpcFreq * 2))
                    {
                        return;
                    }
                }

                // Filter duplicate sub-0.2ms bursts on same frame
                if (data.PrevAcceptedTs > 0)
                {
                    double dtMs = (double)(ts - data.PrevAcceptedTs) * 1000.0 / _qpcFreq;
                    if (dtMs < 0.15) return; // duplicate event for same present

                    if (dtMs <= 500.0)
                    {
                        data.FrameTimes[data.FtHead] = (float)dtMs;
                        data.FtHead = (data.FtHead + 1) % PidFrameData.MAX_HISTORY;
                        if (data.FtCount < PidFrameData.MAX_HISTORY) data.FtCount++;
                    }
                }

                data.PrevAcceptedTs = ts;
                data.LastAnyTs = ts;
                data.Timestamps[data.TsHead] = ts;
                data.TsHead = (data.TsHead + 1) % PidFrameData.MAX_TIMESTAMPS;
                if (data.TsCount < PidFrameData.MAX_TIMESTAMPS) data.TsCount++;
            }
        }

        public void FlushRealtimeBuffer()
        {
            if (!_etwActive || _sessionHandle == 0) return;
            int totalSize;
            IntPtr propsPtr = AllocProperties(out totalSize);
            try
            {
                ControlTraceW(_sessionHandle, null, propsPtr, EVENT_TRACE_CONTROL_FLUSH);
            }
            catch
            {
            }
            finally
            {
                Marshal.FreeHGlobal(propsPtr);
            }
        }

        private uint GetForegroundTargetPid()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return 0;

            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            if (pid == 0 || pid == _selfPid) return 0;

            // Handle UWP ApplicationFrameHost wrapper by looking at child windows
            string name = GetProcessNameCached(pid);
            if (string.Equals(name, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
            {
                uint childPid = 0;
                EnumChildWindows(fg, delegate(IntPtr hChild, IntPtr lp)
                {
                    uint cpid;
                    GetWindowThreadProcessId(hChild, out cpid);
                    if (cpid != 0 && cpid != pid)
                    {
                        childPid = cpid;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
                if (childPid != 0) pid = childPid;
            }

            return pid;
        }

        private string GetProcessNameCached(uint pid)
        {
            if (pid == 0) return "";
            string cached;
            if (_pidNameCache.TryGetValue(pid, out cached)) return cached;

            string resolved = "";
            IntPtr hProc = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (hProc != IntPtr.Zero)
            {
                try
                {
                    StringBuilder sb = new StringBuilder(260);
                    uint len = 260;
                    if (QueryFullProcessImageNameW(hProc, 0, sb, ref len))
                    {
                        string full = sb.ToString();
                        int slash = full.LastIndexOf('\\');
                        resolved = (slash >= 0) ? full.Substring(slash + 1) : full;
                        if (resolved.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            resolved = resolved.Substring(0, resolved.Length - 4);
                    }
                }
                finally
                {
                    CloseHandle(hProc);
                }
            }

            if (string.IsNullOrEmpty(resolved))
            {
                try
                {
                    using (Process p = Process.GetProcessById((int)pid))
                    {
                        resolved = p.ProcessName;
                    }
                }
                catch
                {
                    resolved = "PID " + pid;
                }
            }

            if (_pidNameCache.Count > 256) _pidNameCache.Clear();
            _pidNameCache[pid] = resolved;
            return resolved;
        }

        public FpsMetrics Sample()
        {
            FlushRealtimeBuffer();

            FpsMetrics res = new FpsMetrics();
            res.EtwActive = _etwActive;
            res.StatusMessage = _statusMessage;

            long nowQpc;
            QueryPerformanceCounter(out nowQpc);

            uint fgPid = GetForegroundTargetPid();
            uint chosenPid = 0;

            lock (_lock)
            {
                // Prune stale PIDs (> 10s inactive) periodically
                if (_pidMap.Count > 32)
                {
                    List<uint> stale = new List<uint>();
                    long staleCutoff = nowQpc - (_qpcFreq * 10);
                    foreach (KeyValuePair<uint, PidFrameData> kv in _pidMap)
                    {
                        if (kv.Value.LastAnyTs < staleCutoff) stale.Add(kv.Key);
                    }
                    for (int i = 0; i < stale.Count; i++) _pidMap.Remove(stale[i]);
                }

                long recentCutoff = nowQpc - (long)(_qpcFreq * 1.6);

                // Prefer foreground process if it has recent presents
                PidFrameData fgData;
                if (fgPid != 0 && _pidMap.TryGetValue(fgPid, out fgData) && fgData.LastAnyTs >= recentCutoff)
                {
                    chosenPid = fgPid;
                    _lastActivePid = fgPid;
                    _lastActiveSeenQpc = nowQpc;
                }
                else
                {
                    // If foreground is a launcher/child-process game (like MuMu headless renderer or Steam overlay)
                    // or user briefly tapped desktop, check if last active PID is still actively rendering (>15fps)
                    PidFrameData prevData;
                    if (_lastActivePid != 0 && (nowQpc - _lastActiveSeenQpc) < (_qpcFreq * 3)
                        && _pidMap.TryGetValue(_lastActivePid, out prevData) && prevData.LastAnyTs >= recentCutoff)
                    {
                        chosenPid = _lastActivePid;
                    }
                    else
                    {
                        // Also check if foreground has NO frames, pick highest-activity non-dwm process if > 20 fps (e.g. borderless renderer child process)
                        uint bestPid = 0;
                        int bestCount = 0;
                        long oneSecAgo = nowQpc - _qpcFreq;
                        foreach (KeyValuePair<uint, PidFrameData> kv in _pidMap)
                        {
                            if (kv.Value.LastAnyTs < recentCutoff) continue;
                            string pname = GetProcessNameCached(kv.Key);
                            if (string.Equals(pname, "dwm", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(pname, "explorer", StringComparison.OrdinalIgnoreCase))
                                continue;

                            int cnt = CountSince(kv.Value, oneSecAgo);
                            if (cnt > bestCount)
                            {
                                bestCount = cnt;
                                bestPid = kv.Key;
                            }
                        }

                        if (bestPid != 0 && bestCount >= 12)
                        {
                            chosenPid = bestPid;
                            _lastActivePid = bestPid;
                            _lastActiveSeenQpc = nowQpc;
                        }
                    }
                }

                if (chosenPid == 0)
                {
                    res.TargetPid = fgPid;
                    res.TargetProcessName = (fgPid != 0) ? GetProcessNameCached(fgPid) : "Desktop";
                    return res;
                }

                PidFrameData active = _pidMap[chosenPid];
                res.TargetPid = chosenPid;
                res.TargetProcessName = GetProcessNameCached(chosenPid);

                // Extract ordered timestamps within last 5 seconds for 1% Low and last 1.0s for Current FPS
                long window1s = nowQpc - _qpcFreq;
                long window5s = nowQpc - (_qpcFreq * 5);

                List<long> ts5s = new List<long>(active.TsCount);
                int startIdx = (active.TsHead - active.TsCount + PidFrameData.MAX_TIMESTAMPS) % PidFrameData.MAX_TIMESTAMPS;
                for (int i = 0; i < active.TsCount; i++)
                {
                    long t = active.Timestamps[(startIdx + i) % PidFrameData.MAX_TIMESTAMPS];
                    if (t >= window5s) ts5s.Add(t);
                }

                if (ts5s.Count >= 2)
                {
                    // Collect recent intervals within last ~1.0s for crisp FPS
                    int idx1s = 0;
                    while (idx1s < ts5s.Count && ts5s[idx1s] < window1s) idx1s++;

                    int recentCount = ts5s.Count - idx1s;
                    if (recentCount >= 2)
                    {
                        double spanSec = (double)(ts5s[ts5s.Count - 1] - ts5s[idx1s]) / _qpcFreq;
                        if (spanSec > 0.01)
                        {
                            res.CurrentFps = (recentCount - 1) / spanSec;
                            res.FrameTimeMs = (spanSec * 1000.0) / (recentCount - 1);
                            res.HasFrames = true;
                        }
                    }
                    else
                    {
                        double lastDt = (double)(ts5s[ts5s.Count - 1] - ts5s[ts5s.Count - 2]) / _qpcFreq;
                        if (lastDt > 0.0005 && lastDt < 1.5)
                        {
                            res.CurrentFps = 1.0 / lastDt;
                            res.FrameTimeMs = lastDt * 1000.0;
                            res.HasFrames = true;
                        }
                    }

                    // Compute 1% Low FPS over rolling 5s window (PresentMon / Afterburner time-weighted 1% worst frames)
                    List<double> dts = new List<double>(ts5s.Count);
                    double totalMs = 0;
                    for (int i = 1; i < ts5s.Count; i++)
                    {
                        double dtMs = (double)(ts5s[i] - ts5s[i - 1]) * 1000.0 / _qpcFreq;
                        if (dtMs > 0.2 && dtMs <= 500.0)
                        {
                            dts.Add(dtMs);
                            totalMs += dtMs;
                        }
                    }

                    if (dts.Count >= 10 && totalMs > 0)
                    {
                        dts.Sort(); // ascending
                        double target1PctMs = totalMs * 0.01;
                        double accMs = 0;
                        int countWorst = 0;
                        for (int i = dts.Count - 1; i >= 0; i--)
                        {
                            accMs += dts[i];
                            countWorst++;
                            if (accMs >= target1PctMs) break;
                        }
                        if (accMs > 0 && countWorst > 0)
                        {
                            res.OnePercentLowFps = (countWorst * 1000.0) / accMs;
                            if (res.HasFrames && res.OnePercentLowFps > res.CurrentFps)
                                res.OnePercentLowFps = res.CurrentFps;
                        }
                    }
                    else if (res.HasFrames)
                    {
                        res.OnePercentLowFps = res.CurrentFps;
                    }
                }

                // Copy sparkline history
                if (active.FtCount > 0)
                {
                    float[] hist = new float[active.FtCount];
                    int ftStart = (active.FtHead - active.FtCount + PidFrameData.MAX_HISTORY) % PidFrameData.MAX_HISTORY;
                    for (int i = 0; i < active.FtCount; i++)
                    {
                        hist[i] = active.FrameTimes[(ftStart + i) % PidFrameData.MAX_HISTORY];
                    }
                    res.FrameTimeHistory = hist;
                }
            }

            return res;
        }

        private static int CountSince(PidFrameData data, long cutoffQpc)
        {
            int count = 0;
            int startIdx = (data.TsHead - data.TsCount + PidFrameData.MAX_TIMESTAMPS) % PidFrameData.MAX_TIMESTAMPS;
            for (int i = data.TsCount - 1; i >= 0; i--)
            {
                long t = data.Timestamps[(startIdx + i) % PidFrameData.MAX_TIMESTAMPS];
                if (t >= cutoffQpc) count++;
                else break;
            }
            return count;
        }

        public void Dispose()
        {
            _running = false;
            _etwActive = false;

            if (_sessionHandle != 0)
            {
                int totalSize;
                IntPtr propsPtr = AllocProperties(out totalSize);
                try
                {
                    ControlTraceW(_sessionHandle, SESSION_NAME, propsPtr, EVENT_TRACE_CONTROL_STOP);
                }
                catch
                {
                }
                finally
                {
                    Marshal.FreeHGlobal(propsPtr);
                }
                _sessionHandle = 0;
            }

            if (_traceHandle != INVALID_PROCESSTRACE_HANDLE)
            {
                try { CloseTrace(_traceHandle); } catch { }
            }

            if (_traceThread != null && _traceThread.IsAlive)
            {
                try { _traceThread.Join(500); } catch { }
            }
        }
    }
}
