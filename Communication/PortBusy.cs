/*
Nefarious Motorsports ME7 ECU Flasher
Copyright (C) 2026  Nefarious Motorsports Inc

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program.  If not, see <http://www.gnu.org/licenses/>.

Contact by Email: nyet@nyet.org
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using FTD2XX_NET;
using OpenPort;

namespace Communication
{
    /// <summary>
    /// Whether another process already holds a listed cable. Does not open the port.
    /// </summary>
    public static class PortBusy
    {
        public static bool[] Held(IReadOnlyList<DeviceInfo> devices)
        {
            bool needNodes = false;
            for (int i = 0; i < devices.Count; i++)
            {
                if ((devices[i] is SerialPortDeviceInfo) || (devices[i] is OpenPortDeviceInfo))
                {
                    needNodes = true;
                    break;
                }
            }

            HashSet<string> nodes = needNodes ? Collect() : null;
            var held = new bool[devices.Count];
            for (int i = 0; i < devices.Count; i++)
            {
                held[i] = IsHeld(devices[i], nodes);
            }

            return held;
        }

        static bool IsHeld(DeviceInfo device, HashSet<string> nodes)
        {
            if (device is FtdiDeviceInfo ftdi)
            {
                return (ftdi.FtdiNode.Flags & FTDI.FT_FLAGS.FT_FLAGS_OPENED) != 0;
            }

            if ((device is SerialPortDeviceInfo serial) && (nodes != null))
            {
                return NodeHeld(serial.PortName, nodes);
            }

            if ((device is OpenPortDeviceInfo open) && (nodes != null) && OpenPortStream.IsSerialPath(open.Path))
            {
                return NodeHeld(open.Path, nodes);
            }

            return false;
        }

        static bool NodeHeld(string portName, HashSet<string> nodes)
        {
            if (nodes.Contains(portName))
            {
                return true;
            }

            if (OperatingSystem.IsWindows())
            {
                foreach (string name in DosDevices(portName))
                {
                    if (nodes.Contains(name))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        static HashSet<string> Collect()
        {
            var nodes = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                if (OperatingSystem.IsLinux())
                {
                    CollectLinux(nodes);
                }
                else if (OperatingSystem.IsMacOS())
                {
                    CollectMac(nodes);
                }
                else if (OperatingSystem.IsWindows())
                {
                    CollectWindows(nodes);
                }
            }
            catch (Exception)
            {
            }

            return nodes;
        }

        static void CollectLinux(HashSet<string> nodes)
        {
            foreach (string proc in Directory.EnumerateDirectories("/proc"))
            {
                string fdDir = Path.Combine(proc, "fd");
                IEnumerable<string> fds;
                try
                {
                    fds = Directory.EnumerateFiles(fdDir);
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (string fd in fds)
                {
                    try
                    {
                        FileSystemInfo link = File.ResolveLinkTarget(fd, false);
                        if ((link != null) && link.FullName.StartsWith("/dev/", StringComparison.Ordinal))
                        {
                            nodes.Add(link.FullName);
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        static void CollectMac(HashSet<string> nodes)
        {
            int bytes = proc_listpids(1, 0, IntPtr.Zero, 0);
            if (bytes <= 0)
            {
                return;
            }

            IntPtr pids = Marshal.AllocHGlobal(bytes);
            try
            {
                int got = proc_listpids(1, 0, pids, bytes);
                if (got > bytes)
                {
                    got = bytes;
                }

                int count = got / sizeof(int);
                for (int i = 0; i < count; i++)
                {
                    int pid = Marshal.ReadInt32(pids, i * sizeof(int));
                    if (pid > 0)
                    {
                        CollectMacPid(pid, nodes);
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(pids);
            }
        }

        static void CollectMacPid(int pid, HashSet<string> nodes)
        {
            int fdBytes = proc_pidinfo(pid, 1, 0, IntPtr.Zero, 0);
            if ((fdBytes <= 0) || (fdBytes > (1 << 20)))
            {
                return;
            }

            IntPtr fds = Marshal.AllocHGlobal(fdBytes);
            try
            {
                int got = proc_pidinfo(pid, 1, 0, fds, fdBytes);
                if (got > fdBytes)
                {
                    got = fdBytes;
                }

                int count = got / 8;
                IntPtr info = Marshal.AllocHGlobal(8192);
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        if ((uint)Marshal.ReadInt32(fds, (i * 8) + 4) != 1)
                        {
                            continue;
                        }

                        int fd = Marshal.ReadInt32(fds, i * 8);
                        int n = proc_pidfdinfo(pid, fd, 2, info, 8192);
                        if (n > 0)
                        {
                            int take = Math.Min(n, 8192);
                            var data = new byte[take];
                            Marshal.Copy(info, data, 0, take);
                            AddDevPaths(data, take, nodes);
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(info);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(fds);
            }
        }

        static void AddDevPaths(byte[] data, int count, HashSet<string> nodes)
        {
            byte[] prefix = Encoding.ASCII.GetBytes("/dev/");
            for (int i = 0; i + prefix.Length < count; i++)
            {
                bool match = true;
                for (int j = 0; j < prefix.Length; j++)
                {
                    if (data[i + j] != prefix[j])
                    {
                        match = false;
                        break;
                    }
                }

                if (!match || ((i > 0) && (data[i - 1] != 0)))
                {
                    continue;
                }

                int end = i;
                while ((end < count) && (data[end] != 0))
                {
                    end++;
                }

                if (end < count)
                {
                    nodes.Add(Encoding.UTF8.GetString(data, i, end - i));
                }

                i = end;
            }
        }

        static void CollectWindows(HashSet<string> nodes)
        {
            int size = 1 << 20;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    int needed;
                    uint status = NtQuerySystemInformation(0x40, buf, size, out needed);
                    if (status == 0)
                    {
                        ReadHandles(buf, size, nodes);
                        return;
                    }

                    if ((status != 0xC0000004) && (status != 0x80000005))
                    {
                        return;
                    }

                    size = (needed > size) ? needed : size * 2;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
        }

        static void ReadHandles(IntPtr buf, int size, HashSet<string> nodes)
        {
            int stride = Marshal.SizeOf<HandleEntry>();
            int header = IntPtr.Size * 2;
            long count = Marshal.ReadIntPtr(buf).ToInt64();
            long max = (size - header) / stride;
            if ((count < 0) || (count > max))
            {
                count = max;
            }

            var procs = new Dictionary<int, IntPtr>();
            try
            {
                for (long i = 0; i < count; i++)
                {
                    IntPtr entryPtr = IntPtr.Add(buf, header + ((int)i * stride));
                    HandleEntry entry = Marshal.PtrToStructure<HandleEntry>(entryPtr);
                    long pid64 = entry.UniqueProcessId.ToInt64();
                    if ((pid64 <= 0) || (pid64 > int.MaxValue) || (entry.HandleValue == IntPtr.Zero))
                    {
                        continue;
                    }

                    int pid = (int)pid64;
                    IntPtr proc;
                    if (!procs.TryGetValue(pid, out proc))
                    {
                        proc = OpenProcess(0x0040, false, pid);
                        procs[pid] = proc;
                    }

                    if (proc == IntPtr.Zero)
                    {
                        continue;
                    }

                    IntPtr dup;
                    if (!DuplicateHandle(proc, entry.HandleValue, GetCurrentProcess(), out dup, 0, false, 2))
                    {
                        continue;
                    }

                    try
                    {
                        if (GetFileType(dup) != 2)
                        {
                            continue;
                        }

                        string name = ObjectName(dup);
                        if (!string.IsNullOrEmpty(name))
                        {
                            nodes.Add(name);
                        }
                    }
                    finally
                    {
                        CloseHandle(dup);
                    }
                }
            }
            finally
            {
                foreach (IntPtr proc in procs.Values)
                {
                    if (proc != IntPtr.Zero)
                    {
                        CloseHandle(proc);
                    }
                }
            }
        }

        static string ObjectName(IntPtr handle)
        {
            int size = 512;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    int needed;
                    uint status = NtQueryObject(handle, 1, buf, size, out needed);
                    if (status == 0)
                    {
                        return ReadUnicode(buf);
                    }

                    if ((status != 0xC0000004) && (status != 0x80000005))
                    {
                        return null;
                    }

                    size = (needed > size) ? needed : size * 2;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }

            return null;
        }

        static string ReadUnicode(IntPtr buf)
        {
            int len = Marshal.ReadInt16(buf);
            if (len <= 0)
            {
                return null;
            }

            IntPtr chars = Marshal.ReadIntPtr(buf, IntPtr.Size);
            return Marshal.PtrToStringUni(chars, len / 2);
        }

        static IEnumerable<string> DosDevices(string com)
        {
            var buf = new char[4096];
            uint n = QueryDosDevice(com, buf, (uint)buf.Length);
            if (n == 0)
            {
                yield break;
            }

            string text = new string(buf, 0, (int)n);
            foreach (string name in text.Split('\0'))
            {
                if (name.Length > 0)
                {
                    yield return name;
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HandleEntry
        {
            public IntPtr Object;
            public IntPtr UniqueProcessId;
            public IntPtr HandleValue;
            public uint GrantedAccess;
            public ushort CreatorBackTraceIndex;
            public ushort ObjectTypeIndex;
            public uint HandleAttributes;
            public uint Reserved;
        }

        [DllImport("ntdll.dll")]
        static extern uint NtQuerySystemInformation(int cls, IntPtr buf, int len, out int needed);

        [DllImport("ntdll.dll")]
        static extern uint NtQueryObject(IntPtr handle, int cls, IntPtr buf, int len, out int needed);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern uint QueryDosDevice(string name, char[] buf, uint max);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DuplicateHandle(IntPtr srcProc, IntPtr srcHandle, IntPtr dstProc, out IntPtr target, uint access, bool inherit, uint options);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        static extern uint GetFileType(IntPtr handle);

        [DllImport("/usr/lib/libproc.dylib")]
        static extern int proc_listpids(uint type, uint typeinfo, IntPtr buffer, int buffersize);

        [DllImport("/usr/lib/libproc.dylib")]
        static extern int proc_pidinfo(int pid, int flavor, ulong arg, IntPtr buffer, int buffersize);

        [DllImport("/usr/lib/libproc.dylib")]
        static extern int proc_pidfdinfo(int pid, int fd, int flavor, IntPtr buffer, int buffersize);
    }
}

// vi: set sw=4 ts=8 expandtab:
