using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LumenVPN {
    internal static partial class Profiles {
        private static IEnumerable<Profile> ReadJson(string input,string feed) {
            var value=Data.Json().DeserializeObject(input);
            var list=value as IList;
            var configs=list!=null?list.Cast<object>():new[]{value};
            foreach(var item in configs) {
                var config=item as Dictionary<string,object>;
                if(config==null)throw Invalid();
                object entries;
                if(!config.TryGetValue("outbounds",out entries)) {yield return Create(config,feed);continue;}
                var outbounds=entries as IList;
                if(outbounds==null)throw Invalid();
                foreach(var entry in outbounds) {
                    var map=entry as Dictionary<string,object>;
                    if(map==null)throw Invalid();
                    if(map.ContainsKey("protocol")) {
                        if(new[]{"freedom","blackhole","dns"}.Contains(Get(map,"protocol")))continue;
                        yield return ReadXrayVless(map,Get(config,"remarks"),feed);
                    } else if(!new[]{"direct","block","dns","selector","urltest"}.Contains(Get(map,"type")))yield return Create(map,feed);
                }
            }
        }

        private static Dictionary<string,object> OnlyObject(Dictionary<string,object> map,string field) {
            object value;
            var items=map.TryGetValue(field,out value)?value as IList:null;
            if(items==null || items.Count!=1 || !(items[0] is Dictionary<string,object>))throw Invalid();
            return (Dictionary<string,object>)items[0];
        }

        private static Profile ReadXrayVless(Dictionary<string,object> map,string label,string feed) {
            Check(map,"protocol tag settings streamSettings");
            if(Get(map,"protocol")!="vless")throw Invalid();
            var settings=Child(map,"settings","vnext");
            if(settings==null)throw Invalid();
            var peer=OnlyObject(settings,"vnext");Check(peer,"address port users");
            var user=OnlyObject(peer,"users");Check(user,"id encryption flow level");
            var stream=Child(map,"streamSettings","network security realitySettings tcpSettings rawSettings");
            if(stream==null || !new[]{"tcp","raw"}.Contains(Get(stream,"network","tcp")) || (stream.ContainsKey("tcpSettings") && stream.ContainsKey("rawSettings")))throw Invalid();
            var tcp=Child(stream,stream.ContainsKey("rawSettings")?"rawSettings":"tcpSettings","header");
            var header=tcp==null?null:Child(tcp,"header","type request response");
            var transport=header==null?"none":Get(header,"type","none");
            var mode=Get(stream,"security","none");
            var encryption=Get(user,"encryption","none");
            var flow=Get(user,"flow");
            var host=Get(peer,"address");int port;Guid uuid;
            if(Uri.CheckHostName(host)==UriHostNameType.Unknown || !Int32.TryParse(Get(peer,"port"),out port) || port<1 || port>65535 || !Guid.TryParse(Get(user,"id"),out uuid))throw Invalid();
            string name=Clean(label);if(name.Length==0)name=Clean(Get(map,"tag"));
            var outbound=Data.Obj("type","vless","tag",name,"server",host,"server_port",port,"uuid",uuid.ToString());
            if(flow.Length>0)outbound["flow"]=flow;
            if(mode=="reality" && transport=="none" && encryption=="none" && (header==null || header.Count==1)) {
                var reality=Child(stream,"realitySettings","fingerprint password publicKey serverName shortId spiderX");
                if(reality==null || Get(reality,"spiderX").Trim('/').Length!=0)throw Invalid();
                string key=Get(reality,"publicKey",Get(reality,"password"));
                if(DecodeKey(key)!=32 || (reality.ContainsKey("publicKey") && reality.ContainsKey("password") && Get(reality,"password")!=key))throw Invalid();
                Tls(outbound,Data.Obj("sni",Get(reality,"serverName"),"fp",Get(reality,"fingerprint","chrome"),"pbk",key,"sid",Get(reality,"shortId")),"reality");
                return Create(outbound,feed);
            }
            if(mode!="none" || stream.ContainsKey("realitySettings") || flow.Length!=0 || !Regex.IsMatch(encryption,@"\Amlkem768x25519plus\.(native|xorpub|random)\.(0rtt|1rtt)\.[A-Za-z0-9_-]+\z") || encryption.Length>1800)throw Invalid();
            int kemSize=DecodeKey(encryption.Split('.').Last());
            if(kemSize!=32 && kemSize!=1184)throw Invalid();
            if(transport=="http") {
                var request=Child(header,"request","version method path headers");
                var response=Child(header,"response","version status reason headers");
                if(request!=null)Child(request,"headers","Host User-Agent Accept Accept-Encoding Connection Pragma Cache-Control");
                if(response!=null)Child(response,"headers","Content-Type Transfer-Encoding Connection Pragma Cache-Control");
            } else if(transport!="none" || (header!=null && header.Count!=1))throw Invalid();
            var streamCopy=Data.Obj("network","raw","security","none");
            if(tcp!=null)streamCopy["rawSettings"]=tcp;
            var xray=Data.Obj("protocol","vless","tag","remote","settings",Data.Obj("vnext",new[]{Data.Obj("address",host,"port",port,"users",new[]{Data.Obj("id",uuid.ToString(),"encryption",encryption)})}),"streamSettings",streamCopy);
            var profile=Create(outbound,feed);
            profile.XrayOutbound=xray;
            profile.Id=Data.Hash(Encoding.UTF8.GetBytes(Data.Json().Serialize(Sorted(xray))));
            return profile;
        }

        private static int DecodeKey(string key) {
            var normalized=key.Replace('-','+').Replace('_','/');
            return Convert.FromBase64String(normalized.PadRight((normalized.Length+3)/4*4,'=')).Length;
        }
    }
}
