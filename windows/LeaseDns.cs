using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// One IN A question. No search suffixes, alternate resolvers, or follow-up queries.
static class LeaseDns {
#if LOCAL_FIXTURE
    const string Site="fixture.invalid";
    internal const string Probe1="first.fixture.invalid",Probe2="second.fixture.invalid";
    internal static int[] FixturePorts=new int[0];
#else
    const string Site="sso.hunau.edu.cn";
    internal const string Probe1="www.baidu.com",Probe2="www.bing.com";
#endif
    static WirelessDns.Reply Error(string reason){return new WirelessDns.Reply{Detail=reason};}

    public static async Task<WirelessDns.Reply> Lookup(IPAddress source,int index,IPAddress[] servers,Func<bool> current,CancellationToken cancel,string site=Site){
        if(site!=Site&&site!=Probe1&&site!=Probe2)return Error("非预设站点");
        if(cancel.IsCancellationRequested||!current())return Error("连接已变化");
        if(source==null||servers==null||servers.Length==0||index<=0)return Error("无有效租约");
#if LOCAL_FIXTURE
        var ports=FixturePorts;
        if(!source.Equals(IPAddress.Loopback)||index!=System.Net.NetworkInformation.NetworkInterface.LoopbackInterfaceIndex||
            ports.Length!=servers.Length||ports.Length>2||ports.Any(p=>p<1024||p>65535)||
            servers.Any(s=>!IPAddress.Loopback.Equals(s)))return Error("仅限回环测试");
        var peers=ports.Select(p=>new IPEndPoint(IPAddress.Loopback,p)).ToArray();
#else
        // Keep only addresses still present on this interface's active DHCP lease.
        var peers=WirelessDns.Dhcp(index,source).Intersect(servers).Take(2).Select(ip=>new IPEndPoint(ip,53)).ToArray();
        if(peers.Length==0)return Error("租约已变化");
#endif
        using(var timer=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
            timer.CancelAfter(2000);
            var pending=peers.Select(peer=>Query(source,index,peer,current,timer.Token,site)).ToList();
            var errors=new List<string>();
            while(pending.Count>0){
                var done=await Task.WhenAny(pending).ConfigureAwait(false);
                pending.Remove(done);
                var result=await done.ConfigureAwait(false);
                bool changed=cancel.IsCancellationRequested||!current();
                if(changed||result.OK){
                    timer.Cancel();
                    await Task.WhenAll(pending).ConfigureAwait(false);
                    return changed||cancel.IsCancellationRequested||!current()?Error("连接已变化"):result;
                }
                errors.Add(result.Detail);
            }
            return Error(String.Join(" / ",errors.Distinct()));
        }
    }

    static byte[] Question(string site){
        var id=new byte[2];
        using(var rng=RandomNumberGenerator.Create())rng.GetBytes(id);
        var bytes=new List<byte>{id[0],id[1],1,0,0,1,0,0,0,0,0,0};
        foreach(string label in site.Split('.')){
            bytes.Add((byte)label.Length);
            bytes.AddRange(Encoding.ASCII.GetBytes(label));
        }
        bytes.AddRange(new byte[]{0,0,1,0,1});
        return bytes.ToArray();
    }

