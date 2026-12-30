using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LumenVPN {
    internal sealed class Job : IDisposable {
        [StructLayout(LayoutKind.Sequential)] private struct Basic { public long ProcessTime,JobTime; public uint Flags; public UIntPtr Minimum,Maximum; public uint Active; public UIntPtr Affinity; public uint Priority,Scheduling; }
        [StructLayout(LayoutKind.Sequential)] private struct Extended { public Basic Basic; public ulong Read,Write,Other,ReadBytes,WriteBytes,OtherBytes; public UIntPtr ProcessMemory,JobMemory,PeakProcess,PeakJob; }
        [DllImport("kernel32.dll",SetLastError=true)] private static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool SetInformationJobObject(SafeFileHandle handle,int type,ref Extended value,int size);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool AssignProcessToJobObject(SafeFileHandle handle,IntPtr process);
        private readonly SafeFileHandle handle;
        internal Job(Process process) {
            handle=CreateJobObject(IntPtr.Zero,null);
            var value=new Extended { Basic=new Basic { Flags=0x2000 } };
            if (handle.IsInvalid || !SetInformationJobObject(handle,9,ref value,Marshal.SizeOf(typeof(Extended))) || !AssignProcessToJobObject(handle,process.Handle)) {
                int error=Marshal.GetLastWin32Error(); handle.Dispose(); throw new Win32Exception(error);
            }
        }
        public void Dispose() { handle.Dispose(); }
    }
}
