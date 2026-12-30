using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LumenVPN {
    internal sealed class RoutingRules : IDisposable {
        private readonly string appRules,domainRules;
        private readonly string suffix=Guid.NewGuid().ToString("N")+".local-rules.invalid";

        internal RoutingRules() {
            string path=System.IO.Path.Combine(Data.Root,"Routing",Guid.NewGuid().ToString("N"));
            appRules=path+"-apps.json";domainRules=path+"-domains.json";
        }

        internal object Definitions() {
            return new[]{Data.Obj("type","local","tag","bypass-apps","format","source","path",appRules),
                Data.Obj("type","local","tag","bypass-domains","format","source","path",domainRules)};
        }

        internal string[] Write(IEnumerable<string> apps,IEnumerable<string> domains) {
            var paths=apps==null?new string[0]:apps.Select(path=>"(?i)^"+Regex.Escape(path).Replace("\\ "," ")+"$").ToArray();
            return new[]{WriteFile(appRules,"process_path_regex",paths),WriteFile(domainRules,"domain_suffix",domains==null?new string[0]:domains.ToArray())};
        }

        private string WriteFile(string file,string field,string[] values) {
            string marker=Guid.NewGuid().ToString("N")+"."+suffix;
            var rules=new List<object> {Data.Obj("domain",marker)};
            if(values.Length>0)rules.Add(Data.Obj(field,values));
            Data.Atomic(file,Encoding.UTF8.GetBytes(Data.Json().Serialize(Data.Obj("version",3,"rules",rules))));
            return marker;
        }

        internal object Dns(bool tunnel,bool nativeIpv6) {
            var servers=new List<object>{Data.Obj("type","local","tag","system")};
            var rules=new List<object> {
                Data.Obj("type","logical","mode","and","rules",new[]{Data.Obj("domain_suffix",suffix),Data.Obj("rule_set",new[]{"bypass-apps","bypass-domains"})},"action","predefined","rcode","NOERROR"),
                Data.Obj("domain_suffix",suffix,"action","predefined","rcode","NXDOMAIN")
            };
            if(tunnel) {
                servers.Add(Data.Obj("type","https","tag","tunnel-dns","server","1.1.1.1","path","/dns-query","detour","upstream"));
                if(!nativeIpv6)rules.Add(Data.Obj("query_type",new[]{"AAAA","SVCB","HTTPS"},"action","predefined","rcode","NOERROR"));
                rules.Add(Data.Obj("rule_set",new[]{"bypass-apps","bypass-domains"},"action","route","server","system"));
            }
            return Data.Obj("servers",servers,"rules",rules,"reverse_mapping",tunnel,"final",tunnel?"tunnel-dns":"system");
        }

        public void Dispose() {
            foreach(var file in new[]{appRules,domainRules}) {
                try {File.Delete(file);File.Delete(file+".tmp");} catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
        }
    }
}
