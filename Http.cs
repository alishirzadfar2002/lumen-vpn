using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LumenVPN {
    internal static class Http {
        private sealed class FeedStatus : Exception {
            internal readonly int Code;
            internal readonly string Reason;
            internal FeedStatus(HttpStatusCode code,string reason=null) {Code=(int)code;Reason=reason;}
        }
        private static readonly object deviceLock=new object();
        internal static string FeedDeviceId(Uri origin) {
            byte[] seed;
            lock(deviceLock) {
                var location=Path.Combine(Data.Root,"subscription-device.dat");
                if(File.Exists(location))seed=ProtectedData.Unprotect(File.ReadAllBytes(location),null,DataProtectionScope.CurrentUser);
                else {
                    seed=new byte[32];
                    using(var random=RandomNumberGenerator.Create())random.GetBytes(seed);
                    Data.Atomic(location,ProtectedData.Protect(seed,null,DataProtectionScope.CurrentUser));
                }
            }
            using(var hmac=new HMACSHA256(seed)) {
                var key=origin.GetComponents(UriComponents.SchemeAndServer,UriFormat.UriEscaped).ToLowerInvariant();
                var id=new byte[16];
                Buffer.BlockCopy(hmac.ComputeHash(Encoding.UTF8.GetBytes(key)),0,id,0,id.Length);
                return new Guid(id).ToString();
            }
        }
        private sealed class ExplicitProxy : IWebProxy {
            private readonly Uri address;
            internal ExplicitProxy(int port) {address=new Uri("http://127.0.0.1:"+port);}
            public ICredentials Credentials {get;set;}
            public Uri GetProxy(Uri destination) {return address;}
            public bool IsBypassed(Uri destination) {return false;}
        }
        internal static Uri Https(string input) {
            Uri uri;
            if (!Uri.TryCreate(input,UriKind.Absolute,out uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Host.Length == 0) throw new FormatException("Enter an HTTPS URL without user info or a fragment.");
            return uri;
        }
        internal static HttpClient Client(int port,int seconds,bool redirect=false) {
            var handler = new HttpClientHandler { UseCookies=false, AllowAutoRedirect=redirect, UseDefaultCredentials=false, UseProxy=port!=0, Proxy=port>0 ? new ExplicitProxy(port) : null };
            return new HttpClient(handler) { Timeout=TimeSpan.FromSeconds(seconds) };
        }
        internal static async Task<List<Profile>> Feed(Feed feed,CancellationToken token,int port) {
            using (var client=Client(port,20)) using (var cancel=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                cancel.CancelAfter(TimeSpan.FromSeconds(20));
                var url=Https(feed.Url);
                client.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/plain;q=0.9, */*;q=0.1");
                for(int attempt=0;attempt<2;attempt++) {
                    using(var request=new HttpRequestMessage(HttpMethod.Get,url)) {
                        request.Headers.UserAgent.ParseAdd("LumenVPN/"+Program.Version);
                        if(attempt==1) {
                            request.Headers.Add("x-hwid",FeedDeviceId(url));
                            request.Headers.Add("x-device-os","Windows");
                            request.Headers.Add("x-ver-os",Environment.OSVersion.Version.ToString());
                        }
                        using(var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancel.Token).ConfigureAwait(false)) {
                            if(response.Headers.Contains("x-hwid-max-devices-reached"))
                                throw new FeedStatus(response.StatusCode,"This subscription has reached its device limit. Manage devices with your provider, then refresh it.");
                            if(response.Headers.Contains("x-hwid-not-supported")) {
                                if(attempt==0)continue;
                                throw new FeedStatus(response.StatusCode,"The provider did not accept the Lumen VPN device ID.");
                            }
                            if(!response.IsSuccessStatusCode) {
                                string detail=null;
                                if(response.StatusCode==HttpStatusCode.Forbidden)detail=await ReadFeedDenial(response,cancel.Token).ConfigureAwait(false);
                                if(attempt==0 && String.Equals(detail,"HWID header required",StringComparison.OrdinalIgnoreCase))continue;
                                if(detail!=null && detail.IndexOf("device limit",StringComparison.OrdinalIgnoreCase)>=0)
                                    throw new FeedStatus(response.StatusCode,"This subscription has reached its device limit. Manage devices with your provider, then refresh it.");
                                if(attempt==1)throw new FeedStatus(response.StatusCode,"The provider did not accept the Lumen VPN device ID.");
                                throw new FeedStatus(response.StatusCode);
                            }
                            using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using(cancel.Token.Register(stream.Dispose)) {
                                try {return Profiles.Parse(Data.Text(stream),feed.Id);}
                                catch(Exception) {cancel.Token.ThrowIfCancellationRequested();throw;}
                            }
                        }
                    }
                }
                throw new FormatException();
            }
        }
        private static async Task<string> ReadFeedDenial(HttpResponseMessage response,CancellationToken cancel) {
            var type=response.Content.Headers.ContentType;
            if(type==null || !type.MediaType.Equals("application/json",StringComparison.OrdinalIgnoreCase))return null;
            using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using(cancel.Register(stream.Dispose)) {
                try {
                    var denial=Data.Json().Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(Data.Read(stream,4096)));
                    return denial==null?null:Profiles.Get(denial,"detail");
                } catch(ArgumentException) {return null;} catch(InvalidOperationException) {return null;}
                catch(IOException) {cancel.ThrowIfCancellationRequested();return null;}
            }
        }
        internal static string FeedError(Exception error) {
            var status=error as FeedStatus;
            if(status!=null)return (status.Reason??("Subscription server returned HTTP "+status.Code+"."))+" Saved configs were kept.";
            if(error is FormatException || error is System.Text.DecoderFallbackException)return "Downloaded, but the response did not contain supported configs.";
            if(error is InvalidDataException)return "The subscription exceeded the supported size limit.";
            if(error is OperationCanceledException)return "Subscription download timed out. Please try again.";
            if(error is HttpRequestException || error is IOException)return "Could not reach the subscription over HTTPS. Check the network or active proxy.";
            return "Could not refresh the subscription. Saved configs were kept.";
        }
    }
}
