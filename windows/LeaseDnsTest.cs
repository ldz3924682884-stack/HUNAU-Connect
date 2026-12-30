#if LOCAL_FIXTURE
using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

static class LeaseDnsTest {
    static void Check(bool ok,string name){
        if(!ok)throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }
    static byte[] Reply(byte[] q,int count,params byte[] records){
        var b=q.Concat(records).ToArray();
        b[2]=0x81;b[3]=0x80;b[7]=(byte)count;
        return b;
    }
    static byte[] Record(int offset,byte type,params byte[] data){
        return new byte[]{192,(byte)offset,0,type,0,1,0,0,0,30,0,(byte)data.Length}.Concat(data).ToArray();
    }
    static void ParserChecks(byte[] q,byte[] good){
        Func<byte[],bool> rejected=packet=>{
            var reply=LeaseDns.Decode(packet,q);
            return reply==null||(!reply.OK&&reply.IPs.Length==0);
        };
        var truncated=(byte[])good.Clone();truncated[2]|=2;
        Check(rejected(truncated)&&Enumerable.Range(0,good.Length).All(n=>rejected(good.Take(n).ToArray())),"DNS truncation flag and all shortened packets");
        var extra=(byte[])good.Clone();extra[7]=0;extra[11]=1;
        var refused=(byte[])good.Clone();refused[3]|=5;
        var badClass=(byte[])good.Clone();badClass[q.Length+5]=3;
        Check(rejected(extra)&&rejected(refused)&&rejected(badClass)&&rejected(Reply(q,1,Record(20,1,192,0,2,9))),"DNS additional, rejected, non-IN and unrelated answers");
        Check(rejected(Reply(q,1,Record(12,1,198,18,0,1)))&&rejected(Reply(q,1,Record(12,1,198,19,1,2)))&&
            rejected(Reply(q,1,Record(12,1,127,0,0,1))),"DNS synthetic and loopback addresses");
        byte[] alias=Record(12,5,3,119,101,98,192,20); // web.invalid.
        byte[] a=Record(q.Length+12,1,192,0,2,61);
        var chain=Reply(q,3,alias.Concat(a).Concat(Record(20,1,192,0,2,62)).ToArray());
        Check(LeaseDns.Decode(chain,q).IPs.Single().Equals(IPAddress.Parse("192.0.2.61")),"DNS compressed CNAME accepts only the terminal owner");
        Check(rejected(Reply(q,1,Record(12,5,192,12)))&&rejected(Reply(q,1,Record(q.Length,1,192,0,2,9)))&&
            rejected(Reply(q,1,Record(12,5,192,255)))&&rejected(Reply(q,1,Record(12,5,192,20,0)))&&
            rejected(Reply(q,1,Record(12,1,1,2,3))),"DNS CNAME and compression loops, bad offsets and RDATA lengths");
    }
    static async Task<UdpReceiveResult> Receive(UdpClient server){
        var packet=server.ReceiveAsync();
        if(await Task.WhenAny(packet,Task.Delay(3000))!=packet)throw new Exception("Missing local DNS question");
        return await packet;
    }
    public static async Task Run(){
        var loop=IPAddress.Loopback;
        int index=NetworkInterface.LoopbackInterfaceIndex;
        using(var first=new UdpClient(new IPEndPoint(loop,0)))
        using(var second=new UdpClient(new IPEndPoint(loop,0)))
        using(var other=new UdpClient(new IPEndPoint(loop,0))){
            var pair=new[]{loop,loop};
            var none=CancellationToken.None;
            LeaseDns.FixturePorts=new[]{first,second}.Select(s=>((IPEndPoint)s.Client.LocalEndPoint).Port).ToArray();
            try{
                var request=LeaseDns.Lookup(loop,index,pair,()=>true,none);
                await Receive(first); // silent peer must not block the second
                var received=await Receive(second);
                var q=received.Buffer;
                var expected=new byte[]{1,0,0,1,0,0,0,0,0,0,7}.Concat(Encoding.ASCII.GetBytes("fixture"))
                    .Concat(new byte[]{7}).Concat(Encoding.ASCII.GetBytes("invalid")).Concat(new byte[]{0,0,1,0,1});
                Check(received.RemoteEndPoint.Address.Equals(loop)&&q.Skip(2).SequenceEqual(expected),"loopback-only fixture.invalid A/IN question");
                var good=Reply(q,1,Record(12,1,192,0,2,60));
                var wrong=Reply(q,1,Record(12,1,192,0,2,99));
                other.Send(wrong,wrong.Length,received.RemoteEndPoint);
                foreach(int pos in new[]{0,13,q.Length-3,q.Length-1}){
                    var mismatch=(byte[])wrong.Clone();mismatch[pos]^=1;
                    second.Send(mismatch,mismatch.Length,received.RemoteEndPoint);
                }
                second.Send(good,good.Length,received.RemoteEndPoint);
                var result=await request;
                Check(result.OK&&result.IPs.Single().Equals(IPAddress.Parse("192.0.2.60")),"DNS wrong port, ID, question name/type/class ignored, second server wins");
                ParserChecks(q,good);
                Check(!(await LeaseDns.Lookup(loop,index,pair,()=>true,none,"forbidden.fixture.invalid")).OK,
                    "DHCP requests restricted to the predefined sites");
                foreach(var host in new[]{LeaseDns.Probe1,LeaseDns.Probe2}){
                    request=LeaseDns.Lookup(loop,index,pair,()=>true,none,host);
                    await Receive(first);received=await Receive(second);
                    var name=Encoding.ASCII.GetString(received.Buffer,13,host.IndexOf('.'));
                    good=Reply(received.Buffer,1,Record(12,1,192,0,2,61));
                    second.Send(good,good.Length,received.RemoteEndPoint);
                    Check(name==host.Split('.')[0]&&(await request).OK,"lease lookup for fixed local probe "+host);
                }
                bool active=true;
                request=LeaseDns.Lookup(loop,index,pair,()=>active,none);
                received=await Receive(first);await Receive(second);active=false;
                good=Reply(received.Buffer,1,Record(12,1,192,0,2,60));
                first.Send(good,good.Length,received.RemoteEndPoint);
                Check(!(await request).OK,"DNS discard answer after WLAN change");
                using(var stop=new CancellationTokenSource()){
                    request=LeaseDns.Lookup(loop,index,pair,()=>true,stop.Token);
                    await Receive(first);await Receive(second);stop.Cancel();
                    Check(!(await request).OK,"DNS cancellation closes pending receives");
                }
                var clock=Stopwatch.StartNew();
                result=await LeaseDns.Lookup(loop,index,pair,()=>true,none);
                Check(!result.OK&&result.Detail.Contains("超时")&&clock.ElapsedMilliseconds>=1500&&clock.ElapsedMilliseconds<3800,"DNS shared two-second timeout");
            }finally{LeaseDns.FixturePorts=new int[0];}
        }
    }
}
#endif
