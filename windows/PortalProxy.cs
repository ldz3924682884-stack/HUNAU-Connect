using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// Read-only snapshot for one WebView2 session. Only simple, user-level,
// single-endpoint local HTTP proxies have a portable PAC equivalent here.
sealed class PortalProxy {
    internal static readonly PortalProxy Native=new PortalProxy(false,"","系统网络","");
    internal static readonly PortalProxy Plain=new PortalProxy(true,"","","");
    internal readonly bool Eligible;
    internal readonly string Label;
    readonly string endpoint,exceptions;
    internal bool Local{get{return endpoint.Length>0;}}
    PortalProxy(bool eligible,string proxy,string label,string rules){
        Eligible=eligible;endpoint=proxy;Label=label;exceptions=rules;
    }
    internal bool Same(PortalProxy other){
        return other!=null&&Eligible==other.Eligible&&Label==other.Label&&
            endpoint==other.endpoint&&exceptions==other.exceptions;
    }
    static PortalProxy SystemOnly(string label){return new PortalProxy(false,"",label,"");}
    internal static PortalProxy Parse(bool manual,string address,string bypass,string pac,bool managed){
        if(managed)return SystemOnly("系统代理策略");
        if(!String.IsNullOrWhiteSpace(pac))return SystemOnly("系统自动代理");
        if(!manual)return Plain;
        var m=Regex.Match((address??"").Trim(),@"\A(127\.0\.0\.1|localhost):([0-9]{1,5})\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        int port;
        if(!m.Success||!Int32.TryParse(m.Groups[2].Value,out port)||port<1||port>65535)
            return SystemOnly("系统手动代理");
        if((bypass??"").Length>2048)return SystemOnly("系统代理例外规则");
        var tests=new StringBuilder();
        foreach(var rule in (bypass??"").Split(';').Select(x=>x.Trim().ToLowerInvariant()).Where(x=>x!="").Distinct()){
            if(rule=="<local>"){tests.Append("if(isPlainHostName(host)&&host.indexOf(':')<0)return 'DIRECT';");continue;}
            if(rule.Length>255||!Regex.IsMatch(rule,@"\A[a-z0-9*._-]+\z"))return SystemOnly("系统代理例外规则");
            tests.Append("if(shExpMatch(host,'").Append(rule).Append("'))return 'DIRECT';");
        }
        if(tests.Length>6500)return SystemOnly("系统代理例外规则");
        return new PortalProxy(true,m.Groups[1].Value.ToLowerInvariant()+":"+port,"本机代理",tests.ToString());
    }
    static bool Managed(){
        foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine}){
            foreach(string path in new[]{@"Software\Policies\Microsoft\Edge",@"Software\Policies\Microsoft\Edge\WebView2",
                @"Software\Policies\Microsoft\Windows\CurrentVersion\Internet Settings",
                @"Software\Policies\Microsoft\Internet Explorer\Control Panel"}){
                using(var policy=hive.OpenSubKey(path)){
                    if(policy!=null&&policy.GetValueNames().Any(n=>n.StartsWith("Proxy",StringComparison.OrdinalIgnoreCase)))return true;
                }
            }
        }
        return false;
    }
    internal static PortalProxy Read(){
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings")){
                if(key==null)return Native;
                return Parse(Convert.ToInt32(key.GetValue("ProxyEnable",0))!=0,
                    Convert.ToString(key.GetValue("ProxyServer","")),Convert.ToString(key.GetValue("ProxyOverride","")),
                    Convert.ToString(key.GetValue("AutoConfigURL","")),Managed());
            }
        }catch{return Native;}
    }
    // All names are compile-time constants. The original exceptions and local
    // endpoint are validated before generating code, not interpolated as raw text.
    internal string Arguments(SchoolLink link){
        if(!Eligible||(!Local&&link==null))return "";
        string school=link==null?"DIRECT":"PROXY 127.0.0.1:"+link.Port;
        string normal=Local?"PROXY "+endpoint:"DIRECT";
        string sso=SchoolLink.Site;
#if LOCAL_FIXTURE
        const string triggers="if(url=='http://entry.fixture.invalid/'||url=='http://check.fixture.invalid/check.txt')return 'DIRECT';";
#else
        const string triggers="if(url=='"+Wifi.Entry+"'||url=='"+EntryPointFinder.WindowsCheck+"')return 'DIRECT';";
#endif
        string script="function FindProxyForURL(url,host){host=host.toLowerCase();"+
            "if(host=='"+sso+"'&&(url.indexOf('https://"+sso+"/')==0||url.indexOf('https://"+sso+":443/')==0))return '"+school+"';"+
            triggers+exceptions+"return '"+normal+"';}";
        return "--proxy-pac-url=data:application/x-ns-proxy-autoconfig;base64,"+Convert.ToBase64String(Encoding.ASCII.GetBytes(script));
    }
}
