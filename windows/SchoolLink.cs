using System;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Net.NetworkInformation;

// Process-local, single-destination CONNECT. TLS stays end to end in WebView2.
sealed class SchoolLink:IDisposable {
#if LOCAL_FIXTURE
    internal const string Site="auth.fixture.invalid";
    internal static int Requests;
#else
    internal const string Site="sso.hunau.edu.cn";
#endif
    readonly TcpListener socket=new TcpListener(IPAddress.Loopback,0);
    readonly CancellationTokenSource stopped=new CancellationTokenSource();
    readonly Func<bool> current;
#if !LOCAL_FIXTURE
    readonly IPAddress source;
    readonly int index;
#endif
    int count;
#if !LOCAL_FIXTURE
    int attempt;
#endif
    public volatile string Result="未收到登录站点连接";
    public int Port{get;private set;}
    public SchoolLink(IPAddress address,int ifIndex,Func<bool> valid){
        current=valid;
#if !LOCAL_FIXTURE
        source=address;index=ifIndex;
#endif
        socket.ExclusiveAddressUse=true;
        socket.Start(8);Port=((IPEndPoint)socket.LocalEndpoint).Port;
        Listen();
    }
    public void Dispose(){if(!stopped.IsCancellationRequested){stopped.Cancel();socket.Stop();}}
    async void Listen(){
        try{
            while(!stopped.IsCancellationRequested){
                var local=await socket.AcceptTcpClientAsync().ConfigureAwait(false);
                if(stopped.IsCancellationRequested){local.Close();return;}
                if(Interlocked.Increment(ref count)>8){
                    local.Close();Interlocked.Decrement(ref count);continue;
                }
                Handle(local);
            }
        }catch{if(!stopped.IsCancellationRequested)Result="本机连接已停止";}
    }
    internal static bool Accept(string header){
        var lines=header.Split(new[]{"\r\n"},StringSplitOptions.None);
        return lines.Length>=3 && lines[0]=="CONNECT "+Site+":443 HTTP/1.1" &&
            lines.Count(l=>l.StartsWith("Host:",StringComparison.OrdinalIgnoreCase))==1 &&
            lines.Any(l=>l.Equals("Host: "+Site+":443",StringComparison.OrdinalIgnoreCase)) &&
            !lines.Any(l=>l.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)||l.StartsWith("Transfer-Encoding:",StringComparison.OrdinalIgnoreCase));
    }
    public static bool Usable(IPAddress ip){
        if(ip.AddressFamily!=AddressFamily.InterNetwork||IPAddress.IsLoopback(ip))return false;
        var b=ip.GetAddressBytes();
        return b[0]!=0&&b[0]<224&&!(b[0]==169&&b[1]==254)&&!(b[0]==198&&(b[1]==18||b[1]==19));
    }
    static async Task Send(NetworkStream stream,string text){
        var bytes=Encoding.ASCII.GetBytes(text);await stream.WriteAsync(bytes,0,bytes.Length).ConfigureAwait(false);
    }
    // Forward encrypted traffic without reading its contents. A client half-close
    // must not discard a pending response from the remote end.
    static async Task<bool> Copy(NetworkStream a,NetworkStream b,Action first){
        try{
            byte[] data=new byte[16384];
            int n;
            while((n=await a.ReadAsync(data,0,data.Length).ConfigureAwait(false))>0){
                await b.WriteAsync(data,0,n).ConfigureAwait(false);
                if(first!=null){first();first=null;}
            }
            return true;
        }catch{return false;}
    }
    internal static async Task<byte[]> ReadConnect(Stream input){
        byte[] buffer=new byte[8192];
        int total=0;
        while(total<buffer.Length){
            int n=await input.ReadAsync(buffer,total,buffer.Length-total).ConfigureAwait(false);
            if(n==0)return null;
            int start=Math.Max(0,total-3);total+=n;
            for(int i=start;i+3<total;i++){
                if(buffer[i]!=13||buffer[i+1]!=10||buffer[i+2]!=13||buffer[i+3]!=10)continue;
                int end=i+4;
                if(!Accept(Encoding.ASCII.GetString(buffer,0,end)))return null;
                var tail=new byte[total-end];
                if(tail.Length!=0)Buffer.BlockCopy(buffer,end,tail,0,tail.Length);
                return tail;
            }
        }
        return null;
    }
    internal static async Task Relay(TcpClient local,TcpClient remote,Action firstReply,CancellationToken cancel,byte[] firstBytes=null){
        var a=local.GetStream();var b=remote.GetStream();
        if(firstBytes!=null&&firstBytes.Length>0)
            await b.WriteAsync(firstBytes,0,firstBytes.Length,cancel).ConfigureAwait(false);
        var outbound=Copy(a,b,null);
        var inbound=Copy(b,a,firstReply);
        var done=await Task.WhenAny(outbound,inbound).ConfigureAwait(false);
        if(cancel.IsCancellationRequested||!await done.ConfigureAwait(false))return;
        var other=done==outbound?inbound:outbound;
        var peer=done==outbound?remote:local;
        try{peer.Client.Shutdown(SocketShutdown.Send);}catch(SocketException){if(!other.IsCompleted)return;}
        // Existing session cancellation closes both sockets, even after a FIN.
        await other.ConfigureAwait(false);
    }
    async void Handle(TcpClient local){
        try{
            using(local)
            using(var timer=CancellationTokenSource.CreateLinkedTokenSource(stopped.Token))
            using(timer.Token.Register(()=>local.Close())){
                timer.CancelAfter(4500);
                var a=local.GetStream();
                var firstBytes=await ReadConnect(a).ConfigureAwait(false);
                if(firstBytes==null||!current()){
                    await Send(a,"HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n");return;
                }
#if LOCAL_FIXTURE
                Interlocked.Increment(ref Requests);
                await Send(a,"HTTP/1.1 503 Offline fixture\r\nConnection: close\r\n\r\n");
#else
                int id=Interlocked.Increment(ref attempt);
                Action<string> progress=message=>{if(id==Volatile.Read(ref attempt))Result=message;};
                progress("正在解析登录域名");
                timer.CancelAfter(7800);
                var reply=await WirelessDns.Resolve(WirelessDns.Dhcp(index,source),
                    servers=>servers.Length==0?WirelessDns.SystemLookup():
                        LeaseDns.Lookup(source,index,servers,current,timer.Token),current,timer.Token);
                if(!reply.OK){
                    progress(reply.Detail);
                    await Send(a,"HTTP/1.1 502 Name lookup failed\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");return;
                }
                var ips=reply.IPs;
                string resolvedBy=reply.Detail+" 已解析，";
                foreach(var ip in ips.Where(Usable).Distinct().Take(2)){
                    if(timer.IsCancellationRequested||!current())return;
                    timer.CancelAfter(5500);
                    using(var remote=new TcpClient(AddressFamily.InterNetwork))
                    using(timer.Token.Register(()=>remote.Close())){
                        progress("正在建立校园网连接");
                        try{
                            remote.Client.Bind(new IPEndPoint(source,0));
                            remote.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(index));
                            var open=remote.ConnectAsync(ip,443);
                            if(await Task.WhenAny(open,Task.Delay(3800,timer.Token))!=open){
                                progress(resolvedBy+"无线网卡连接 443 超时");continue;
                            }
                            await open;
                        }catch(SocketException ex){progress(resolvedBy+"无线网卡连接失败 "+ex.SocketErrorCode);continue;}
                        if(timer.IsCancellationRequested||!current())return;
                        timer.CancelAfter(120000);
                        await Send(a,"HTTP/1.1 200 Connection Established\r\n\r\n");
                        progress(resolvedBy+"已连 443，未收到回传数据");
                        await Relay(local,remote,()=>progress(resolvedBy+"443 有数据返回"),timer.Token,firstBytes).ConfigureAwait(false);return;
                    }
                }
                await Send(a,"HTTP/1.1 504 Campus connection failed\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
#endif
            }
        }catch{if(!stopped.IsCancellationRequested&&Result=="正在建立校园网连接")Result="无线网卡建立连接时中断";}finally{Interlocked.Decrement(ref count);}
    }
}

