using System;
using System.Collections.Generic;
using System.IO;

namespace LumenVPN {
    internal sealed partial class Core {
        private const string XrayHash="1CA7A2CF61BA2C5D20B21A80D405B57933939751081CB289F07BD8DDF7CC3185";

        private void StartXray(Profile profile,string singBox) {
            var binary=Path.Combine(Path.GetDirectoryName(singBox),"xray.exe");
            VerifyFile(binary,XrayHash);
            do {xrayPort=FreePort();} while(xrayPort==Port || xrayPort==api || xrayPort==probePort);
            if(IsTunnel)do {xrayDialPort=FreePort();} while(xrayDialPort==Port || xrayDialPort==api || xrayDialPort==probePort || xrayDialPort==xrayPort);
            var remote=new Dictionary<string,object>(profile.XrayOutbound);
            var outbounds=new List<object> {remote};
            if(IsTunnel) {
                var stream=new Dictionary<string,object>((Dictionary<string,object>)remote["streamSettings"]);
                stream["sockopt"]=Data.Obj("dialerProxy","physical-network");
                remote["streamSettings"]=stream;
                outbounds.Add(Data.Obj("protocol","socks","tag","physical-network","settings",Data.Obj("servers",new[]{Data.Obj("address","127.0.0.1","port",xrayDialPort,"users",new[]{Data.Obj("user","lumenvpn","pass",xrayDialPassword)})})));
            }
            var socks=Data.Obj("protocol","socks","listen","127.0.0.1","port",xrayPort,"settings",Data.Obj("auth","password","udp",true,"accounts",new[]{Data.Obj("user","lumenvpn","pass",xrayPassword)}));
            var config=Data.Json().Serialize(Data.Obj("log",Data.Obj("loglevel","none"),"inbounds",new[]{socks},"outbounds",outbounds));
            xrayProcess=Spawn(binary,config,out xrayJob,arguments:"run -config stdin:");
        }
    }
}
