using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace LumenVPN {
    public sealed class Profile {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Alias { get; set; }
        public string Feed { get; set; }
        public bool Star { get; set; }
        public Dictionary<string, object> Outbound { get; set; }
        public Dictionary<string, object> XrayOutbound { get; set; }
        public string Key { get { return (Feed ?? "") + ":" + Id; } }
        public string Label { get { return String.IsNullOrWhiteSpace(Alias) ? Name : Alias; } }
    }
    public sealed class Feed {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Url { get; set; }
        public string Updated { get; set; }
    }
    public sealed class Model {
        public List<Profile> Profiles { get; set; }
        public List<Feed> Feeds { get; set; }
        public string Selected { get; set; }
        public string Probe { get; set; }
        public int Port { get; set; }
        public bool Tray { get; set; }
        public bool Reconnect { get; set; }
        public int UpdateHours { get; set; }
        public string Theme { get; set; }
        public bool Matte { get; set; }
        public int AccentRgb { get; set; }
        public bool BypassEnabled { get; set; }
        public bool Tunnel {get;set;}
        public bool KillSwitch {get;set;}
        public List<string> BypassApps { get; set; }
        public List<string> BypassDomains { get; set; }
        public Model() {
            Profiles = new List<Profile>(); Feeds = new List<Feed>();
            BypassApps = new List<string>(); BypassDomains = new List<string>();
            Probe = Core.DefaultProbe; Port = 17829; UpdateHours = 24; Reconnect = true;
            Theme="Light";AccentRgb=0x2979C9;
        }
    }
    internal static class Data {
        internal const int Limit = 2097152;
        internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LumenVPN");
        internal static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = 16000000, RecursionLimit = 24 }; }
        internal static Dictionary<string, object> Obj(params object[] items) {
            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int index = 0; index < items.Length; index += 2) map.Add((string)items[index], items[index+1]);
            return map;
        }
        internal static Model Load() {
            var path = Path.Combine(Root, "vault.dat");
            return !File.Exists(path) ? new Model() : Json().Deserialize<Model>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser)));
        }
        internal static void Save(Model model) {
            Atomic(Path.Combine(Root, "vault.dat"), ProtectedData.Protect(Encoding.UTF8.GetBytes(Json().Serialize(model)), null, DataProtectionScope.CurrentUser));
        }
        internal static void Atomic(string path, byte[] bytes) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var file = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None)) { file.Write(bytes, 0, bytes.Length); file.Flush(true); }
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null); else File.Move(path + ".tmp", path);
        }
        internal static string Hash(byte[] bytes) {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
        internal static byte[] Read(Stream input, int limit) {
            using (var output = new MemoryStream()) {
                var buffer = new byte[32768]; int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0) {
                    if (output.Length + count > limit) throw new InvalidDataException("Input exceeds the size limit.");
                    output.Write(buffer, 0, count);
                }
                return output.ToArray();
            }
        }
        internal static string Text(Stream input) { return new UTF8Encoding(false, true).GetString(Read(input, Limit)); }
    }
    internal static partial class Profiles {
        private static readonly Dictionary<string, string> Fields = new Dictionary<string, string> {
            { "vless", "uuid flow packet_encoding transport tls" }, { "vmess", "uuid security alter_id packet_encoding transport tls" },
            { "trojan", "password transport tls" }, { "shadowsocks", "method password" },
            { "hysteria2", "password up_mbps down_mbps obfs tls" }, { "tuic", "uuid password congestion_control udp_relay_mode zero_rtt_handshake heartbeat tls" }
        };
        internal static string Get(Dictionary<string, object> map, string key, string otherwise = "") {
            object value; return map.TryGetValue(key, out value) && value != null ? Convert.ToString(value, CultureInfo.InvariantCulture) : otherwise;
        }
        private static FormatException Invalid() { return new FormatException("Invalid or unsupported configuration. The import was not applied."); }
        private static void Check(Dictionary<string, object> map, string keys) {
            if (map == null || map.Keys.Any(key => !keys.Split(' ').Contains(key))) throw Invalid();
        }
        private static Dictionary<string, object> Child(Dictionary<string, object> map, string key, string keys) {
            if (!map.ContainsKey(key)) return null;
            var nested = map[key] as Dictionary<string, object>; Check(nested, keys); return nested;
        }
        private static string Decode(string value) {
            value = new string(value.Where(character => !Char.IsWhiteSpace(character)).ToArray()).Replace('-', '+').Replace('_', '/').TrimEnd('=');
            return new UTF8Encoding(false, true).GetString(Convert.FromBase64String(value.PadRight((value.Length+3)/4*4, '=')));
        }
        private static object Sorted(object value) {
            var map = value as Dictionary<string, object>; var list = value as IList;
            if (map != null) { var result = new SortedDictionary<string, object>(StringComparer.Ordinal); foreach (var pair in map) result.Add(pair.Key, Sorted(pair.Value)); return result; }
            return list == null ? value : list.Cast<object>().Select(Sorted).ToArray();
        }
        internal static List<Profile> Parse(string input, string feed = null) {
            try {
                input = input.Trim().TrimStart('\uFEFF').Trim();
                if (input.Length == 0 || input.Length > Data.Limit) throw Invalid();
                if (!input.StartsWith("{") && !input.StartsWith("[") && !input.Contains("://")) input = Decode(input).Trim().TrimStart('\uFEFF').Trim();
                var candidates=input.StartsWith("{") || input.StartsWith("[")?ReadJson(input,feed):input.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                    .Select(line=>line.Trim()).Where(line=>line.Length>0 && !line.StartsWith("#")).Select(line=>Create(Link(line),feed));
                var result = candidates.Take(5001).ToList();
                if (result.Count < 1 || result.Count > 5000) throw Invalid();
                return result.GroupBy(profile => profile.Id).Select(group => group.First()).ToList();
            } catch (Exception error) {
                if (error is OutOfMemoryException) throw;
                throw Invalid();
            }
        }
        private static Profile Create(Dictionary<string, object> map, string feed) {
            string type = Get(map, "type"), fields, host = Get(map,"server"); int port; Guid uuid;
            if (!Fields.TryGetValue(type, out fields)) throw Invalid();
            Check(map, "type tag server server_port " + fields);
            if (Uri.CheckHostName(host) == UriHostNameType.Unknown || !Int32.TryParse(Get(map,"server_port"),out port) || port < 1 || port > 65535) throw Invalid();
            map["server_port"] = port;
            if (fields.Contains("uuid")) { if (!Guid.TryParse(Get(map,"uuid"),out uuid)) throw Invalid(); map["uuid"] = uuid.ToString(); }
            if (fields.Contains("password") && !(map.ContainsKey("password") && map["password"] is string && Get(map,"password").Length > 0)) throw Invalid();
            if (type == "shadowsocks" && Get(map,"method").Length == 0) throw Invalid();
            var tls = Child(map,"tls","enabled server_name insecure alpn utls reality min_version max_version certificate_sha256");
            if (tls != null) {
                if (tls.ContainsKey("insecure") && !Object.Equals(tls["insecure"],false)) throw Invalid();
                object rawPins;
                if(tls.TryGetValue("certificate_sha256",out rawPins)) {
                    var single=rawPins as string;
                    var list=rawPins as IList;
                    var pins=single!=null?new[]{single}:list==null?new string[0]:list.Cast<object>().Select(value=>value as string).ToArray();
                    if(!Object.Equals(tls.ContainsKey("enabled")?tls["enabled"]:null,true) || tls.ContainsKey("reality") || pins.Length==0 || pins.Length>16)throw Invalid();
                    tls["certificate_sha256"]=pins.Select(pin=>{
                        if(pin==null || pin.Length!=44)throw Invalid();
                        var bytes=Convert.FromBase64String(pin);
                        if(bytes.Length!=32)throw Invalid();
                        return Convert.ToBase64String(bytes);
                    }).Distinct().OrderBy(pin=>pin,StringComparer.Ordinal).ToArray();
                }
                Child(tls,"utls","enabled fingerprint"); Child(tls,"reality","enabled public_key short_id");
            }
            if (new[]{"trojan","tuic","hysteria2"}.Contains(type) && (tls == null || !tls.ContainsKey("enabled") || !Object.Equals(tls["enabled"],true))) throw Invalid();
            Child(map,"transport","type path headers service_name host method idle_timeout ping_timeout permit_without_stream");
            Child(map,"obfs","type password");
            var name = Clean(Get(map,"tag")); map.Remove("tag");
            return new Profile { Id = Data.Hash(Encoding.UTF8.GetBytes(Data.Json().Serialize(Sorted(map)))), Name = name.Length == 0 ? type.ToUpperInvariant() + " · " + host : name, Feed = feed, Outbound = map };
        }
        internal static string Clean(string text) { return new string((text ?? "").Where(ch => !Char.IsControl(ch) && Char.GetUnicodeCategory(ch) != UnicodeCategory.Format).Take(100).ToArray()).Trim(); }
        private static Dictionary<string, object> Link(string text) {
            int split = text.IndexOf("://",StringComparison.Ordinal);
            var type = text.Substring(0,split).ToLowerInvariant(); var body = text.Substring(split+3);
            if (type == "hy2") type = "hysteria2";
            if (type == "ss") type = "shadowsocks";
            if (!Fields.ContainsKey(type)) throw Invalid();
            if (type == "vmess") return Vmess(body);
            var tag = ""; int mark = body.IndexOf('#'); var query = Data.Obj();
            if (mark >= 0) { tag = Uri.UnescapeDataString(body.Substring(mark+1)); body = body.Substring(0,mark); }
            mark = body.IndexOf('?');
            if (mark >= 0) {
                foreach (var item in body.Substring(mark+1).Split('&').Where(part => part.Length > 0)) {
                    var pair = item.Split(new[]{'='},2); query.Add(Uri.UnescapeDataString(pair[0]),pair.Length == 2 ? Uri.UnescapeDataString(pair[1]) : "");
                }
                body = body.Substring(0,mark);
            }
            body = body.TrimEnd('/');
            if (type == "shadowsocks" && !body.Contains("@")) body = Decode(body);
            int at = body.LastIndexOf('@'); var endpoint = new Uri("lumen://" + body.Substring(at+1));
            if (at < 1 || endpoint.UserInfo.Length != 0 || endpoint.AbsolutePath != "/" && endpoint.AbsolutePath != "" || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0) throw Invalid();
            var user = Uri.UnescapeDataString(body.Substring(0,at));
            var map = Data.Obj("type",type,"tag",tag,"server",endpoint.IdnHost.Trim('[',']'),"server_port",endpoint.Port);
            if (type == "shadowsocks" || type == "tuic") {
                if (type == "shadowsocks" && !user.Contains(":")) user = Decode(user);
                var pair = user.Split(new[]{':'},2); if (pair.Length != 2) throw Invalid();
                map[type == "tuic" ? "uuid" : "method"] = pair[0]; map["password"] = pair[1];
            } else map[type == "vless" ? "uuid" : "password"] = user;
            if (type == "shadowsocks") { if (query.Count != 0) throw Invalid(); return map; }
            Check(query,"type security sni alpn fp pbk sid path host serviceName mode headerType flow encryption allowInsecure insecure obfs obfs-password congestion_control udp_relay_mode pinSHA256 pcs");
            var header = Get(query,"headerType");
            if (Get(query,"encryption","none") != "none" || (header != "" && header != "none") || Get(query,"allowInsecure","0") != "0" || Get(query,"insecure","0") != "0") throw Invalid();
            var transport = Get(query,"type","tcp");
            if (query.ContainsKey("mode") && (transport != "grpc" || Get(query,"mode") != "gun")) throw Invalid();
            Transport(map, transport,Get(query,"host"),Get(query,"path"),Get(query,"serviceName"));
            Tls(map,query,Get(query,"security",type == "vless" ? "none" : "tls"));
            foreach (var key in new[]{"flow","congestion_control","udp_relay_mode"}) if (query.ContainsKey(key)) map[key] = query[key];
            if (query.ContainsKey("obfs")) map["obfs"] = Data.Obj("type",query["obfs"],"password",Get(query,"obfs-password"));
            else if (query.ContainsKey("obfs-password")) throw Invalid();
            return map;
        }
        private static void Transport(Dictionary<string,object> map,string type,string host,string path,string service) {
            if (type == "tcp" && host == "" && path == "" && service == "") return;
            if (type == "ws" && service == "") {
                var transport = Data.Obj("type","ws","path",path.Length == 0 ? "/" : path);
                if (host.Length > 0) transport["headers"] = Data.Obj("Host",host);
                map["transport"] = transport;
            } else if (type == "grpc" && host == "" && path == "") map["transport"] = Data.Obj("type","grpc","service_name",service);
            else throw Invalid();
        }
        private static void Tls(Dictionary<string,object> map,Dictionary<string,object> query,string mode) {
            var shares=CertificatePins(Get(query,"pinSHA256"));var xray=CertificatePins(Get(query,"pcs"));
            var pins=xray.Length==0?shares:xray;
            if(pins.Length>0 && (mode!="tls" || (shares.Length>0 && xray.Length>0 && !shares.SequenceEqual(xray))))throw Invalid();
            if (mode == "" || mode == "none") { if (new[]{"sni","alpn","fp","pbk","sid"}.Any(key => Get(query,key) != "")) throw Invalid(); return; }
            if (mode != "tls" && mode != "reality") throw Invalid();
            var tls = Data.Obj("enabled",true);
            if (Get(query,"sni") != "") tls["server_name"] = query["sni"];
            if (Get(query,"alpn") != "") tls["alpn"] = Get(query,"alpn").Split(',');
            if (Get(query,"fp") != "") tls["utls"] = Data.Obj("enabled",true,"fingerprint",query["fp"]);
            if(pins.Length>0)tls["certificate_sha256"]=pins;
            if (mode == "reality" && Get(query,"pbk") != "") tls["reality"] = Data.Obj("enabled",true,"public_key",query["pbk"],"short_id",Get(query,"sid"));
            else if (mode == "reality" || Get(query,"pbk") != "" || Get(query,"sid") != "") throw Invalid();
            map["tls"] = tls;
        }
        private static string[] CertificatePins(string input) {
            if(input.Length==0)return new string[0];
            var values=input.Split(',');
            if(values.Length>16)throw Invalid();
            return values.Select(value=>{
                var fingerprint=value.Trim().Replace(":","");
                if(fingerprint.Length!=64 || !fingerprint.All(Uri.IsHexDigit))throw Invalid();
                var hash=new byte[32];
                for(int index=0;index<hash.Length;index++)hash[index]=Convert.ToByte(fingerprint.Substring(index*2,2),16);
                return Convert.ToBase64String(hash);
            }).Distinct().OrderBy(value=>value,StringComparer.Ordinal).ToArray();
        }
        private static Dictionary<string,object> Vmess(string encoded) {
            var json = Data.Json().Deserialize<Dictionary<string,object>>(Decode(encoded)); int alter;
            Check(json,"v ps add port id aid scy net type host path tls sni alpn fp");
            if (!Int32.TryParse(Get(json,"aid","0"),out alter) || alter < 0 || Get(json,"type","none") != "none") throw Invalid();
            var map = Data.Obj("type","vmess","tag",Get(json,"ps"),"server",Get(json,"add"),"server_port",Get(json,"port"),"uuid",Get(json,"id"),"alter_id",alter,"security",Get(json,"scy","auto"));
            var type = Get(json,"net","tcp"); var path = Get(json,"path");
            Transport(map,type,Get(json,"host"),type == "grpc" ? "" : path,type == "grpc" ? path : ""); Tls(map,json,Get(json,"tls")); return map;
        }
        internal static List<Profile> Merge(List<Profile> current,List<Profile> additions,string feed) {
            var previous = current.Where(item => item.Feed == feed).ToDictionary(item => item.Id);
            var result = current.Where(item => feed == null || item.Feed != feed).ToList();
            var ids = new HashSet<string>(result.Select(item => item.Key));
            foreach (var item in additions.Where(item => ids.Add(item.Key))) {
                Profile old;
                if (previous.TryGetValue(item.Id,out old)) { item.Alias = old.Alias; item.Star = old.Star; }
                result.Add(item);
            }
            return result;
        }
    }
}
