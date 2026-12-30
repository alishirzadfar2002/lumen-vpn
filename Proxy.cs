using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace LumenVPN {
    public sealed class ProxyState {
        public int Flags { get; set; }
        public string Server { get; set; }
        public string Bypass { get; set; }
        public string Pac { get; set; }
        internal bool Same(ProxyState other) { return Flags == other.Flags && Equal(Server,other.Server) && Equal(Bypass,other.Bypass) && Equal(Pac,other.Pac); }
        private static bool Equal(string first,string second) { return String.Equals(first ?? "",second ?? "",StringComparison.Ordinal); }
    }
    public sealed class ProxyJournal {
        public ProxyState Before { get; set; }
        public ProxyState Applied { get; set; }
    }
    internal static class Proxy {
        internal static readonly string MutexName = @"Local\LumenVPN-" + WindowsIdentity.GetCurrent().User.Value;
        private static readonly string Journal = Path.Combine(Data.Root,"proxy-recovery.dat");
        [StructLayout(LayoutKind.Sequential)] private struct OptionList { public int Size; public IntPtr Connection; public int Count; public int Error; public IntPtr Options; }
        [StructLayout(LayoutKind.Sequential)] private struct Option { public int Kind; public IntPtr Value; }
        [DllImport("wininet.dll",EntryPoint="InternetQueryOptionW",SetLastError=true)] private static extern bool Query(IntPtr handle,int option,ref OptionList buffer,ref int size);
        [DllImport("wininet.dll",EntryPoint="InternetSetOptionW",SetLastError=true)] private static extern bool Write(IntPtr handle,int option,ref OptionList buffer,int size);
        [DllImport("wininet.dll",EntryPoint="InternetSetOptionW",SetLastError=true)] private static extern bool Notify(IntPtr handle,int option,IntPtr buffer,int size);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
        internal static ProxyState Read() { return Exchange(null); }
        private static ProxyState Exchange(ProxyState state) {
            int count = 4, stride = Marshal.SizeOf(typeof(Option)); var block = Marshal.AllocHGlobal(count*stride);
            var pointers = new IntPtr[count];
            try {
                if (state != null) {
                    pointers[0] = new IntPtr(state.Flags);
                    pointers[1] = Marshal.StringToHGlobalUni(state.Server ?? ""); pointers[2] = Marshal.StringToHGlobalUni(state.Bypass ?? ""); pointers[3] = Marshal.StringToHGlobalUni(state.Pac ?? "");
                }
                for (int index = 0; index < count; index++) Marshal.StructureToPtr(new Option { Kind = state == null && index == 0 ? 10 : index+1, Value = pointers[index] },IntPtr.Add(block,index*stride),false);
                var list = new OptionList { Size=Marshal.SizeOf(typeof(OptionList)),Count=count,Options=block }; int size=list.Size;
                if (state != null) {
                    if (!Write(IntPtr.Zero,75,ref list,size)) throw new Win32Exception(Marshal.GetLastWin32Error());
                    Notify(IntPtr.Zero,39,IntPtr.Zero,0); Notify(IntPtr.Zero,37,IntPtr.Zero,0); Notify(IntPtr.Zero,95,IntPtr.Zero,0);
                    return state;
                }
                bool success = Query(IntPtr.Zero,75,ref list,ref size); int error = Marshal.GetLastWin32Error();
                for (int index = 0; index < count; index++) pointers[index] = ((Option)Marshal.PtrToStructure(IntPtr.Add(block,index*stride),typeof(Option))).Value;
                if (!success) throw new Win32Exception(error);
                return new ProxyState { Flags = unchecked((int)pointers[0].ToInt64()), Server = Marshal.PtrToStringUni(pointers[1]), Bypass = Marshal.PtrToStringUni(pointers[2]), Pac = Marshal.PtrToStringUni(pointers[3]) };
            } finally {
                for (int index=1;index<count;index++) if (pointers[index]!=IntPtr.Zero) { if (state == null) GlobalFree(pointers[index]); else Marshal.FreeHGlobal(pointers[index]); }
                Marshal.FreeHGlobal(block);
            }
        }
        internal static void Enable(int port) {
            if (File.Exists(Journal)) throw new InvalidOperationException("Recover the previous proxy session before connecting.");
            var journal = new ProxyJournal { Before=Read(), Applied=new ProxyState { Flags=3, Server="127.0.0.1:"+port, Pac="", Bypass="" } };
            Data.Atomic(Journal,ProtectedData.Protect(Encoding.UTF8.GetBytes(Data.Json().Serialize(journal)),null,DataProtectionScope.CurrentUser));
            try { Exchange(journal.Applied); if (!Read().Same(journal.Applied)) throw new InvalidOperationException("Windows did not accept the proxy settings."); }
            catch { Recover(); throw; }
        }
        internal static void EnsureEnabled(int port) {
            var desired = new ProxyState { Flags=3, Server="127.0.0.1:"+port, Pac="", Bypass="" };
            if (File.Exists(Journal)) {
                var journal = Data.Json().Deserialize<ProxyJournal>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Journal),null,DataProtectionScope.CurrentUser)));
                if (journal != null && journal.Applied != null && journal.Applied.Same(desired)) {
                    if (!Read().Same(desired)) {
                        Exchange(desired);
                        if (!Read().Same(desired)) throw new InvalidOperationException("Windows did not accept the proxy settings.");
                    }
                    return;
                }
                Recover();
            }
            Enable(port);
        }
        internal static bool RestoreNeeded(ProxyJournal journal,ProxyState current) { return current.Same(journal.Applied) && !current.Same(journal.Before); }
        internal static bool HasConfiguredProxy() {return (Read().Flags & 6)!=0;}
        internal static bool Recover() {
            if (!File.Exists(Journal)) return false;
            var journal = Data.Json().Deserialize<ProxyJournal>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Journal),null,DataProtectionScope.CurrentUser)));
            var current = Read(); bool external = !current.Same(journal.Before) && !current.Same(journal.Applied);
            if (RestoreNeeded(journal,current)) {
                Exchange(journal.Before);
                if (!Read().Same(journal.Before)) throw new InvalidOperationException("Windows proxy recovery could not be verified.");
            }
            File.Delete(Journal); return external;
        }
    }
}