static class WirelessDns {
    internal class Reply {
        public IPAddress[] IPs=new IPAddress[0];
        public string Detail;
        public bool OK {get{return IPs.Any(SchoolLink.Usable);}}
    }
    internal static IPAddress[] SelectServers(string lease,string list,IPAddress source){
        IPAddress ip;
        if(!IPAddress.TryParse(lease,out ip)||!ip.Equals(source)||!SchoolLink.Usable(ip))return new IPAddress[0];
        return (list??"").Split(new[]{' ',',',';', '\t'},StringSplitOptions.RemoveEmptyEntries)
            .Select(x=>{IPAddress server;return IPAddress.TryParse(x,out server)?server:null;})
            .Where(x=>x!=null&&SchoolLink.Usable(x)&&!x.Equals(source)).Distinct().Take(2).ToArray();
    }
    internal static IPAddress[] Dhcp(int adapter,IPAddress source){
        try{
            var nic=NetworkInterface.GetAllNetworkInterfaces().First(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211&&
                n.OperationalStatus==OperationalStatus.Up&&n.GetIPProperties().GetIPv4Properties().Index==adapter);
            using(var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\"+Guid.Parse(nic.Id).ToString("B"))){
                if(key!=null&&Convert.ToInt32(key.GetValue("EnableDHCP",0))==1){
                    return SelectServers(key.GetValue("DhcpIPAddress") as string,key.GetValue("DhcpNameServer") as string,source);
                }
            }
        }catch{}
        return new IPAddress[0];
    }
    internal static Reply Addresses(IPAddress[] ips){
        var v4=ips.Where(ip=>ip.AddressFamily==AddressFamily.InterNetwork).Distinct().ToArray();
        string why=v4.Length==0?"无 IPv4 地址":"地址不可用";
        if(v4.Any(ip=>{var b=ip.GetAddressBytes();return b[0]==198&&(b[1]==18||b[1]==19);}))why="返回虚拟地址";
        return new Reply{IPs=v4,Detail=why};
    }
    internal static Task<Reply> SystemLookup(){
#if LOCAL_FIXTURE
        throw new InvalidOperationException("Real DNS disabled in offline fixtures");
#else
        return SystemLookupCore();
#endif
    }
#if !LOCAL_FIXTURE
    static async Task<Reply> SystemLookupCore(){
        try{return Addresses(await Dns.GetHostAddressesAsync("sso.hunau.edu.cn").ConfigureAwait(false));}
        catch(SocketException ex){return new Reply{Detail="错误 "+ex.ErrorCode};}
        catch{return new Reply{Detail="解析失败"};}
    }
#endif
    internal static async Task<Reply> Resolve(IPAddress[] servers,Func<IPAddress[],Task<Reply>> query,Func<bool> current,CancellationToken cancel){
        string details="";
        foreach(var group in servers.Length>0?new[]{servers,new IPAddress[0]}:new[]{new IPAddress[0]}){
            if(cancel.IsCancellationRequested||!current())return new Reply{Detail="连接已变化"};
            string via=group.Length>0?"DHCP":"系统";
            var task=query(group);
            var result=await Task.WhenAny(task,Task.Delay(2650,cancel))==task?await task:new Reply{Detail="超时"};
            if(cancel.IsCancellationRequested||!current())return new Reply{Detail="连接已变化"};
            if(result.OK){result.Detail=via;return result;}
            details+=via+" "+result.Detail+"；";
        }
        return new Reply{Detail="DNS "+details.TrimEnd('；')};
    }
}
