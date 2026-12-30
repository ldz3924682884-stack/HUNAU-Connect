using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System.Linq;
using System.Diagnostics;

class Link {
    public string Profile, SSID;
    public Link(string profile,string ssid){Profile=profile; SSID=ssid;}
    public bool Campus {get{return SSID=="HUNAU";}}
    public bool Same(Link other){return other!=null && Profile==other.Profile && SSID==other.SSID;}
}
interface INet {
    Link Current();
    bool Saved(string profile);
    bool Visible();
    bool Seen {get;}
    bool Refresh();
    void Join(string profile);
    Task<bool> Internet();
    void Portal();
}
interface IWirelessLease {
    string RouteKey();
}
class Wifi : INet, IWirelessLease, IDisposable {
    IntPtr handle;
    Guid id;
    const string Dll="wlanapi.dll";
    [DllImport(Dll)] static extern uint WlanOpenHandle(uint version,IntPtr reserved,out uint actual,out IntPtr client);
    [DllImport(Dll)] static extern uint WlanCloseHandle(IntPtr client,IntPtr reserved);
    [DllImport(Dll)] static extern void WlanFreeMemory(IntPtr block);
    [DllImport(Dll)] static extern uint WlanQueryInterface(IntPtr h,ref Guid g,int opcode,IntPtr reserved,out int size,out IntPtr data,IntPtr type);
    [DllImport(Dll)] static extern uint WlanGetAvailableNetworkList(IntPtr h,ref Guid g,uint flags,IntPtr reserved,out IntPtr list);
    [DllImport(Dll)] static extern uint WlanScan(IntPtr h,ref Guid g,IntPtr ssid,IntPtr ies,IntPtr reserved);
    [DllImport(Dll)] static extern uint WlanGetProfileList(IntPtr h,ref Guid g,IntPtr reserved,out IntPtr list);
    [DllImport(Dll)] static extern uint WlanConnect(IntPtr h,ref Guid g,ref Options p,IntPtr reserved);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Options {public int mode; [MarshalAs(UnmanagedType.LPWStr)]public string profile; public IntPtr ssid,bssid; public int type,flags;}
    static void Check(uint rc) {
        if(rc==5)throw new Exception("Windows 未允许读取 Wi-Fi 信息。请检查定位权限。");
        if(rc!=0)throw new Exception("Windows 无线服务返回错误 "+rc+"。");
    }
    public Wifi(){
        var adapters=NetworkInterface.GetAllNetworkInterfaces().Where(a=>a.NetworkInterfaceType==NetworkInterfaceType.Wireless80211).ToArray();
        var chosen=adapters.FirstOrDefault(a=>a.Name=="WLAN");
        if(chosen==null && adapters.Length==1)chosen=adapters[0];
        if(chosen==null)throw new Exception("无法确定要使用的无线网卡。");
        id=Guid.Parse(chosen.Id);
        uint ver;Check(WlanOpenHandle(2,IntPtr.Zero,out ver,out handle));
    }
    public void Dispose(){if(handle!=IntPtr.Zero){WlanCloseHandle(handle,IntPtr.Zero);handle=IntPtr.Zero;}}
    static string ReadSsid(IntPtr p,int offset){
        int n=Marshal.ReadInt32(p,offset);
        if(n<0||n>32)throw new Exception("无法读取无线网络名称。");
        byte[] b=new byte[n]; Marshal.Copy(p+offset+4,b,0,n);
        return Encoding.UTF8.GetString(b);
    }
    public Link Current(){
        IntPtr data; int n;
        uint rc=WlanQueryInterface(handle,ref id,7,IntPtr.Zero,out n,out data,IntPtr.Zero);
        if(rc==5023)return null;
        Check(rc);
        try{
            if(n<556)throw new Exception("当前无线连接信息不完整。");
            if(Marshal.ReadInt32(data)!=1)return null;
            return new Link(Marshal.PtrToStringUni(data+8,256).Split('\0')[0],ReadSsid(data,520));
        }finally{WlanFreeMemory(data);}
    }
    public bool Saved(string name){
        IntPtr p;Check(WlanGetProfileList(handle,ref id,IntPtr.Zero,out p));
        try{
            // WLAN_PROFILE_INFO is WCHAR[256] and one DWORD.
            for(int i=0;i<Marshal.ReadInt32(p);i++)
                if(Marshal.PtrToStringUni(p+8+i*516,256).Split('\0')[0]==name)return true;
            return false;
        }finally{WlanFreeMemory(p);}
    }
    public bool Seen{get; private set;}
    public bool Refresh(){
        uint rc=WlanScan(handle,ref id,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        if(rc==5)Check(rc);
        if(rc==0x80342002)throw new Exception("无线电已关闭，请先打开 Wi-Fi。");
        return rc==0;
    }
    public static bool Compatible(string ssid,bool connectable,string profile,bool secured){
        return ssid=="HUNAU" && connectable && (profile=="HUNAU"||(profile==""&&!secured));
    }
    public bool Visible(){
        Seen=false;
        IntPtr p;Check(WlanGetAvailableNetworkList(handle,ref id,0,IntPtr.Zero,out p));
        try{
            for(int i=0;i<Marshal.ReadInt32(p);i++){
                // WLAN_AVAILABLE_NETWORK contains only fixed-width fields.
                IntPtr item=p+8+i*628;
                string name=ReadSsid(item,512);
                if(name!="HUNAU")continue;
                Seen=true;
                if(Compatible(name,Marshal.ReadInt32(item,556)!=0,
                    Marshal.PtrToStringUni(item,256).Split('\0')[0],Marshal.ReadInt32(item,608)!=0))return true;
            }
            return false;
        }finally{WlanFreeMemory(p);}
    }
    public void Join(string name){
        var p=new Options{profile=name,type=1};
        Check(WlanConnect(handle,ref id,ref p,IntPtr.Zero));
    }
    // Only use the selected Wi-Fi adapter, never the VPN or a different NIC.
    static bool UsableV4(IPAddress address){
        if(address.AddressFamily!=AddressFamily.InterNetwork||IPAddress.IsLoopback(address))return false;
        var b=address.GetAddressBytes();
        return b[0]>0&&b[0]<224&&!(b[0]==169&&b[1]==254);
    }
    public string RouteKey(){
        try{
            var nic=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>n.Id.Equals(id.ToString("B"),StringComparison.OrdinalIgnoreCase)||n.Id.Equals(id.ToString(),StringComparison.OrdinalIgnoreCase));
            if(nic==null||nic.OperationalStatus!=OperationalStatus.Up)return null;
            var p=nic.GetIPProperties();
            var ip=p.UnicastAddresses.FirstOrDefault(a=>UsableV4(a.Address)&&a.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Preferred);
            var gw=p.GatewayAddresses.FirstOrDefault(g=>UsableV4(g.Address));
            return ip==null||gw==null?null:ip.Address+"|"+gw.Address;
        }catch(NetworkInformationException){return null;}
    }
    public const string Entry="http://1.2.3.4/";
    [DllImport("iphlpapi.dll")] static extern uint GetBestInterface(uint destination,out uint index);
    // Check the OS route without opening a web connection or changing any routes.
    internal static bool UsesWifi(IPAddress[] ips,int wifiIndex,Func<IPAddress,int> best){
        var v4=ips.Where(ip=>ip.AddressFamily==AddressFamily.InterNetwork).ToArray();
        return wifiIndex>0 && v4.Length>0 && v4.All(ip=>SchoolLink.Usable(ip)&&best(ip)==wifiIndex);
    }
    public async Task<bool> BrowserRoute(CancellationToken cancel){
        try{
            string lease=RouteKey();
            var active=Current();
            if(lease==null||active==null||!active.Campus||cancel.IsCancellationRequested)return false;
            var nic=NetworkInterface.GetAllNetworkInterfaces().First(n=>Guid.Parse(n.Id)==id);
            int index=nic.GetIPProperties().GetIPv4Properties().Index;
            var task=WirelessDns.SystemLookup();
            if(await Task.WhenAny(task,Task.Delay(1850,cancel))!=task||cancel.IsCancellationRequested)return false;
            var result=await task;
            active=Current();
            return active!=null&&active.Campus&&lease==RouteKey()&&UsesWifi(result.IPs,index,ip=>{
                uint ix;
                return GetBestInterface(BitConverter.ToUInt32(ip.GetAddressBytes(),0),out ix)==0?(int)ix:-1;
            });
        }catch{return false;}
    }
    public Task<string> FindEntry(System.Threading.CancellationToken stop){
        var a=Current();
        var key=RouteKey();
        if(stop.IsCancellationRequested||a==null||!a.Campus||key==null)return Task.FromResult<string>(null);
        var nic=NetworkInterface.GetAllNetworkInterfaces().First(n=>Guid.Parse(n.Id)==id);
        return EntryPointFinder.Read(IPAddress.Parse(key.Split('|')[0]),nic.GetIPProperties().GetIPv4Properties().Index,stop);
    }
    public SchoolLink CreateLink(){
        var key=RouteKey();var connection=Current();
        if(key==null||connection==null||!connection.Campus)return null;
        var nic=NetworkInterface.GetAllNetworkInterfaces().First(n=>Guid.Parse(n.Id)==id);
        return new SchoolLink(IPAddress.Parse(key.Split('|')[0]),nic.GetIPProperties().GetIPv4Properties().Index,()=>{
            var c=Current();return c!=null&&c.Campus&&key==RouteKey();
        });
    }
    public Action LaunchPortal;
    public void Portal(){if(LaunchPortal!=null)LaunchPortal();else throw new InvalidOperationException();}
    internal static bool PublicProbe(IPAddress ip){
        if(!SchoolLink.Usable(ip))return false;
        var b=ip.GetAddressBytes();
        return b[0]!=10&&!(b[0]==172&&b[1]>=16&&b[1]<=31)&&!(b[0]==192&&b[1]==168)&&
            !(b[0]==100&&b[1]>=64&&b[1]<=127);
    }
    internal static async Task<IPAddress> ProbeAddress(Func<Task<IPAddress[]>> system,Func<Task<WirelessDns.Reply>> lease,Func<bool> current){
        if(!current())return null;
        IPAddress target=null;
        try{
            var lookup=system();
            if(await Task.WhenAny(lookup,Task.Delay(1900))==lookup)
                target=(await lookup).FirstOrDefault(PublicProbe);
        }catch(SocketException){}
        if(!current())return null;
        if(target!=null)return target;
        var local=await lease();
        return current()?local.IPs.FirstOrDefault(PublicProbe):null;
    }
    static async Task<bool> Https(string host,IPAddress address,int index,Func<bool> current){
        try{
            var target=await ProbeAddress(()=>Dns.GetHostAddressesAsync(host),()=>{
                if(!PortalProxy.Read().Eligible)return Task.FromResult(new WirelessDns.Reply());
                return LeaseDns.Lookup(address,index,WirelessDns.Dhcp(index,address),current,CancellationToken.None,host);
            },current);
            if(target==null||!current())return false;
            using(var tcp=new TcpClient(AddressFamily.InterNetwork)){
                tcp.Client.Bind(new IPEndPoint(address,0));
                tcp.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(index));
                var connect=tcp.ConnectAsync(target,443);
                if(await Task.WhenAny(connect,Task.Delay(2250))!=connect)return false;
                await connect;
                using(var tls=new SslStream(tcp.GetStream(),false)){
                    var auth=tls.AuthenticateAsClientAsync(host,null,System.Security.Authentication.SslProtocols.Tls12,false);
                    if(await Task.WhenAny(auth,Task.Delay(2500))!=auth)return false;
                    await auth;
                    return current()&&tls.IsAuthenticated&&tls.IsEncrypted;
                }
            }
        }catch{return false;}
    }
    public Task<bool> Internet(){return Task.Run(new Func<Task<bool>>(CheckInternet));}
    async Task<bool> CheckInternet(){
        try{
            var nic=NetworkInterface.GetAllNetworkInterfaces().First(n=>Guid.Parse(n.Id)==id);
            var prop=nic.GetIPProperties();
            if(!prop.GatewayAddresses.Any(a=>a.Address.AddressFamily==AddressFamily.InterNetwork))return false;
            var addr=prop.UnicastAddresses.Select(a=>a.Address).FirstOrDefault(a=>a.AddressFamily==AddressFamily.InterNetwork&&!a.ToString().StartsWith("169.254."));
            if(addr==null)return false;
            int index=prop.GetIPv4Properties().Index;
            string key=RouteKey();
            if(key==null||!key.StartsWith(addr+"|",StringComparison.Ordinal))return false;
            Func<bool> current=()=>{
                try{
                    if(handle==IntPtr.Zero||key!=RouteKey())return false;
                    var link=Current();return link!=null&&link.Campus;
                }catch{return false;}
            };
            var checks=await Task.WhenAll(Https(LeaseDns.Probe1,addr,index,current),Https(LeaseDns.Probe2,addr,index,current));
            return current()&&checks.Any(x=>x);
        }catch{return false;}
    }
}
