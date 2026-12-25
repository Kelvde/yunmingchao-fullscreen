using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace YunMingChaoFullscreen
{
    // WebView2's child processes do not consistently inherit the host's priority class.
    // Raise only our own WebView2 descendants so rendering/decoding/network threads are
    // scheduled promptly even when the desktop has many CPU-heavy background apps.
    internal static class ProcessTuner
    {
        private const uint TH32CS_SNAPPROCESS = 0x00000002;
        private const uint PROCESS_SET_INFORMATION = 0x0200;
        private const uint HIGH_PRIORITY_CLASS = 0x00000080;
        private const uint ABOVE_NORMAL_PRIORITY_CLASS = 0x00008000;
        private static readonly IntPtr InvalidHandleValue = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetPriorityClass(IntPtr process, uint priorityClass);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        private sealed class ProcessNode
        {
            public uint Pid;
            public uint ParentPid;
            public string Name;
        }

        internal static int BoostWebViewDescendants()
        {
            List<ProcessNode> nodes = Snapshot();
            if (nodes.Count == 0) return 0;

            uint rootPid = (uint)Process.GetCurrentProcess().Id;
            Dictionary<uint, List<ProcessNode>> byParent = new Dictionary<uint, List<ProcessNode>>();
            for (int i = 0; i < nodes.Count; i++)
            {
                ProcessNode n = nodes[i];
                List<ProcessNode> list;
                if (!byParent.TryGetValue(n.ParentPid, out list))
                {
                    list = new List<ProcessNode>();
                    byParent[n.ParentPid] = list;
                }
                list.Add(n);
            }

            Queue<uint> queue = new Queue<uint>();
            HashSet<uint> visited = new HashSet<uint>();
            queue.Enqueue(rootPid);
            visited.Add(rootPid);
            int boosted = 0;
            while (queue.Count > 0)
            {
                uint pid = queue.Dequeue();
                List<ProcessNode> children;
                if (!byParent.TryGetValue(pid, out children)) continue;
                for (int i = 0; i < children.Count; i++)
                {
                    ProcessNode child = children[i];
                    if (!visited.Add(child.Pid)) continue;
                    queue.Enqueue(child.Pid);
                    if (!string.Equals(child.Name, "msedgewebview2.exe", StringComparison.OrdinalIgnoreCase))
                        continue;
                    IntPtr handle = OpenProcess(PROCESS_SET_INFORMATION, false, child.Pid);
                    if (handle == IntPtr.Zero) continue;
                    try
                    {
                        if (SetPriorityClass(handle, HIGH_PRIORITY_CLASS) ||
                            SetPriorityClass(handle, ABOVE_NORMAL_PRIORITY_CLASS))
                        {
                            boosted++;
                        }
                    }
                    finally
                    {
                        CloseHandle(handle);
                    }
                }
            }
            return boosted;
        }

        private static List<ProcessNode> Snapshot()
        {
            List<ProcessNode> result = new List<ProcessNode>();
            IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (snapshot == IntPtr.Zero || snapshot == InvalidHandleValue) return result;
            try
            {
                PROCESSENTRY32W entry = new PROCESSENTRY32W();
                entry.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
                if (!Process32FirstW(snapshot, ref entry)) return result;
                do
                {
                    ProcessNode n = new ProcessNode();
                    n.Pid = entry.th32ProcessID;
                    n.ParentPid = entry.th32ParentProcessID;
                    n.Name = entry.szExeFile ?? string.Empty;
                    result.Add(n);
                    entry.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
                }
                while (Process32NextW(snapshot, ref entry));
            }
            finally
            {
                CloseHandle(snapshot);
            }
            return result;
        }
    }
}