    static async Task<WirelessDns.Reply> Query(IPAddress source,int index,IPEndPoint peer,Func<bool> current,CancellationToken stop,string site){
        try{
            using(var udp=new UdpClient(AddressFamily.InterNetwork)){
                udp.Client.Bind(new IPEndPoint(source,0));
                udp.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(index)); // IP_UNICAST_IF
                udp.Connect(peer);
                var question=Question(site);
                if(!current()||stop.IsCancellationRequested)return Error("连接已变化");
                using(stop.Register(udp.Close)){
                    await udp.SendAsync(question,question.Length).ConfigureAwait(false);
                    while(!stop.IsCancellationRequested){
                        var packet=await udp.ReceiveAsync().ConfigureAwait(false);
                        if(!peer.Equals(packet.RemoteEndPoint))continue;
                        var answer=Decode(packet.Buffer,question,site);
                        if(answer!=null&&!stop.IsCancellationRequested)return answer;
                    }
                }
            }
        }catch(SocketException ex){
            if(!stop.IsCancellationRequested)return Error("套接字错误 "+ex.ErrorCode);
        }catch(ObjectDisposedException){
            if(!stop.IsCancellationRequested)return Error("套接字已关闭");
        }
        return Error("超时");
    }

    // Compression references must point to an already decoded suffix. This rules
    // out forward pointers, cycles and pointers into arbitrary record bytes.
    sealed class Reader {
        readonly byte[] data;
        readonly Dictionary<int,string> suffixes=new Dictionary<int,string>();
        public int Pos;
        public Reader(byte[] packet){data=packet;}
        public int Word(){
            if(Pos+2>data.Length)throw new InvalidDataException();
            int n=data[Pos]*256+data[Pos+1];Pos+=2;return n;
        }
        public string Name(){
            int start=Pos;
            var name=new StringBuilder();
            while(true){
                if(Pos>=data.Length)throw new InvalidDataException();
                int length=data[Pos++];
                if(length==0)break;
                if((length&192)==192){
                    string tail;
                    if(Pos>=data.Length||!suffixes.TryGetValue((length&63)*256+data[Pos++],out tail))throw new InvalidDataException();
                    name.Append(tail);break;
                }
                if(length>63||Pos+length>data.Length)throw new InvalidDataException();
                for(int i=0;i<length;i++){
                    byte c=data[Pos++];
                    if(c<=32||c>=127||c=='.')throw new InvalidDataException();
                    name.Append((char)c);
                }
                name.Append('.');
            }
            if(name.Length>254)throw new InvalidDataException();
            string result=name.ToString();
            for(int p=start;p<Pos;p+=data[p]+1){
                suffixes[p]=result.Substring(p-start);
                if(data[p]==0||data[p]>=192)break;
            }
            return result;
        }
    }

    // null means an unrelated datagram. Never promote authority/additional A records.
    internal static WirelessDns.Reply Decode(byte[] data,byte[] question,string site=Site){
        if(data.Length<2||data[0]!=question[0]||data[1]!=question[1])return null;
        if(data.Length<12||data.Length>512)return Error("响应长度异常");
        try{
            var r=new Reader(data){Pos=2};
            int flags=r.Word();
            if((flags&0xf840)!=0x8000||r.Word()!=1)return Error("响应头异常");
            int count=r.Word(),total=count+r.Word()+r.Word();
            string host=site+".";
            var names=StringComparer.OrdinalIgnoreCase;
            if(!names.Equals(r.Name(),host)||r.Word()!=1||r.Word()!=1)return null;
            if((flags&0x200)!=0)return Error("响应被截断");
            if((flags&15)!=0)return Error("返回码 "+(flags&15));
            var aliases=new Dictionary<string,string>(names);
            var addresses=new Dictionary<string,List<IPAddress>>(names);
            for(int i=0;i<total;i++){
                string owner=r.Name();
                int type=r.Word(),cls=r.Word();
                r.Pos+=4; // TTL
                int length=r.Word(),end=r.Pos+length;
                if(end>data.Length)throw new InvalidDataException();
                if(type==5||type==2){ // CNAME or NS, including suffixes used by glue
                    string target=r.Name();
                    if(r.Pos!=end||target.Length==0)throw new InvalidDataException();
                    if(i<count&&cls==1&&type==5){
                        string previous;
                        if(aliases.TryGetValue(owner,out previous)&&!names.Equals(previous,target))throw new InvalidDataException();
                        aliases[owner]=target;
                    }
                }else if(i<count&&cls==1&&type==1){
                    if(length!=4)throw new InvalidDataException();
                    if(!addresses.ContainsKey(owner))addresses[owner]=new List<IPAddress>();
                    addresses[owner].Add(new IPAddress(new byte[]{data[r.Pos],data[r.Pos+1],data[r.Pos+2],data[r.Pos+3]}));
                }
                r.Pos=end;
            }
            if(r.Pos!=data.Length)throw new InvalidDataException();
            var seen=new HashSet<string>(names);
            while(aliases.ContainsKey(host)){
                if(!seen.Add(host)||addresses.ContainsKey(host))throw new InvalidDataException();
                host=aliases[host];
            }
            if(!addresses.ContainsKey(host))return Error("无 A 记录");
            var ips=addresses[host].Where(SchoolLink.Usable).Distinct().ToArray();
            if(ips.Length==0)return Error("返回虚拟或不可用地址");
            return new WirelessDns.Reply{IPs=ips,Detail="DHCP"};
        }catch(InvalidDataException){return Error("响应格式异常");}
    }
}
