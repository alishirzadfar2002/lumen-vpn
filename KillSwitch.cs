using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LumenVPN {
    internal sealed class KillSwitchPlan {
        internal readonly bool Tunnel;
        internal readonly ulong TunnelLuid;
        internal readonly List<string> AllowedApps;
        internal readonly List<string> LanV4;
        internal readonly List<string> LanV6;

        internal KillSwitchPlan(bool tunnel,ulong tunnelLuid,IEnumerable<string> coreApps,IEnumerable<string> bypassApps) {
            Tunnel=tunnel;
            TunnelLuid=tunnel?tunnelLuid:0;
            var apps=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(coreApps!=null)foreach(var path in coreApps)if(!String.IsNullOrWhiteSpace(path))apps.Add(Path.GetFullPath(path));
            if(bypassApps!=null)foreach(var path in bypassApps)if(!String.IsNullOrWhiteSpace(path))apps.Add(Path.GetFullPath(path));
            AllowedApps=apps.OrderBy(path=>path,StringComparer.OrdinalIgnoreCase).ToList();
            LanV4=new List<string> {"10.0.0.0/8","172.16.0.0/12","192.168.0.0/16","169.254.0.0/16"};
            LanV6=new List<string> {"fe80::/10","fc00::/7"};
        }
    }

    internal static class KillSwitchRules {
        internal const byte WeightPermitCritical=15;
        internal const byte WeightBlockDns=12;
        internal const byte WeightPermitLan=10;
        internal const byte WeightBlockAll=1;

        internal static void ParseIpv4Cidr(string cidr,out uint addressHostOrder,out uint maskHostOrder) {
            var parts=cidr.Split('/');
            if(parts.Length!=2)throw new FormatException("Invalid IPv4 CIDR.");
            IPAddress ip;int prefix;
            if(!IPAddress.TryParse(parts[0],out ip) || ip.AddressFamily!=AddressFamily.InterNetwork || !Int32.TryParse(parts[1],out prefix) || prefix<0 || prefix>32)
                throw new FormatException("Invalid IPv4 CIDR.");
            var bytes=ip.GetAddressBytes();
            addressHostOrder=((uint)bytes[0]<<24)|((uint)bytes[1]<<16)|((uint)bytes[2]<<8)|bytes[3];
            maskHostOrder=prefix==0?0u:0xFFFFFFFFu<<(32-prefix);
            addressHostOrder&=maskHostOrder;
        }

        internal static void ParseIpv6Cidr(string cidr,out byte[] addressNetworkOrder,out byte prefixLength) {
            var parts=cidr.Split('/');
            if(parts.Length!=2)throw new FormatException("Invalid IPv6 CIDR.");
            IPAddress ip;int prefix;
            if(!IPAddress.TryParse(parts[0],out ip) || ip.AddressFamily!=AddressFamily.InterNetworkV6 || !Int32.TryParse(parts[1],out prefix) || prefix<0 || prefix>128)
                throw new FormatException("Invalid IPv6 CIDR.");
            addressNetworkOrder=ip.GetAddressBytes();
            prefixLength=(byte)prefix;
        }

        internal static string[] CoreExecutables(string singBoxPath) {
            var list=new List<string>();
            if(!String.IsNullOrWhiteSpace(singBoxPath)) {
                var full=Path.GetFullPath(singBoxPath);
                list.Add(full);
                var xray=Path.Combine(Path.GetDirectoryName(full),"xray.exe");
                if(File.Exists(xray))list.Add(xray);
            }
            return list.ToArray();
        }
    }

    internal static class WfpNative {
        internal const uint FwpmSessionFlagDynamic=0x00000001;
        internal const uint FwpActionBlock=0x00001001;
        internal const uint FwpActionPermit=0x00001002;
        internal const uint FwpUint8=1;
        internal const uint FwpUint16=2;
        internal const uint FwpUint32=3;
        internal const uint FwpUint64=4;
        internal const uint FwpByteBlobType=12;
        internal const uint FwpV4AddrMask=0x100;
        internal const uint FwpV6AddrMask=0x101;
        internal const uint FwpMatchEqual=0;
        internal const uint FwpMatchFlagsAllSet=6;
        internal const uint FwpConditionFlagIsLoopback=0x00000001;
        internal const byte IpProtoTcp=6;
        internal const byte IpProtoUdp=17;

        internal static readonly Guid LayerAleAuthConnectV4=new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82");
        internal static readonly Guid LayerAleAuthConnectV6=new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
        internal static readonly Guid ConditionAleAppId=new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971");
        internal static readonly Guid ConditionIpLocalInterface=new Guid("4cd62a49-59c3-4969-b7f3-bda5d32890a4");
        internal static readonly Guid ConditionIpRemoteAddress=new Guid("b235ae9a-1d64-49b8-a44c-5ff3d9095045");
        internal static readonly Guid ConditionIpRemotePort=new Guid("c35a604d-d22b-4e1a-91b4-68f674ee674b");
        internal static readonly Guid ConditionIpProtocol=new Guid("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");
        internal static readonly Guid ConditionFlags=new Guid("632ce23b-5167-435c-86d7-e903684aa80c");

        [StructLayout(LayoutKind.Explicit,Size=16)]
        internal struct DisplayData {
            [FieldOffset(0)] internal IntPtr Name;
            [FieldOffset(8)] internal IntPtr Description;
        }

        [StructLayout(LayoutKind.Explicit,Size=16)]
        internal struct ByteBlob {
            [FieldOffset(0)] internal uint Size;
            [FieldOffset(8)] internal IntPtr Data;
        }

        [StructLayout(LayoutKind.Explicit,Size=16)]
        internal struct Value {
            [FieldOffset(0)] internal uint Type;
            [FieldOffset(8)] internal ulong Data;
        }

        [StructLayout(LayoutKind.Explicit,Size=40)]
        internal struct FilterCondition {
            [FieldOffset(0)] internal Guid FieldKey;
            [FieldOffset(16)] internal uint MatchType;
            [FieldOffset(24)] internal Value ConditionValue;
        }

        [StructLayout(LayoutKind.Explicit,Size=20)]
        internal struct Action {
            [FieldOffset(0)] internal uint Type;
            [FieldOffset(4)] internal Guid FilterType;
        }

        [StructLayout(LayoutKind.Explicit,Size=72)]
        internal struct Session {
            [FieldOffset(0)] internal Guid SessionKey;
            [FieldOffset(16)] internal DisplayData DisplayData;
            [FieldOffset(32)] internal uint Flags;
            [FieldOffset(36)] internal uint TxnWaitTimeoutInMSec;
            [FieldOffset(40)] internal uint ProcessId;
            [FieldOffset(48)] internal IntPtr Sid;
            [FieldOffset(56)] internal IntPtr Username;
            [FieldOffset(64)] internal int KernelMode;
        }

        [StructLayout(LayoutKind.Explicit,Size=72)]
        internal struct SubLayer {
            [FieldOffset(0)] internal Guid SubLayerKey;
            [FieldOffset(16)] internal DisplayData DisplayData;
            [FieldOffset(32)] internal uint Flags;
            [FieldOffset(40)] internal IntPtr ProviderKey;
            [FieldOffset(48)] internal ByteBlob ProviderData;
            [FieldOffset(64)] internal ushort Weight;
        }

        [StructLayout(LayoutKind.Explicit,Size=200)]
        internal struct Filter {
            [FieldOffset(0)] internal Guid FilterKey;
            [FieldOffset(16)] internal DisplayData DisplayData;
            [FieldOffset(32)] internal uint Flags;
            [FieldOffset(40)] internal IntPtr ProviderKey;
            [FieldOffset(48)] internal ByteBlob ProviderData;
            [FieldOffset(64)] internal Guid LayerKey;
            [FieldOffset(80)] internal Guid SubLayerKey;
            [FieldOffset(96)] internal Value Weight;
            [FieldOffset(112)] internal uint NumFilterConditions;
            [FieldOffset(120)] internal IntPtr FilterCondition;
            [FieldOffset(128)] internal Action Action;
            [FieldOffset(152)] internal Guid ProviderContextKey;
            [FieldOffset(168)] internal IntPtr Reserved;
            [FieldOffset(176)] internal ulong FilterId;
            [FieldOffset(184)] internal Value EffectiveWeight;
        }

        [DllImport("fwpuclnt.dll",CharSet=CharSet.Unicode)]
        internal static extern uint FwpmEngineOpen0(string serverName,uint authnService,IntPtr authIdentity,ref Session session,out IntPtr engineHandle);
        [DllImport("fwpuclnt.dll")]
        internal static extern uint FwpmEngineClose0(IntPtr engineHandle);
        [DllImport("fwpuclnt.dll")]
        internal static extern uint FwpmTransactionBegin0(IntPtr engineHandle,uint flags);
        [DllImport("fwpuclnt.dll")]
        internal static extern uint FwpmTransactionCommit0(IntPtr engineHandle);
        [DllImport("fwpuclnt.dll")]
        internal static extern uint FwpmTransactionAbort0(IntPtr engineHandle);
        [DllImport("fwpuclnt.dll")]
        internal static extern uint FwpmSubLayerAdd0(IntPtr engineHandle,ref SubLayer subLayer,IntPtr sd);
        [DllImport("fwpuclnt.dll")]
        internal static extern uint FwpmFilterAdd0(IntPtr engineHandle,ref Filter filter,IntPtr sd,out ulong id);
        [DllImport("fwpuclnt.dll")]
        internal static extern uint FwpmFilterDeleteById0(IntPtr engineHandle,ulong id);
        [DllImport("fwpuclnt.dll",CharSet=CharSet.Unicode)]
        internal static extern uint FwpmGetAppIdFromFileName0(string fileName,out IntPtr appId);
        [DllImport("fwpuclnt.dll")]
        internal static extern void FwpmFreeMemory0(ref IntPtr p);
        [DllImport("iphlpapi.dll")]
        internal static extern int ConvertInterfaceIndexToLuid(uint interfaceIndex,out ulong interfaceLuid);
    }

    internal sealed class WfpEngine : IDisposable {
        private IntPtr engine;
        private readonly Guid subLayerKey=Guid.NewGuid();
        private readonly List<ulong> filterIds=new List<ulong>();
        private readonly IntPtr subLayerName;
        private readonly IntPtr subLayerDescription;
        private bool disposed;

        internal WfpEngine() {
            subLayerName=Marshal.StringToHGlobalUni("Lumen VPN Kill Switch");
            subLayerDescription=Marshal.StringToHGlobalUni("Blocks outbound traffic outside the VPN tunnel.");
            var session=new WfpNative.Session {
                SessionKey=Guid.NewGuid(),
                DisplayData=new WfpNative.DisplayData {Name=subLayerName,Description=subLayerDescription},
                Flags=WfpNative.FwpmSessionFlagDynamic,
                TxnWaitTimeoutInMSec=5000
            };
            // RPC_C_AUTHN_DEFAULT = 0xFFFFFFFF
            uint status=WfpNative.FwpmEngineOpen0(null,0xFFFFFFFFu,IntPtr.Zero,ref session,out engine);
            if(status!=0) {
                FreeStrings();
                throw new Win32Exception(unchecked((int)status),"Could not open Windows Filtering Platform.");
            }
            var subLayer=new WfpNative.SubLayer {
                SubLayerKey=subLayerKey,
                DisplayData=new WfpNative.DisplayData {Name=subLayerName,Description=subLayerDescription},
                Weight=0xFFFF
            };
            status=WfpNative.FwpmSubLayerAdd0(engine,ref subLayer,IntPtr.Zero);
            if(status!=0) {
                Dispose();
                throw new Win32Exception(unchecked((int)status),"Could not create the Kill Switch sublayer.");
            }
        }

        private void FreeStrings() {
            if(subLayerName!=IntPtr.Zero)Marshal.FreeHGlobal(subLayerName);
            if(subLayerDescription!=IntPtr.Zero)Marshal.FreeHGlobal(subLayerDescription);
        }

        internal void Apply(KillSwitchPlan plan) {
            if(disposed || engine==IntPtr.Zero)throw new ObjectDisposedException("WfpEngine");
            var allocations=new List<IntPtr>();
            var wfpMemory=new List<IntPtr>();
            var added=new List<ulong>();
            uint status=WfpNative.FwpmTransactionBegin0(engine,0);
            if(status!=0)throw new Win32Exception(unchecked((int)status),"Could not start WFP transaction.");
            bool committed=false;
            try {
                foreach(var oldId in filterIds)WfpNative.FwpmFilterDeleteById0(engine,oldId);
                foreach(var layer in new[]{WfpNative.LayerAleAuthConnectV4,WfpNative.LayerAleAuthConnectV6}) {
                    // 1. Permit loopback
                    AddFilter(layer,WfpNative.FwpActionPermit,KillSwitchRules.WeightPermitCritical,
                        new[]{CondFlags(WfpNative.FwpConditionFlagIsLoopback)},"Allow loopback",allocations,added);

                    // 2. Permit VPN tunnel interface (in TUN mode once LUID is known)
                    if(plan.Tunnel && plan.TunnelLuid!=0) {
                        var luidPtr=AllocUInt64(plan.TunnelLuid,allocations);
                        AddFilter(layer,WfpNative.FwpActionPermit,KillSwitchRules.WeightPermitCritical,
                            new[]{CondPtr(WfpNative.ConditionIpLocalInterface,WfpNative.FwpUint64,luidPtr)},"Allow VPN tunnel",allocations,added);
                    }

                    // 3. Block plaintext DNS outside tunnel / core / bypassed apps
                    foreach(var proto in new[]{WfpNative.IpProtoUdp,WfpNative.IpProtoTcp}) {
                        AddFilter(layer,WfpNative.FwpActionBlock,KillSwitchRules.WeightBlockDns,
                            new[]{CondU8(WfpNative.ConditionIpProtocol,proto),CondU16(WfpNative.ConditionIpRemotePort,53)},"Block DNS leak",allocations,added);
                    }

                    // 4. Permit DHCP client renewal
                    ushort dhcpPort=layer==WfpNative.LayerAleAuthConnectV4?(ushort)67:(ushort)547;
                    AddFilter(layer,WfpNative.FwpActionPermit,KillSwitchRules.WeightPermitLan,
                        new[]{CondU8(WfpNative.ConditionIpProtocol,WfpNative.IpProtoUdp),CondU16(WfpNative.ConditionIpRemotePort,dhcpPort)},"Allow DHCP",allocations,added);

                    // 5. Permit local LAN / link-local subnets (DNS already blocked at weight 12)
                    if(layer==WfpNative.LayerAleAuthConnectV4) {
                        foreach(var cidr in plan.LanV4) {
                            uint addr,mask;KillSwitchRules.ParseIpv4Cidr(cidr,out addr,out mask);
                            var ptr=AllocV4Mask(addr,mask,allocations);
                            AddFilter(layer,WfpNative.FwpActionPermit,KillSwitchRules.WeightPermitLan,
                                new[]{CondPtr(WfpNative.ConditionIpRemoteAddress,WfpNative.FwpV4AddrMask,ptr)},"Allow LAN",allocations,added);
                        }
                    } else {
                        foreach(var cidr in plan.LanV6) {
                            byte[] addr;byte prefix;KillSwitchRules.ParseIpv6Cidr(cidr,out addr,out prefix);
                            var ptr=AllocV6Mask(addr,prefix,allocations);
                            AddFilter(layer,WfpNative.FwpActionPermit,KillSwitchRules.WeightPermitLan,
                                new[]{CondPtr(WfpNative.ConditionIpRemoteAddress,WfpNative.FwpV6AddrMask,ptr)},"Allow LAN",allocations,added);
                        }
                    }

                    // 6. Catch-all block
                    AddFilter(layer,WfpNative.FwpActionBlock,KillSwitchRules.WeightBlockAll,null,"Block non-VPN traffic",allocations,added);
                }

                // 7. Permit VPN core binaries and user-bypassed apps
                foreach(var app in plan.AllowedApps) {
                    if(!File.Exists(app))continue;
                    IntPtr appId;
                    uint appStatus=WfpNative.FwpmGetAppIdFromFileName0(app,out appId);
                    if(appStatus!=0)continue;
                    wfpMemory.Add(appId);
                    foreach(var layer in new[]{WfpNative.LayerAleAuthConnectV4,WfpNative.LayerAleAuthConnectV6}) {
                        AddFilter(layer,WfpNative.FwpActionPermit,KillSwitchRules.WeightPermitCritical,
                            new[]{CondPtr(WfpNative.ConditionAleAppId,WfpNative.FwpByteBlobType,appId)},"Allow permitted app",allocations,added);
                    }
                }

                status=WfpNative.FwpmTransactionCommit0(engine);
                if(status!=0)throw new Win32Exception(unchecked((int)status),"Could not commit Kill Switch rules.");
                committed=true;
                filterIds.Clear();
                filterIds.AddRange(added);
            } finally {
                if(!committed)WfpNative.FwpmTransactionAbort0(engine);
                foreach(var ptr in allocations)Marshal.FreeHGlobal(ptr);
                for(int index=0;index<wfpMemory.Count;index++) {
                    var ptr=wfpMemory[index];
                    if(ptr!=IntPtr.Zero)WfpNative.FwpmFreeMemory0(ref ptr);
                }
            }
        }

        internal void Clear() {
            if(disposed || engine==IntPtr.Zero || filterIds.Count==0)return;
            uint status=WfpNative.FwpmTransactionBegin0(engine,0);
            if(status!=0)return;
            bool committed=false;
            try {
                foreach(var id in filterIds)WfpNative.FwpmFilterDeleteById0(engine,id);
                status=WfpNative.FwpmTransactionCommit0(engine);
                if(status==0){committed=true;filterIds.Clear();}
            } finally {
                if(!committed)WfpNative.FwpmTransactionAbort0(engine);
            }
        }

        private void AddFilter(Guid layer,uint action,byte weight,WfpNative.FilterCondition[] conditions,string label,List<IntPtr> allocations,List<ulong> added) {
            IntPtr namePtr=Marshal.StringToHGlobalUni("Lumen VPN · "+label);
            allocations.Add(namePtr);
            IntPtr condPtr=IntPtr.Zero;
            int count=conditions==null?0:conditions.Length;
            if(count>0) {
                int stride=Marshal.SizeOf(typeof(WfpNative.FilterCondition));
                condPtr=Marshal.AllocHGlobal(stride*count);
                allocations.Add(condPtr);
                for(int index=0;index<count;index++)Marshal.StructureToPtr(conditions[index],IntPtr.Add(condPtr,index*stride),false);
            }
            var filter=new WfpNative.Filter {
                FilterKey=Guid.NewGuid(),
                DisplayData=new WfpNative.DisplayData {Name=namePtr,Description=subLayerDescription},
                LayerKey=layer,
                SubLayerKey=subLayerKey,
                Weight=new WfpNative.Value {Type=WfpNative.FwpUint8,Data=weight},
                NumFilterConditions=(uint)count,
                FilterCondition=condPtr,
                Action=new WfpNative.Action {Type=action}
            };
            ulong id;
            uint status=WfpNative.FwpmFilterAdd0(engine,ref filter,IntPtr.Zero,out id);
            if(status!=0)throw new Win32Exception(unchecked((int)status),"Could not add Kill Switch rule: "+label);
            added.Add(id);
        }

        private static WfpNative.FilterCondition CondFlags(uint flags) {
            return new WfpNative.FilterCondition {
                FieldKey=WfpNative.ConditionFlags,
                MatchType=WfpNative.FwpMatchFlagsAllSet,
                ConditionValue=new WfpNative.Value {Type=WfpNative.FwpUint32,Data=flags}
            };
        }

        private static WfpNative.FilterCondition CondU8(Guid field,byte value) {
            return new WfpNative.FilterCondition {
                FieldKey=field,
                MatchType=WfpNative.FwpMatchEqual,
                ConditionValue=new WfpNative.Value {Type=WfpNative.FwpUint8,Data=value}
            };
        }

        private static WfpNative.FilterCondition CondU16(Guid field,ushort value) {
            return new WfpNative.FilterCondition {
                FieldKey=field,
                MatchType=WfpNative.FwpMatchEqual,
                ConditionValue=new WfpNative.Value {Type=WfpNative.FwpUint16,Data=value}
            };
        }

        private static WfpNative.FilterCondition CondPtr(Guid field,uint type,IntPtr ptr) {
            return new WfpNative.FilterCondition {
                FieldKey=field,
                MatchType=WfpNative.FwpMatchEqual,
                ConditionValue=new WfpNative.Value {Type=type,Data=unchecked((ulong)ptr.ToInt64())}
            };
        }

        private static IntPtr AllocUInt64(ulong value,List<IntPtr> allocations) {
            var ptr=Marshal.AllocHGlobal(8);
            Marshal.WriteInt64(ptr,unchecked((long)value));
            allocations.Add(ptr);
            return ptr;
        }

        private static IntPtr AllocV4Mask(uint addr,uint mask,List<IntPtr> allocations) {
            var ptr=Marshal.AllocHGlobal(8);
            Marshal.WriteInt32(ptr,0,unchecked((int)addr));
            Marshal.WriteInt32(ptr,4,unchecked((int)mask));
            allocations.Add(ptr);
            return ptr;
        }

        private static IntPtr AllocV6Mask(byte[] addr,byte prefix,List<IntPtr> allocations) {
            var ptr=Marshal.AllocHGlobal(20);
            for(int index=0;index<20;index++)Marshal.WriteByte(ptr,index,0);
            Marshal.Copy(addr,0,ptr,16);
            Marshal.WriteByte(ptr,16,prefix);
            allocations.Add(ptr);
            return ptr;
        }

        public void Dispose() {
            if(disposed)return;
            disposed=true;
            if(engine!=IntPtr.Zero) {
                WfpNative.FwpmEngineClose0(engine);
                engine=IntPtr.Zero;
            }
            FreeStrings();
        }
    }

    internal sealed class KillSwitchSession : IDisposable {
        private readonly object sync=new object();
        private readonly string id;
        private NamedPipeServerStream pipe;
        private Process host;
        private EventWaitHandle stopEvent;
        private EventWaitHandle coreStoppedEvent;
        private volatile bool disposed;

        internal bool Alive {
            get {
                if(disposed)return false;
                try {return host!=null && !host.HasExited;} catch(InvalidOperationException) {return false;}
            }
        }

        internal bool CoreAlive {
            get {
                if(disposed || !Alive)return false;
                return coreStoppedEvent!=null && !coreStoppedEvent.WaitOne(0);
            }
        }

        internal int HostProcessId { get { return host==null?0:host.Id; } }

        private KillSwitchSession(string id) {this.id=id;}

        internal static KillSwitchSession Start(string singBoxPath,bool tunnel,ulong tunnelLuid,IEnumerable<string> bypassApps,CancellationToken cancel) {
            var id="LumenVPN-KS-"+Guid.NewGuid().ToString("N");
            var session=new KillSwitchSession(id);
            try {
                session.stopEvent=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\"+id);
                session.coreStoppedEvent=new EventWaitHandle(true,EventResetMode.ManualReset,@"Local\"+id+"-CoreStopped");
                session.pipe=new NamedPipeServerStream(id,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
                using(var current=Process.GetCurrentProcess()) {
                    try {
                        session.host=Process.Start(new ProcessStartInfo(typeof(Program).Assembly.Location,"--kill-switch "+current.Id+" "+id) {
                            UseShellExecute=true,Verb=TunnelHost.IsElevated()?"":"runas",WindowStyle=ProcessWindowStyle.Hidden
                        });
                    } catch(Win32Exception error) {
                        if(error.NativeErrorCode==1223)throw new InvalidOperationException("Windows administrator approval was canceled.");
                        throw;
                    }
                }
                using(var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                    limit.CancelAfter(TimeSpan.FromSeconds(15));
                    try {
                        session.pipe.WaitForConnectionAsync(limit.Token).GetAwaiter().GetResult();
                        uint peer;
                        if(session.host==null || !TunnelHost.GetNamedPipeClientProcessId(session.pipe.SafePipeHandle.DangerousGetHandle(),out peer) || peer!=session.host.Id)
                            throw new InvalidOperationException("Windows Kill Switch helper identity could not be verified.");
                    } catch(OperationCanceledException) {
                        cancel.ThrowIfCancellationRequested();
                        throw new InvalidOperationException("Windows Kill Switch helper did not respond.");
                    }
                }
                session.Apply(singBoxPath,tunnel,tunnelLuid,bypassApps);
                return session;
            } catch {
                session.Dispose();
                throw;
            }
        }

        internal void Apply(string singBoxPath,bool tunnel,ulong tunnelLuid,IEnumerable<string> bypassApps) {
            var coreApps=KillSwitchRules.CoreExecutables(singBoxPath);
            var bypass=bypassApps==null?new string[0]:bypassApps.ToArray();
            Send(Data.Obj("action","apply","tunnel",tunnel,"tunnelLuid",tunnelLuid.ToString(System.Globalization.CultureInfo.InvariantCulture),"coreApps",coreApps,"bypassApps",bypass));
        }

        internal Task ApplyAsync(string singBoxPath,bool tunnel,ulong tunnelLuid,IEnumerable<string> bypassApps,CancellationToken cancel) {
            return Task.Run(()=>{cancel.ThrowIfCancellationRequested();Apply(singBoxPath,tunnel,tunnelLuid,bypassApps);},cancel);
        }

        internal void Clear() {
            Send(Data.Obj("action","clear"));
        }

        internal Task ClearAsync(CancellationToken cancel) {
            return Task.Run(()=>{cancel.ThrowIfCancellationRequested();Clear();},cancel);
        }

        internal void StartTunnelCore(string config) {
            coreStoppedEvent.Reset();
            try {
                Send(Data.Obj("action","start-core","config",config));
            } catch {
                coreStoppedEvent.Set();
                throw;
            }
        }

        internal void StopTunnelCore() {
            if(disposed || !Alive)return;
            try {Send(Data.Obj("action","stop-core"));} catch {}
            finally {try {if(coreStoppedEvent!=null)coreStoppedEvent.Set();} catch {}}
        }

        private void Send(Dictionary<string,object> command) {
            if(disposed)throw new ObjectDisposedException("KillSwitchSession");
            lock(sync) {
                if(disposed || pipe==null || !pipe.IsConnected)throw new InvalidOperationException("Windows Kill Switch helper is not running.");
                using(var writer=new BinaryWriter(pipe,Encoding.UTF8,true))
                using(var reader=new BinaryReader(pipe,Encoding.UTF8,true)) {
                    writer.Write(Data.Json().Serialize(command));
                    writer.Flush();
                    var reply=reader.ReadString();
                    var response=Data.Json().Deserialize<Dictionary<string,object>>(reply);
                    if(response==null || !Object.Equals(response.ContainsKey("ok")?response["ok"]:null,true))
                        throw new InvalidOperationException(response!=null && response.ContainsKey("error")?Convert.ToString(response["error"]):"Windows Kill Switch rejected the command.");
                }
            }
        }

        public void Dispose() {
            if(disposed)return;
            disposed=true;
            try {
                if(stopEvent!=null)stopEvent.Set();
                if(pipe!=null && pipe.IsConnected) {
                    try {
                        using(var writer=new BinaryWriter(pipe,Encoding.UTF8,true)) {
                            writer.Write(Data.Json().Serialize(Data.Obj("action","shutdown")));
                            writer.Flush();
                        }
                    } catch {}
                }
                if(host!=null) {
                    try {if(!host.WaitForExit(5000))host.Kill();} catch {}
                }
            } finally {
                if(pipe!=null)pipe.Dispose();
                if(stopEvent!=null)stopEvent.Dispose();
                if(coreStoppedEvent!=null)coreStoppedEvent.Dispose();
                if(host!=null)host.Dispose();
            }
        }
    }

    internal static class KillSwitchHost {
        private static Process running;
        private static Job job;
        private static bool consoleReady;
        private static readonly object coreLock=new object();

        internal static int Run(int parentId,string id) {
            if(!TunnelHost.IsElevated())return 2;
            try {
                using(var parent=Process.GetProcessById(parentId))
                using(var stop=EventWaitHandle.OpenExisting(@"Local\"+id))
                using(var coreStopped=EventWaitHandle.OpenExisting(@"Local\"+id+"-CoreStopped"))
                using(var wfp=new WfpEngine())
                using(var pipe=new NamedPipeClientStream(".",id,PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification)) {
                    pipe.Connect(5000);
                    uint owner;
                    if(!TunnelHost.GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(),out owner) || owner!=parentId)return 2;
                    bool done=false;
                    var watcher=new Thread(()=>{
                        while(!done) {
                            try {
                                if(parent.HasExited || stop.WaitOne(120)) {
                                    done=true;
                                    try {pipe.Close();} catch {}
                                    return;
                                }
                                lock(coreLock) {
                                    if(running!=null && running.HasExited) {
                                        CleanupCore();
                                        coreStopped.Set();
                                    }
                                }
                            } catch {
                                done=true;
                                try {pipe.Close();} catch {}
                                return;
                            }
                        }
                    }) {IsBackground=true};
                    watcher.Start();
                    try {
                        using(var reader=new BinaryReader(pipe,Encoding.UTF8,true))
                        using(var writer=new BinaryWriter(pipe,Encoding.UTF8,true)) {
                            while(!done) {
                                string raw;
                                try {raw=reader.ReadString();} catch {break;}
                                Dictionary<string,object> cmd;
                                try {cmd=Data.Json().Deserialize<Dictionary<string,object>>(raw);}
                                catch {WriteReply(writer,false,"Invalid Kill Switch command.");continue;}
                                string action=Profiles.Get(cmd,"action");
                                try {
                                    if(action=="apply") {
                                        bool tunnel=Object.Equals(cmd.ContainsKey("tunnel")?cmd["tunnel"]:null,true);
                                        ulong luid=0;
                                        UInt64.TryParse(Profiles.Get(cmd,"tunnelLuid","0"),out luid);
                                        var coreApps=ReadList(cmd,"coreApps");
                                        var bypassApps=ReadList(cmd,"bypassApps");
                                        wfp.Apply(new KillSwitchPlan(tunnel,luid,coreApps,bypassApps));
                                        WriteReply(writer,true,null);
                                    } else if(action=="clear") {
                                        wfp.Clear();
                                        WriteReply(writer,true,null);
                                    } else if(action=="start-core") {
                                        string config=Profiles.Get(cmd,"config");
                                        StartCore(config,coreStopped);
                                        WriteReply(writer,true,null);
                                    } else if(action=="stop-core") {
                                        StopCore(coreStopped);
                                        WriteReply(writer,true,null);
                                    } else if(action=="shutdown") {
                                        StopCore(coreStopped);
                                        WriteReply(writer,true,null);
                                        done=true;
                                    } else {
                                        WriteReply(writer,false,"Unknown Kill Switch command.");
                                    }
                                } catch(Exception error) {
                                    WriteReply(writer,false,error.Message);
                                }
                            }
                        }
                    } finally {
                        done=true;
                        StopCore(coreStopped);
                    }
                }
                return 0;
            } catch {
                return 1;
            }
        }

        private static string[] ReadList(Dictionary<string,object> map,string key) {
            object raw;
            if(!map.TryGetValue(key,out raw) || raw==null)return new string[0];
            var enumerable=raw as System.Collections.IEnumerable;
            if(enumerable==null)return new string[0];
            return enumerable.Cast<object>().Where(item=>item!=null).Select(item=>Convert.ToString(item)).Where(item=>item.Length>0).ToArray();
        }

        private static void WriteReply(BinaryWriter writer,bool ok,string error) {
            writer.Write(Data.Json().Serialize(error==null?Data.Obj("ok",ok):Data.Obj("ok",ok,"error",error)));
            writer.Flush();
        }

        private static void StartCore(string config,EventWaitHandle coreStopped) {
            lock(coreLock) {
                StopCoreLocked(coreStopped);
                Core.Verify(Core.Binary);
                if(!consoleReady) {
                    if(!TunnelHost.CreateHiddenConsole())throw new InvalidOperationException("Could not create hidden console for Windows tunnel.");
                    consoleReady=true;
                }
                TunnelHost.RestoreInterrupt();
                coreStopped.Reset();
                running=Core.SpawnTunnelCore(Core.Binary,config,out job);
            }
        }

        private static void StopCore(EventWaitHandle coreStopped) {
            lock(coreLock)StopCoreLocked(coreStopped);
        }

        private static void StopCoreLocked(EventWaitHandle coreStopped) {
            if(running!=null) {
                try {
                    if(!running.HasExited && TunnelHost.SignalInterrupt())Core.WaitForCoreExit(running,5000);
                } catch {}
            }
            CleanupCore();
            try {TunnelHost.FlushDns();} catch {}
            coreStopped.Set();
        }

        private static void CleanupCore() {
            if(job!=null){try {job.Dispose();} catch {} job=null;}
            if(running!=null){try {running.Dispose();} catch {} running=null;}
        }
    }
}
