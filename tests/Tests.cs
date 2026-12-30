using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LumenVPN {
    internal static class Tests {
        private static int count;
        private const string Uuid="18450bbc-701c-4c35-a32b-73465f0f5bd9";
        private static void Check(bool result,string name) {if(!result)throw new Exception(name);Console.WriteLine("PASS "+name);count++;}
        private static bool Rejected(string data) {try {Profiles.Parse(data);return false;} catch(FormatException){return true;}}
        public static int Main(string[] args) {
            try {
                var link="vless://"+Uuid+"@example.com:443?security=tls&sni=example.com&type=ws&path=%2Fproxy#Example";
                var parsed=Profiles.Parse(link,"feed");Check(parsed.Count==1 && parsed[0].Label=="Example" && parsed[0].Outbound.ContainsKey("transport"),"VLESS WebSocket TLS import");
                string publicKey=Convert.ToBase64String(Enumerable.Repeat((byte)64,32).ToArray()).TrimEnd('=');
                var config="{\"remarks\":\"Xray test\",\"inbounds\":[{\"listen\":\"0.0.0.0\",\"port\":8080}],\"outbounds\":[{\"protocol\":\"vless\",\"settings\":{\"vnext\":[{\"address\":\"example.com\",\"port\":443,\"users\":[{\"id\":\""+Uuid+"\",\"encryption\":\"none\"}]}]},\"streamSettings\":{\"network\":\"tcp\",\"security\":\"reality\",\"realitySettings\":{\"serverName\":\"example.com\",\"publicKey\":\""+publicKey+"\"},\"tcpSettings\":{\"header\":{\"type\":\"none\"}}}},{\"protocol\":\"freedom\"}]}";
                var xrayReality=Profiles.Parse("["+config+"]","feed").Single();
                Check(xrayReality.Label=="Xray test" && xrayReality.XrayOutbound==null && xrayReality.Outbound.ContainsKey("tls") && !xrayReality.Outbound.ContainsKey("inbounds"),"Xray arrays preserve profile labels and import only the compatible REALITY outbound");
                var postQuantum=config.Replace("\"encryption\":\"none\"","\"encryption\":\"mlkem768x25519plus.native.0rtt."+publicKey+"\"")
                    .Replace("\"security\":\"reality\",\"realitySettings\":{\"serverName\":\"example.com\",\"publicKey\":\""+publicKey+"\"},", "\"security\":\"none\",");
                Check(Profiles.Parse("["+postQuantum+"]").Single().XrayOutbound!=null && Rejected(postQuantum.Replace(".0rtt."+publicKey,".0rtt.X")) && Rejected(config.Replace("\"network\":\"tcp\"","\"network\":\"unknown\"")),"Xray-only VLESS encryption routes to Xray and rejects malformed keys and unsupported transports");
                var blankHeader=link.Replace("#Example","&headerType=#Example");
                var wrapped=Convert.ToBase64String(Encoding.UTF8.GetBytes(blankHeader+"\n"+link.Replace("#Example","&headerType=none#Example")),Base64FormattingOptions.InsertLineBreaks);
                var compatible=Profiles.Parse(wrapped);
                Check(compatible.Count==1 && compatible[0].Id==parsed[0].Id && Rejected(link.Replace("#Example","&headerType=http#Example")),"Wrapped base64 subscription accepts empty VLESS headerType equivalent to none");
                var pin=String.Concat(Enumerable.Repeat("AB",32));
                var otherPin=new string('0',64);
                var trojan="trojan://synthetic@example.test:443?security=tls&type=ws&path=%2Fprobe";
                var encoded=Convert.ToBase64String(Encoding.UTF8.GetBytes(trojan+"&pinSHA256="+pin+"&pcs="+pin.ToLowerInvariant()+"#Pinned"));
                var pinned=Profiles.Parse(encoded).Single();
                var tls=(Dictionary<string,object>)pinned.Outbound["tls"];
                var expected=Convert.ToBase64String(Enumerable.Repeat((byte)0xab,32).ToArray());
                Check(((string[])tls["certificate_sha256"]).SequenceEqual(new[]{expected}) && pinned.Id==Profiles.Parse(trojan+"&pcs="+pin).Single().Id && pinned.Id==Profiles.Parse(trojan+"&pinSHA256="+pin).Single().Id,"Base64 Trojan with both pin aliases retains the whole-certificate SHA-256");
                Check(Rejected(trojan+"&pcs=bad") && Rejected(trojan+"&pcs="+pin+"&pinSHA256="+otherPin) && Rejected(trojan.Replace("security=tls","security=none")+"&pcs="+pin) && Rejected(trojan+"&pcs="+pin+"&allowInsecure=1"),"Reject invalid, conflicting, or insecure certificate pins");
                var vmess=Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"v\":\"2\",\"ps\":\"Example\",\"add\":\"example.com\",\"port\":\"443\",\"id\":\""+Uuid+"\",\"net\":\"tcp\",\"tls\":\"tls\"}"));
                var all=link+"\nvmess://"+vmess+"\ntrojan://secret@example.com:443\nss://aes-128-gcm:secret@example.com:443\nhy2://secret@example.com:443\ntuic://"+Uuid+":secret@example.com:443";
                Check(Profiles.Parse(all).Count==6,"URI parser for six protocol families");
                Check(Rejected("vless://bad@example.com:443") && Rejected(link+"\nunsupported://example.com") && Rejected("trojan://secret@example.com:443?allowInsecure=1"),"Reject malformed, mixed unsupported and insecure TLS input");
                Check(Rejected("{\"type\":\"trojan\",\"server\":\"example.com\",\"server_port\":443,\"password\":\"secret\",\"tls\":{\"enabled\":true,\"certificate_path\":\"local.pem\"}}"),"Reject config referencing a local file");
                var next=Profiles.Parse(Convert.ToBase64String(Encoding.UTF8.GetBytes(link+"\n"+link.Replace("#Example","#New"))),"feed");
                parsed[0].Alias="Office";parsed[0].Star=true;
                var merged=Profiles.Merge(parsed,next,"feed");
                Check(merged.Count==1 && merged[0].Label=="Office" && merged[0].Star,"Base64 feed dedupe and metadata preservation");
                var model=new Model {Profiles=merged,Port=23123};var json=Data.Json().Serialize(model);
                var cipher=System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(json),null,System.Security.Cryptography.DataProtectionScope.CurrentUser);
                var clear=System.Security.Cryptography.ProtectedData.Unprotect(cipher,null,System.Security.Cryptography.DataProtectionScope.CurrentUser);
                var decoded=Data.Json().Deserialize<Model>(Encoding.UTF8.GetString(clear));
                Check(decoded.Port==23123 && decoded.Profiles[0].Key==merged[0].Key,"Settings and profile DPAPI round-trip");
                model.Theme="Dark";model.Matte=true;model.AccentRgb=0x8057CA;
                var appearance=Data.Json().Deserialize<Model>(Data.Json().Serialize(model));
                var legacy=Data.Json().Deserialize<Model>("{\"Port\":23123}");
                Check(appearance.Theme=="Dark" && appearance.Matte && appearance.AccentRgb==0x8057CA && legacy.Theme=="Light","Appearance preferences round trip with defaults for existing vaults");
                model.BypassEnabled=true;model.BypassApps.Add(@"C:\Tools\My Browser.exe");model.BypassDomains.Add("example.com");
                model.KillSwitch=true;
                var routing=Data.Json().Deserialize<Model>(Data.Json().Serialize(model));
                Check(!legacy.BypassEnabled && legacy.BypassApps.Count==0 && legacy.BypassDomains.Count==0 && routing.BypassEnabled && routing.BypassApps.SequenceEqual(model.BypassApps) && routing.BypassDomains.SequenceEqual(model.BypassDomains),"Bypass preferences round trip with defaults for existing vaults");
                Check(!legacy.KillSwitch && routing.KillSwitch,"Kill Switch preference round trips with false default for existing vaults");
                uint v4Addr,v4Mask;KillSwitchRules.ParseIpv4Cidr("192.168.1.42/16",out v4Addr,out v4Mask);
                byte[] v6Addr;byte v6Prefix;KillSwitchRules.ParseIpv6Cidr("fe80::1/10",out v6Addr,out v6Prefix);
                Check(v4Addr==0xC0A80000u && v4Mask==0xFFFF0000u && v6Addr.Length==16 && v6Addr[0]==0xFE && v6Addr[1]==0x80 && v6Prefix==10,"Kill Switch CIDR parsing matches WFP host/network byte order");
                var ksPlan=new KillSwitchPlan(true,42,new[]{@"C:\App\sing-box.exe"},new[]{@"C:\Tools\App.exe",@"c:\tools\app.exe"});
                var ksProxyPlan=new KillSwitchPlan(false,99,new[]{@"C:\App\sing-box.exe"},null);
                Check(ksPlan.Tunnel && ksPlan.TunnelLuid==42 && ksPlan.AllowedApps.Count==2 && !ksProxyPlan.Tunnel && ksProxyPlan.TunnelLuid==0,"Kill Switch plan deduplicates apps and scopes tunnel LUID to TUN mode");
                Check(KillSwitchRules.WeightPermitCritical>KillSwitchRules.WeightBlockDns && KillSwitchRules.WeightBlockDns>KillSwitchRules.WeightPermitLan && KillSwitchRules.WeightPermitLan>KillSwitchRules.WeightBlockAll,"Kill Switch rule weights enforce DNS block above LAN permit and catch-all block lowest");
                Check(System.Runtime.InteropServices.Marshal.SizeOf(typeof(WfpNative.DisplayData))==16 &&
                    System.Runtime.InteropServices.Marshal.SizeOf(typeof(WfpNative.ByteBlob))==16 &&
                    System.Runtime.InteropServices.Marshal.SizeOf(typeof(WfpNative.Value))==16 &&
                    System.Runtime.InteropServices.Marshal.SizeOf(typeof(WfpNative.FilterCondition))==40 &&
                    System.Runtime.InteropServices.Marshal.SizeOf(typeof(WfpNative.Action))==20 &&
                    System.Runtime.InteropServices.Marshal.SizeOf(typeof(WfpNative.Session))==72 &&
                    System.Runtime.InteropServices.Marshal.SizeOf(typeof(WfpNative.SubLayer))==72 &&
                    System.Runtime.InteropServices.Marshal.SizeOf(typeof(WfpNative.Filter))==200,"WFP x64 native struct sizes match Windows SDK layout");
                var ranked=Profiles.Parse("trojan://token@example.com:440#Untested\ntrojan://token@example.com:441#Failed\ntrojan://token@example.com:442#Slow\ntrojan://token@example.com:443#Fast");
                var delays=new Dictionary<string,long>{{ranked[1].Key,Latency.Failed},{ranked[2].Key,150},{ranked[3].Key,45}};
                Check(Latency.Order(ranked,delays).Select(profile=>profile.Label).SequenceEqual(new[]{"Fast","Slow","Failed","Untested"}),"Latency sorts successful routes fastest first, failures and untested last");
                var before=Proxy.Read();var applied=new ProxyState {Flags=3,Server="127.0.0.1:23123"};var journal=new ProxyJournal {Before=before,Applied=applied};
                Check(Proxy.RestoreNeeded(journal,applied) && !Proxy.RestoreNeeded(journal,new ProxyState {Flags=3,Server="other:80"}),"Read live WinINet and verify restore ownership logic; no settings changed");
                if(args.Length!=2)throw new Exception("Pass the pinned sing-box executable and local test certificate PFX paths.");
                using(var cert=new X509Certificate2(args[1],"lumen-local-test",X509KeyStorageFlags.UserKeySet)) Integration(Path.GetFullPath(args[0]),cert).GetAwaiter().GetResult();
                Console.WriteLine("PASS total: "+count);return 0;
            } catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        private static async Task Integration(string binary,X509Certificate2 cert) {
            Core.Verify(binary);
            int origin=Core.FreePort(), serverPort=Core.FreePort(), local=Core.FreePort();
            if(origin==serverPort || origin==local || serverPort==local)throw new Exception("Retry: ephemeral port overlap.");
            var secret=Guid.NewGuid().ToString("N");
            var config=Data.Json().Serialize(Data.Obj("log",Data.Obj("disabled",true),"inbounds",new[]{Data.Obj("type","shadowsocks","tag","fixture","listen","127.0.0.1","listen_port",serverPort,"method","aes-128-gcm","password",secret)},"outbounds",new[]{Data.Obj("type","direct","tag","target")},"route",Data.Obj("rules",new[]{
                Data.Obj("domain",new[]{"lumen-test.invalid"},"action","route","outbound","target","override_address","127.0.0.1","override_port",origin),
                Data.Obj("inbound","fixture","action","reject")
            })));
            using(var server=new Process { StartInfo=new ProcessStartInfo(binary,"run -c stdin"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true} })
            using(var listener=new HttpListener()) using(var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(35))) {
                listener.Prefixes.Add("http://127.0.0.1:"+origin+"/");
                listener.Prefixes.Add("http://localhost:"+origin+"/");listener.Start();
                var reply=Task.Run(async ()=>{
                    var response=await listener.GetContextAsync();response.Response.StatusCode=204;response.Response.Close();
                    var request=await listener.GetContextAsync();
                    var data=Data.Read(request.Request.InputStream,8192);var bytes=Encoding.ASCII.GetBytes("loopback-response");
                    request.Response.ContentLength64=bytes.Length;request.Response.OutputStream.Write(bytes,0,bytes.Length);request.Response.Close();
                    return data.Length;
                });
                server.Start();
                using(var job=new Job(server)) {
                    server.StandardInput.Write(config);server.StandardInput.Close();
                    var profile=Profiles.Parse("ss://aes-128-gcm:"+secret+"@127.0.0.1:"+serverPort+"#Local-only")[0];
                    int pid;
                    using(var client=await Core.Start(binary,profile,local,deadline.Token)) {
                        pid=client.ProcessId;
                        var elapsed=await client.Probe(new Uri("http://lumen-test.invalid/"),deadline.Token);
                        using(var http=Http.Client(local,7)) using(var content=new System.Net.Http.StringContent(new String('x',4096))) using(var result=await http.PostAsync("http://lumen-test.invalid/",content,deadline.Token))
                            Check(result.IsSuccessStatusCode && await result.Content.ReadAsStringAsync()=="loopback-response" && await reply==4096,"HTTP payload relayed both ways through Shadowsocks");
                        await Task.Delay(250);
                        var totals=await client.Stats(deadline.Token);
                        Check(elapsed>=0 && totals[0]>0 && totals[1]>0,"Real local Shadowsocks path, 204 response and traffic counters");
                        using(var child=Process.GetProcessById(pid)){child.Kill();child.WaitForExit(5000);}
                        Check(!client.Alive,"Unexpected child termination is observable");
                    }
                    using(var client=await Core.Start(binary,profile,local,deadline.Token))pid=client.ProcessId;
                    bool stopped;
                    try {using(var child=Process.GetProcessById(pid))stopped=child.HasExited;} catch(ArgumentException){stopped=true;}
                    Check(stopped,"Session closes the core and can restart on the same local port");
                    var host=new Uri("http://localhost:"+origin+"/");
                    foreach(var bypassApp in new[]{false,true}) {
                        var direct=Task.Run(async ()=>{
                            var request=await listener.GetContextAsync();request.Response.StatusCode=204;request.Response.Close();
                        });
                        var apps=bypassApp?new[]{Process.GetCurrentProcess().MainModule.FileName.ToLowerInvariant()}:null;
                        var domains=bypassApp?null:new[]{"localhost","lumen-test.invalid"};
                        using(var client=await Core.Start(binary,profile,local,deadline.Token,apps,domains))
                        using(var http=Http.Client(local,7)) {
                            var target=bypassApp?new Uri("http://127.0.0.1:"+origin+"/"):host;
                            using(var response=await http.GetAsync(target,deadline.Token))
                                Check(response.StatusCode==HttpStatusCode.NoContent && await Task.WhenAny(direct,Task.Delay(1000))==direct,"Bypass connects directly by "+(bypassApp?"Windows application path":"service domain"));
                            var health=Task.Run(async ()=>{
                                var request=await listener.GetContextAsync();request.Response.StatusCode=204;request.Response.Close();
                            });
                            Check(await client.Probe(new Uri("http://lumen-test.invalid/"),deadline.Token)>=0 && await Task.WhenAny(health,Task.Delay(1000))==health,"Health check still uses Shadowsocks with "+(bypassApp?"app":"domain")+" bypass enabled");
                        }
                    }
                    using(var client=await Core.Start(binary,profile,local,deadline.Token,liveRouting:true)) {
                        int sameProcess=client.ProcessId;
                        var currentApp=Process.GetCurrentProcess().MainModule.FileName;
                        await client.ApplyRules(new[]{currentApp},null,deadline.Token);
                        var direct=Task.Run(async ()=>{
                            var request=await listener.GetContextAsync();request.Response.StatusCode=204;request.Response.Close();
                        });
                        using(var http=Http.Client(local,4))using(var replyDirect=await http.GetAsync(new Uri("http://127.0.0.1:"+origin+"/"),deadline.Token))
                            Check(replyDirect.StatusCode==HttpStatusCode.NoContent && await Task.WhenAny(direct,Task.Delay(1000))==direct,"Live app bypass changes routing without replacing the core process");
                        await client.ApplyRules(null,null,deadline.Token);
                        var restored=Task.Run(async ()=>{
                            var request=await listener.GetContextAsync();request.Response.StatusCode=204;request.Response.Close();
                        });
                        using(var http=Http.Client(local,4))using(var replyUpstream=await http.GetAsync(new Uri("http://lumen-test.invalid/"),deadline.Token))
                            Check(replyUpstream.StatusCode==HttpStatusCode.NoContent && client.ProcessId==sameProcess && await Task.WhenAny(restored,Task.Delay(1000))==restored,"Live disabling restores upstream on the same core process");
                        await client.ResetConnections(deadline.Token);
                        var afterReset=Task.Run(async ()=>{
                            var request=await listener.GetContextAsync();request.Response.StatusCode=204;request.Response.Close();
                        });
                        Check(await client.Probe(new Uri("http://lumen-test.invalid/"),deadline.Token)>=0 && client.ProcessId==sameProcess && await Task.WhenAny(afterReset,Task.Delay(1000))==afterReset,"ResetConnections clears sockets and keeps core alive for recovery");
                    }
                    var bad=Profiles.Parse("ss://aes-128-gcm:"+secret+"@127.0.0.1:"+Core.FreePort()+"#Unreachable")[0];
                    var fixture=Task.Run(async ()=>{
                        var response=await listener.GetContextAsync();response.Response.StatusCode=204;response.Response.Close();
                    });
                    var results=new ConcurrentDictionary<string,long>();
                    await Latency.Measure(binary,new[]{bad,profile},new Uri("http://lumen-test.invalid/"),(item,delay)=>results.TryAdd(item.Key,delay),deadline.Token);
                    Check(results.Count==2 && results[profile.Key]>=0 && results[bad.Key]<0 && fixture.IsCompleted,"Batch probes a real proxy and records an unreachable route separately");
                    using(var canceled=new CancellationTokenSource()) {
                        canceled.Cancel();bool observed=false;
                        try {await Latency.Measure(binary,new[]{profile},new Uri("http://lumen-test.invalid/"),(item,delay)=>{throw new Exception("Unexpected cancellation result");},canceled.Token);}
                        catch(OperationCanceledException){observed=true;}
                        Check(observed,"Batch cancellation does not publish a false latency");
                    }
                }
            }
            await FeedTest(cert);
        }
        private static async Task FeedTest(X509Certificate2 certificate) {
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            var old=ServicePointManager.ServerCertificateValidationCallback;
            ServicePointManager.ServerCertificateValidationCallback=(sender,cert,chain,errors)=>cert!=null && cert.GetCertHashString()==certificate.Thumbprint;
            var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
            try {
                var fixture=Task.Run(async ()=>{
                    foreach(var response in new[]{"trojan://first@example.com:443#Original", "trojan://first@example.com:443#Renamed\nss://aes-128-gcm:second@example.com:443", "not a supported profile"}) {
                        using(var socket=await listener.AcceptTcpClientAsync()) using(var ssl=new SslStream(socket.GetStream())) {
                            socket.ReceiveTimeout=10000;socket.SendTimeout=10000;
                            ssl.AuthenticateAsServer(certificate,false,SslProtocols.Tls12,false);
                            var reader=new StreamReader(ssl,Encoding.ASCII);string line;
                            do {line=reader.ReadLine();} while(!String.IsNullOrEmpty(line));
                            var bytes=Encoding.UTF8.GetBytes(response);
                            var head=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: "+bytes.Length+"\r\nConnection: close\r\n\r\n");
                            ssl.Write(head);ssl.Write(bytes);ssl.Flush();
                        }
                    }
                });
                using(var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(25))) {
                    var feed=new Feed {Id="tls-fixture",Name="Local TLS",Url="https://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/feed"};
                    var download=Http.Feed(feed,cancel.Token,0);
                    if(await Task.WhenAny(download,fixture)==fixture)await fixture;
                    var initial=await download;initial[0].Star=true;initial[0].Alias="Persistent";
                    var updated=Profiles.Merge(initial,await Http.Feed(feed,cancel.Token,0),feed.Id);
                    Check(updated.Count==2 && updated[0].Star && updated[0].Label=="Persistent","HTTPS subscription download and refresh preserve local metadata");
                    bool invalid=false;
                    try {await Http.Feed(feed,cancel.Token,0);} catch(FormatException){invalid=true;}
                    Check(invalid && updated.Count==2,"Invalid HTTPS refresh cannot replace previously parsed profiles");
                }
                await fixture;
                await FeedDeviceTest(listener,certificate);
            } finally {listener.Stop();ServicePointManager.ServerCertificateValidationCallback=old;}
        }

        private static async Task FeedDeviceTest(TcpListener listener,X509Certificate2 certificate) {
            var received=new List<string>();
            var fixture=Task.Run(async ()=>{
                for(int index=0;index<4;index++) {
                    using(var socket=await listener.AcceptTcpClientAsync())using(var ssl=new SslStream(socket.GetStream())) {
                        socket.ReceiveTimeout=6000;socket.SendTimeout=6000;
                        ssl.AuthenticateAsServer(certificate,false,SslProtocols.Tls12,false);
                        var reader=new StreamReader(ssl,Encoding.ASCII);string line,id=null;
                        do {line=reader.ReadLine();if(line!=null && line.StartsWith("x-hwid:",StringComparison.OrdinalIgnoreCase))id=line.Substring(7).Trim();} while(!String.IsNullOrEmpty(line));
                        received.Add(id);
                        var status=id==null?"403 Forbidden":"200 OK";
                        var content=id==null?"{\"detail\":\"HWID header required\"}":"ss://aes-128-gcm:sample@example.com:443#Device-test";
                        var bytes=Encoding.UTF8.GetBytes(content);
                        ssl.Write(Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nContent-Type: application/json\r\nContent-Length: "+bytes.Length+"\r\nConnection: close\r\n\r\n"));
                        ssl.Write(bytes);ssl.Flush();
                    }
                }
            });
            var address="https://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port;
            using(var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(18))) {
                var first=await Http.Feed(new Feed {Id="device-test",Url=address+"/first"},cancel.Token,0);
                var second=await Http.Feed(new Feed {Id="device-test",Url=address+"/second"},cancel.Token,0);
                await fixture;
                Guid id;
                Check(first.Count==1 && second.Count==1 && received[0]==null && received[2]==null && Guid.TryParse(received[1],out id) && received[1]==received[3] && received[1]!=Http.FeedDeviceId(new Uri("https://other.example/")),
                    "HWID challenges receive the same provider-scoped ID without sending an ID to ordinary subscriptions");
            }
        }
    }
}
