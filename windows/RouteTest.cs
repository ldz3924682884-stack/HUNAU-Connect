#if LOCAL_FIXTURE
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.IO;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
static class RouteTest{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static WirelessDns.Reply Failure(int status){return new WirelessDns.Reply{Detail="错误 "+status};}
    static void ProxyChecks(SchoolLink link){
        const string local="127.0.0.1:8080";
        var plain=PortalProxy.Parse(false,local,"<local>","",false);
        Check(plain.Same(PortalProxy.Plain)&&plain.Arguments(null)==""&&!plain.Local,"disabled manual proxy ignores stale endpoint");
        var proxy=PortalProxy.Parse(true,local,"<local>; *.direct.fixture.invalid","",false);
        Check(proxy.Eligible&&proxy.Local&&proxy.Arguments(null).StartsWith("--proxy-pac-url="),"local HTTP proxy supports direct login");
        Check(proxy.Same(PortalProxy.Parse(true," "+local+" ","<LOCAL>;*.DIRECT.fixture.invalid; <local>;",null,false))&&
            !proxy.Same(PortalProxy.Parse(true,local,"",null,false))&&
            !proxy.Same(PortalProxy.Parse(true,"127.0.0.1:8081","<local>; *.direct.fixture.invalid","",false)),
            "normalized rules compare equal, changed exceptions or endpoint differ");
        Check(PortalProxy.Parse(true,"LOCALHOST:65535",null,null,false).Local&&
            PortalProxy.Parse(true,"127.0.0.1:1",null,null,false).Local,"loopback names and valid port boundaries");
        Func<PortalProxy,bool> native=p=>!p.Eligible&&!p.Local&&p.Arguments(null)==""&&p.Arguments(link)=="";
        Check(native(PortalProxy.Native)&&native(PortalProxy.Parse(true,local,"","",true))&&
            native(PortalProxy.Parse(false,local,"","http://pac.fixture.invalid/rules",false))&&
            native(PortalProxy.Parse(true,local,"","http://pac.fixture.invalid/rules",false)),"policies and PAC remain native");
        var endpoints=new[]{null,"","127.0.0.1:0","localhost:65536","outside.fixture.invalid:80",
            "127.0.0.1:80;localhost:81","http=127.0.0.1:80;https=127.0.0.1:81","127.0.0.1:80/path"};
        Check(endpoints.All(x=>native(PortalProxy.Parse(true,x,"","",false))),"unsupported proxy endpoints remain native");
        var rules=new[]{"<unsupported>","bad'rule.fixture.invalid","*.fixture.invalid:80",new string('x',256),new string(';',2049)};
        Check(rules.All(x=>native(PortalProxy.Parse(true,local,x,"",false))),"unsupported exceptions remain native");
    }
    // One loopback sink acts as both the original HTTP proxy and the direct
    // destination for a bypass rule. It never connects to any upstream host.
    sealed class MockHttp:IDisposable {
        readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
        readonly ConcurrentDictionary<string,byte> lines=new ConcurrentDictionary<string,byte>();
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        public readonly int Port;
        public MockHttp(){
            listener.ExclusiveAddressUse=true;listener.Start();
            Port=((IPEndPoint)listener.LocalEndpoint).Port;
            Listen();
        }
        public bool Saw(string request){return lines.ContainsKey(request+" HTTP/1.1");}
        public void Dispose(){stop.Cancel();listener.Stop();}
        async void Listen(){
            try{
                while(!stop.IsCancellationRequested)
                    Serve(await listener.AcceptTcpClientAsync().ConfigureAwait(false));
            }catch(ObjectDisposedException){}catch(SocketException){}
        }
        async void Serve(TcpClient client){
            try{
                using(client)
                using(var timer=CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                using(timer.Token.Register(()=>client.Close())){
                    timer.CancelAfter(4500);
                    var stream=client.GetStream();
                    byte[] bytes=new byte[8192];int n=0;
                    while(n<bytes.Length){
                        int read=await stream.ReadAsync(bytes,n,bytes.Length-n).ConfigureAwait(false);
                        if(read==0)return;
                        n+=read;
                        string header=Encoding.ASCII.GetString(bytes,0,n);
                        if(!header.Contains("\r\n\r\n"))continue;
                        string line=header.Substring(0,header.IndexOf("\r\n",StringComparison.Ordinal));
                        lines.TryAdd(line,0);
                        string status=line.StartsWith("CONNECT ",StringComparison.Ordinal)?"503 Offline":"200 OK";
                        var reply=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nContent-Type: text/plain\r\nContent-Length: 2\r\nCache-Control: no-store\r\nConnection: close\r\n\r\nok");
                        await stream.WriteAsync(reply,0,reply.Length).ConfigureAwait(false);
                        return;
                    }
                }
            }catch(ObjectDisposedException){}catch(IOException){}catch(SocketException){}catch(InvalidOperationException){}
        }
    }
    static async Task<CoreWebView2NavigationCompletedEventArgs> Navigate(CoreWebView2 core,string url){
        var done=new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<CoreWebView2NavigationCompletedEventArgs> handler=(s,e)=>done.TrySetResult(e);
        core.NavigationCompleted+=handler;
        try{
            core.Navigate(url);
            if(await Task.WhenAny(done.Task,Task.Delay(5500))!=done.Task)throw new TimeoutException("Local navigation: "+url);
            return await done.Task;
        }finally{core.NavigationCompleted-=handler;}
    }
    static async Task BrowserCheck(Form f,SchoolLink link,MockHttp mock){
        string args=mock==null?PortalProxy.Plain.Arguments(link):
            PortalProxy.Parse(true,"127.0.0.1:"+mock.Port,"<local>;*.direct.fixture.invalid;"+SchoolLink.Site,"",false).Arguments(link);
        if(String.IsNullOrEmpty(args))throw new Exception("Missing fixture PAC");
        string rules=mock==null?"":"MAP assets.direct.fixture.invalid 127.0.0.1, ";
        var options=new CoreWebView2EnvironmentOptions(args+" --host-resolver-rules=\""+rules+
            "MAP * ~NOTFOUND, EXCLUDE 127.0.0.1\" --disable-background-networking --disable-quic");
        string profile=Path.Combine(Bundle.Root,"routing-"+Guid.NewGuid().ToString("N"));
        using(var browser=new WebView2{Dock=DockStyle.Fill}){
            f.Controls.Add(browser);
            try{
                var env=await CoreWebView2Environment.CreateAsync(null,profile,options);
                await browser.EnsureCoreWebView2Async(env);
                var core=browser.CoreWebView2;
                core.Settings.IsBuiltInErrorPageEnabled=false;
                int before=Volatile.Read(ref SchoolLink.Requests);
                await Navigate(core,"https://"+SchoolLink.Site+"/login");
                Check(Volatile.Read(ref SchoolLink.Requests)>before&&
                    (mock==null||!mock.Saw("CONNECT "+SchoolLink.Site+":443")),
                    mock==null?"WebView2 routes login to SchoolLink without a prior proxy":
                        "WebView2 routes login only to SchoolLink even with a matching local proxy exception");
                if(mock==null)return;
                before=Volatile.Read(ref SchoolLink.Requests);
                string direct="http://assets.direct.fixture.invalid:"+mock.Port+"/bypass";
                var bypass=await Navigate(core,direct);
                Check(bypass.IsSuccess&&mock.Saw("GET /bypass")&&!mock.Saw("GET "+direct),
                    "wildcard proxy exception reaches the loopback origin directly ("+bypass.WebErrorStatus+")");
                foreach(string url in new[]{"http://entry.fixture.invalid/","http://check.fixture.invalid/check.txt"}){
                    var result=await Navigate(core,url);
                    Check(result.WebErrorStatus==CoreWebView2WebErrorStatus.HostNameNotResolved&&!mock.Saw("GET "+url),
                        "exact portal trigger uses direct route with DNS blocked: "+url+" ("+result.WebErrorStatus+")");
                }
                const string other="http://check.fixture.invalid/other";
                Check((await Navigate(core,other)).IsSuccess&&mock.Saw("GET "+other),
                    "other path on the trigger host retains the original HTTP proxy");
                await Navigate(core,"https://other.fixture.invalid/content");
                Check(mock.Saw("CONNECT other.fixture.invalid:443")&&Volatile.Read(ref SchoolLink.Requests)==before,
                    "unrelated HTTPS CONNECT uses original loopback proxy only");
            }finally{f.Controls.Remove(browser);}
        }
    }
    static async Task ReverseRelayCheck(){
        byte[] header=Encoding.ASCII.GetBytes("CONNECT "+SchoolLink.Site+":443 HTTP/1.1\r\nHost: "+SchoolLink.Site+":443\r\n\r\n");
        var sample=new byte[]{22,3,1,0,4,0,255,13,10};
        byte[] tail=await SchoolLink.ReadConnect(new MemoryStream(header.Concat(sample).ToArray()));
        Check(tail.SequenceEqual(sample),"CONNECT leaves coalesced binary bytes unchanged");
        Check(await SchoolLink.ReadConnect(new MemoryStream(header.Take(header.Length-1).ToArray()))==null&&
            await SchoolLink.ReadConnect(new MemoryStream(new byte[8193]))==null,"reject incomplete and oversized CONNECT");
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        try{
            int port=((IPEndPoint)listener.LocalEndpoint).Port;
            using(var client=new TcpClient(AddressFamily.InterNetwork))
            using(var remote=new TcpClient(AddressFamily.InterNetwork)){
                await client.ConnectAsync(IPAddress.Loopback,port);await remote.ConnectAsync(IPAddress.Loopback,port);
                using(var a=await listener.AcceptTcpClientAsync())
                using(var b=await listener.AcceptTcpClientAsync()){
                    var outbound=client.GetStream();var returned=remote.GetStream();
                    var relay=SchoolLink.Relay(a,b,()=>{},CancellationToken.None,tail);
                    var bytes=new byte[tail.Length];int pos=0;
                    while(pos<bytes.Length){
                        int n=await returned.ReadAsync(bytes,pos,bytes.Length-pos);
                        if(n==0)break;pos+=n;
                    }
                    Check(bytes.SequenceEqual(sample),"early bytes sent exactly once before continuing");
                    remote.Client.Shutdown(SocketShutdown.Send);
                    Check(await outbound.ReadAsync(bytes,0,1)==0&&!relay.IsCompleted,"relay forwards server FIN and permits client to finish");
                    await outbound.WriteAsync(new byte[]{63},0,1);
                    client.Client.Shutdown(SocketShutdown.Send);
                    Check(await returned.ReadAsync(bytes,0,1)==1&&bytes[0]==63&&await Task.WhenAny(relay,Task.Delay(1000))==relay,"client data after remote half-close arrives intact");
                }
            }
        }finally{listener.Stop();}
    }
    static async Task RelayCheck(){
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        try{
            int port=((IPEndPoint)listener.LocalEndpoint).Port;
            using(var client=new TcpClient(AddressFamily.InterNetwork))
            using(var remote=new TcpClient(AddressFamily.InterNetwork)){
                await client.ConnectAsync(IPAddress.Loopback,port);
                await remote.ConnectAsync(IPAddress.Loopback,port);
                using(var fromClient=await listener.AcceptTcpClientAsync())
                using(var toServer=await listener.AcceptTcpClientAsync()){
                    var clientStream=client.GetStream();var serverStream=remote.GetStream();
                    bool response=false;
                    var relay=SchoolLink.Relay(fromClient,toServer,()=>response=true,System.Threading.CancellationToken.None);
                    await clientStream.WriteAsync(new byte[]{10,20},0,2);
                    client.Client.Shutdown(SocketShutdown.Send);
                    var buf=new byte[16];
                    int n=await serverStream.ReadAsync(buf,0,16);
                    Check(n==2&&buf[0]==10&&buf[1]==20&&!response,"relay delivers outgoing data");
                    await Task.Delay(70);
                    Check(!relay.IsCompleted,"relay waits for response after local half-close");
                    await serverStream.WriteAsync(new byte[]{30,40},0,2);
                    remote.Client.Shutdown(SocketShutdown.Send);
                    n=await clientStream.ReadAsync(buf,0,16);
                    Check(await Task.WhenAny(relay,Task.Delay(1000))==relay&&response&&n==2&&buf[0]==30&&buf[1]==40,"relay preserves delayed server reply and exits");
                }
            }
        }finally{listener.Stop();}
    }
    internal static async Task Run(Form f){
        string header="CONNECT auth.fixture.invalid:443 HTTP/1.1\r\nHost: auth.fixture.invalid:443\r\n\r\n";
        Check(SchoolLink.Accept(header),"single-host tunnel");
        Check(!SchoolLink.Accept(header.Replace("443","8080"))&&!SchoolLink.Accept(header.Replace("fixture.invalid","fixture.invalid.other"))&&!SchoolLink.Accept(header.Replace("CONNECT","GET")),"reject unrelated destinations");
        Check(!SchoolLink.Usable(IPAddress.Loopback)&&!SchoolLink.Usable(IPAddress.Parse("198.19.0.7"))&&!SchoolLink.Usable(IPAddress.Parse("169.254.2.4")),"reject synthetic/loopback/link local");
        var ip=IPAddress.Parse("192.0.2.60");
        var servers=WirelessDns.SelectServers("192.0.2.60","127.0.0.1 192.0.2.53 192.0.2.53,192.0.2.54",ip);
        Check(servers.Length==2&&servers[0].ToString()=="192.0.2.53","same lease DNS, remove duplicates and loopback");
        Check(WirelessDns.SelectServers("192.0.2.70","192.0.2.53",ip).Length==0,"reject previous lease");
        var fake=IPAddress.Parse("198.18.0.12");
        Check(Wifi.UsesWifi(new[]{ip},7,a=>7),"choose browser when SSO uses wifi");
        Check(!Wifi.UsesWifi(new[]{ip},7,a=>2)&&!Wifi.UsesWifi(new[]{ip,fake},7,a=>7),"other route or fake DNS cannot select browser direct");
        Check(!Wifi.UsesWifi(new IPAddress[0],7,a=>7)&&!Wifi.UsesWifi(new[]{IPAddress.IPv6Loopback},7,a=>7),"no IPv4 route does not select direct");
        Check(!WirelessDns.Addresses(new[]{fake}).OK&&WirelessDns.Addresses(new[]{fake}).Detail.Contains("虚拟"),"system fake address classified");
        Check(WirelessDns.Addresses(new[]{ip,ip,IPAddress.IPv6Loopback}).IPs.Length==1,"system addresses filtered to unique IPv4");
        await RelayCheck();
        await ReverseRelayCheck();
        Check(!Wifi.PublicProbe(fake)&&!Wifi.PublicProbe(IPAddress.Parse("192.168.1.1"))&&
              !Wifi.PublicProbe(IPAddress.Parse("172.16.25.4"))&&!Wifi.PublicProbe(IPAddress.Parse("10.1.2.3"))&&
              !Wifi.PublicProbe(IPAddress.Parse("100.64.8.1")),"reject non-public connectivity results");
        var probes=0;
        Func<Task<WirelessDns.Reply>> lookup=()=>{probes++;return Task.FromResult(new WirelessDns.Reply{IPs=new[]{ip}});};
        Check((await Wifi.ProbeAddress(()=>Task.FromResult(new[]{fake,ip}),lookup,()=>true)).Equals(ip)&&probes==0,
            "public probe uses usable system answer without extra lookup");
        Check((await Wifi.ProbeAddress(()=>Task.FromResult(new[]{fake}),lookup,()=>true)).Equals(ip)&&probes==1,
            "fake-only probe answer falls back to lease DNS");
        Check(await Wifi.ProbeAddress(()=>Task.FromResult(new[]{fake}),lookup,()=>false)==null&&probes==1,
            "cancelled probe skips DNS");
        int calls=0;
        var ct=System.Threading.CancellationToken.None;
        var reply=await WirelessDns.Resolve(servers,group=>{calls++;return Task.FromResult(new WirelessDns.Reply{IPs=new[]{ip}});},()=>true,ct);
        Check(reply.OK&&calls==1&&reply.Detail=="DHCP","campus DNS succeeds without fallback");
        calls=0;
        reply=await WirelessDns.Resolve(servers,group=>{calls++;return Task.FromResult(group.Length>0?Failure(9003):new WirelessDns.Reply{IPs=new[]{ip}});},()=>true,ct);
        Check(reply.OK&&calls==2&&reply.Detail=="系统","system resolver fallback");
        reply=await WirelessDns.Resolve(servers,group=>Task.FromResult(Failure(group.Length>0?9003:1460)),()=>true,ct);
        Check(!reply.OK&&reply.Detail.Contains("9003")&&reply.Detail.Contains("1460"),"retain both failure codes");
        reply=await WirelessDns.Resolve(servers,group=>{throw new Exception("unexpected lookup");},()=>false,ct);
        Check(!reply.OK&&reply.Detail.Contains("变化"),"network changes prevent DNS requests");
        calls=0;
        reply=await WirelessDns.Resolve(servers,group=>{calls++;return Task.FromResult(group.Length>0?Failure(87):new WirelessDns.Reply{IPs=new[]{ip}});},()=>true,ct);
        Check(reply.OK&&calls==2&&reply.Detail=="系统","explicit error 87 falls back once");
        reply=await WirelessDns.Resolve(servers,group=>Task.FromResult(Failure(group.Length>0?87:10049)),()=>true,ct);
        Check(!reply.OK&&reply.Detail.Contains("87")&&reply.Detail.Contains("10049"),"no submission path when both resolvers fail");
        reply=await WirelessDns.Resolve(servers,group=>Task.FromResult(group.Length>0?Failure(87):WirelessDns.Addresses(new[]{fake})),()=>true,ct);
        Check(!reply.OK&&reply.Detail.Contains("87")&&reply.Detail.Contains("虚拟"),"previous combined failure stops without using fake IP");
        int port;
        using(var link=new SchoolLink(IPAddress.Loopback,0,()=>true)){
            port=link.Port;
            ProxyChecks(link);
            await BrowserCheck(f,link,null);
            using(var mock=new MockHttp())await BrowserCheck(f,link,mock);
        }
        using(var c=new TcpClient()){
            bool refused=false;
            try{await c.ConnectAsync(IPAddress.Loopback,port);}catch(SocketException){refused=true;}
            Check(refused,"closed local listener");
        }
    }
}
#endif
