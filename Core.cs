using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LumenVPN {
    internal sealed partial class Core : IDisposable {
        internal const string Version="1.15.0-alpha.16";
        internal const string DefaultProbe="https://www.gstatic.com/generate_204";
        private static readonly Uri BackupProbe = new Uri("https://cp.cloudflare.com/generate_204");
        private const string ArchiveHash="4956B86FAB1E436E6EB079A39B99C077BF4DB756275208295873FC734C4BFE68";
        private const string BinaryHash="FA8935F9674EB89FA02285DC215119BE691DFA5A0DD37A0FAE189C4FFE73507C";
        private const string Package="sing-box-"+Version+"-windows-amd64";
        private const string CronetHash="605AF9EFEB8DAEAB3926F6C3F34E0F075EDF31645E2952BE2E2A5DCA13A97FC2";
        private static readonly string DownloadedBinary=Path.Combine(Data.Root,"core-"+Version,"sing-box.exe");
        private static readonly string CronetFile="libcronet.dll";
        internal static readonly string BundledBinary=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"core","sing-box.exe");
        internal static bool IsBundled {get {return File.Exists(BundledBinary);}}
        internal static string Binary {get {return IsBundled?BundledBinary:DownloadedBinary;}}
        private Process process;
        private Job job;
        private Process xrayProcess;
        private Job xrayJob;
        private int xrayPort, xrayDialPort;
        private readonly string xrayPassword=Guid.NewGuid().ToString("N");
        private readonly string xrayDialPassword=Guid.NewGuid().ToString("N");
        private Process elevatedHost;
        private KillSwitchSession sharedKillSwitch;
        private EventWaitHandle tunnelStop;
        private EventWaitHandle tunnelStopped;
        private volatile bool disposed;
        private readonly int api;
        private readonly string token=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        internal int Port { get; private set; }
        private readonly int probePort;
        private readonly RoutingRules rules;
        internal bool IsTunnel {get;private set;}
        internal ulong TunnelLuid {get;private set;}
        internal int UpstreamPort {get {return probePort;}}
        internal int ProcessId { get { return IsTunnel?(sharedKillSwitch!=null?sharedKillSwitch.HostProcessId:elevatedHost.Id):process.Id; } }
        internal bool Alive {
            get {
                if(disposed)return false;
                try {
                    if(xrayProcess!=null && xrayProcess.HasExited)return false;
                    if(IsTunnel)return sharedKillSwitch!=null?sharedKillSwitch.CoreAlive:(tunnelStopped!=null && !tunnelStopped.WaitOne(0));
                    return process!=null && !process.HasExited;
                } catch(InvalidOperationException) {if(disposed)return false;throw;}
            }
        }
        private Core(int port,bool liveRouting,bool tunnel) {
            Port=port;
            IsTunnel=tunnel;
            do {api=FreePort();} while(api==port);
            if(liveRouting)do {probePort=FreePort();} while(probePort==port || probePort==api);
            else probePort=port;
            if(liveRouting)rules=new RoutingRules();
        }
        internal static int FreePort() {
            var listener=new TcpListener(IPAddress.Loopback,0); listener.Start();
            try {return ((IPEndPoint)listener.LocalEndpoint).Port;} finally {listener.Stop();}
        }
        internal static void Verify(string path) {
            VerifyFile(path,BinaryHash);
            VerifyFile(Path.Combine(Path.GetDirectoryName(path),CronetFile),CronetHash);
        }
        private static void VerifyFile(string path,string expectedHash) {
            using (var file=File.OpenRead(path)) using (var sha=System.Security.Cryptography.SHA256.Create())
                if (!String.Equals(BitConverter.ToString(sha.ComputeHash(file)).Replace("-",""),expectedHash,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Core failed SHA-256 verification.");
        }
        internal static async Task Install(CancellationToken cancellation) {
            using (var client=Http.Client(-1,180,true)) using (var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation)) {
                timeout.CancelAfter(TimeSpan.FromMinutes(3));
                var url="https://github.com/SagerNet/sing-box/releases/download/v"+Version+"/"+Package+".zip";
                using (var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false)) {
                    response.EnsureSuccessStatusCode();
                    using (var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false)) using (timeout.Token.Register(stream.Dispose)) {
                        InstallArchive(stream,timeout.Token);
                    }
                }
            }
        }
        internal static void InstallArchive(Stream stream,CancellationToken token) {
            var archive=Data.Read(stream,48*1024*1024);
            if(Data.Hash(archive)!=ArchiveHash)throw new InvalidDataException("Official archive failed SHA-256 verification.");
            using(var zip=new ZipArchive(new MemoryStream(archive),ZipArchiveMode.Read))
            using(var executable=zip.GetEntry(Package+"/sing-box.exe").Open())
            using(var library=zip.GetEntry(Package+"/"+CronetFile).Open()) {
                var bytes=Data.Read(executable,180*1024*1024);
                if(Data.Hash(bytes)!=BinaryHash)throw new InvalidDataException("Core failed SHA-256 verification.");
                var cronet=Data.Read(library,32*1024*1024);
                if(Data.Hash(cronet)!=CronetHash)throw new InvalidDataException("Core library failed SHA-256 verification.");
                token.ThrowIfCancellationRequested();
                Data.Atomic(Path.Combine(Path.GetDirectoryName(DownloadedBinary),CronetFile),cronet);
                Data.Atomic(DownloadedBinary,bytes);
            }
        }
        private string Configuration(Profile profile) {
            var upstream=xrayPort==0?new Dictionary<string,object>(profile.Outbound):Data.Obj("type","socks","server","127.0.0.1","server_port",xrayPort,"version","5","username","lumenvpn","password",xrayPassword);
            upstream.Add("tag","upstream");
            var inbounds=new List<object> {Data.Obj("type","mixed","tag","local","listen","127.0.0.1","listen_port",Port)};
            var outbounds=new List<object> {upstream};
            var route=Data.Obj("final","upstream");
            var configuration=Data.Obj("log",Data.Obj("disabled",true),"inbounds",inbounds,"outbounds",outbounds,"route",route,
                "experimental",Data.Obj("clash_api",Data.Obj("external_controller","127.0.0.1:"+api,"secret",token)));
            if(rules!=null) {
                inbounds.Add(Data.Obj("type","mixed","tag","health","listen","127.0.0.1","listen_port",probePort));
                outbounds.Add(Data.Obj("type","direct","tag","direct","domain_resolver","system"));
                bool nativeIpv6=IsTunnel && TunnelHost.HasNativeIpv6();
                configuration.Add("dns",rules.Dns(IsTunnel,nativeIpv6));
                var routing=new List<object> {Data.Obj("inbound","health","action","route","outbound","upstream")};
                if(IsTunnel) {
                    var addresses=new[]{"172.31.246.1/30","fd73:6d61:6c6c::1/126"};
                    inbounds.Add(Data.Obj("type","tun","tag","tunnel","interface_name",TunnelHost.InterfaceName,"address",addresses,
                        "mtu",1400,"auto_route",true,"strict_route",true,"dns_mode","hijack"));
                    upstream["domain_resolver"]="system";
                    route.Add("auto_detect_interface",true);
                    routing.Add(Data.Obj("inbound","tunnel","port",53,"action","hijack-dns"));
                }
                if(IsTunnel) {
                    routing.Add(Data.Obj("rule_set",new[]{"bypass-apps"},"action","route","outbound","direct"));
                    routing.Add(Data.Obj("inbound","tunnel","ip_is_private",true,"action","route","outbound","direct"));
                    routing.Add(Data.Obj("inbound","tunnel","action","sniff","sniffer",new[]{"http","tls","quic"}));
                }
                routing.Add(Data.Obj("rule_set",IsTunnel?new[]{"bypass-domains"}:new[]{"bypass-apps","bypass-domains"},"action","route","outbound","direct"));
                route.Add("find_process",true);
                route.Add("rules",routing);
                route.Add("rule_set",rules.Definitions());
            }
            if(xrayDialPort!=0) {
                inbounds.Add(Data.Obj("type","mixed","tag","xray-dial","listen","127.0.0.1","listen_port",xrayDialPort,"users",new[]{Data.Obj("username","lumenvpn","password",xrayDialPassword)}));
                ((List<object>)route["rules"]).Insert(0,Data.Obj("inbound","xray-dial","action","route","outbound","direct"));
            }
            return Data.Json().Serialize(configuration);
        }
        internal async Task<long> Probe(Uri uri,CancellationToken cancel) {
            if(uri.IsLoopback)throw new InvalidOperationException("The configured probe must not be a loopback URL.");
            if(uri.AbsoluteUri!=DefaultProbe)return await ProbeOnce(uri,8,cancel).ConfigureAwait(false);
            try {return await ProbeOnce(uri,6,cancel).ConfigureAwait(false);}
            catch(OperationCanceledException) {cancel.ThrowIfCancellationRequested();}
            catch(HttpRequestException) {}
            catch(ProbeStatusException) {}
            cancel.ThrowIfCancellationRequested();
            return await ProbeOnce(BackupProbe,6,cancel).ConfigureAwait(false);
        }
        internal void VerifyTunnel() {
            if(!IsTunnel)return;
            uint chosen;
            var adapter=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(item=>item.Name==TunnelHost.InterfaceName);
            var ipv4=adapter==null?null:adapter.GetIPProperties().GetIPv4Properties();
            if(ipv4==null || adapter.OperationalStatus!=OperationalStatus.Up || TunnelHost.GetBestInterface(0x01010101,out chosen)!=0 || ipv4.Index!=chosen)
                throw new InvalidOperationException("Windows tunnel started but Windows did not route traffic to it.");
            TunnelLuid=TunnelHost.GetInterfaceLuid((uint)ipv4.Index);
            TunnelHost.FlushDns();
        }
        internal async Task ResetConnections(CancellationToken cancel) {
            using(var client=Http.Client(0,3)) {
                client.DefaultRequestHeaders.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",token);
                using(var response=await client.DeleteAsync("http://127.0.0.1:"+api+"/connections",cancel).ConfigureAwait(false))response.EnsureSuccessStatusCode();
            }
            if(IsTunnel)TunnelHost.FlushDns();
        }
        private sealed class ProbeStatusException : InvalidOperationException {
            internal ProbeStatusException():base("The configured probe did not return HTTP 204 through the proxy.") {}
        }
        private async Task<long> ProbeOnce(Uri uri,int seconds,CancellationToken cancel) {
            using (var client=Http.Client(probePort,seconds)) {
                var clock=Stopwatch.StartNew();
                using (var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,cancel).ConfigureAwait(false)) {
                    if (response.StatusCode!=HttpStatusCode.NoContent) throw new ProbeStatusException();
                    return clock.ElapsedMilliseconds;
                }
            }
        }
        private async Task<Dictionary<string,object>> ApiJson(string path,CancellationToken cancel) {
            using (var client=Http.Client(0,1)) {
                client.DefaultRequestHeaders.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",token);
                using (var response=await client.GetAsync("http://127.0.0.1:"+api+path,cancel).ConfigureAwait(false)) {
                    response.EnsureSuccessStatusCode();
                    return Data.Json().Deserialize<Dictionary<string,object>>(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
            }
        }
        internal async Task<long[]> Stats(CancellationToken cancel) {
            var map=await ApiJson("/connections",cancel).ConfigureAwait(false);
            return new[]{Convert.ToInt64(map["uploadTotal"]),Convert.ToInt64(map["downloadTotal"])};
        }

        internal async Task ApplyRules(IList<string> apps,IList<string> domains,CancellationToken cancel) {
            var markers=rules.Write(apps,domains);
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                foreach(string marker in markers) {
                    while(true) {
                        var result=await ApiJson("/dns/query?type=A&name="+marker,deadline.Token).ConfigureAwait(false);
                        if(Convert.ToInt32(result["Status"])==0)break;
                        await Task.Delay(70,deadline.Token).ConfigureAwait(false);
                    }
                }
            }
            using(var client=Http.Client(0,3)) {
                client.DefaultRequestHeaders.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",token);
                using(var response=await client.DeleteAsync("http://127.0.0.1:"+api+"/connections",cancel).ConfigureAwait(false))response.EnsureSuccessStatusCode();
            }
            if(IsTunnel)TunnelHost.FlushDns();
        }
    }
}
