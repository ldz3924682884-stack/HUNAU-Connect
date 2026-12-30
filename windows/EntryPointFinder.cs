using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

// No cookies, credentials, DNS lookups or automatic redirects in the initial WLAN request.
static class EntryPointFinder {
    public const string WindowsCheck="http://www.msftconnecttest.com/connecttest.txt";
    public static string SchoolDestination(string value){
        Uri to;
        if(string.IsNullOrWhiteSpace(value)||value.Length>4096||value.IndexOf('\\')>=0||
            !Uri.TryCreate(value,UriKind.Absolute,out to)||to.UserInfo!=""||!to.IsDefaultPort||
            !(to.Scheme=="http"||to.Scheme=="https"))return null;
        if(to.Host.EndsWith(".hunau.edu.cn",StringComparison.OrdinalIgnoreCase)||to.Host=="hunau.edu.cn")return to.AbsoluteUri;
        // A local wireless gateway can serve a landing page, never a credential destination.
        IPAddress ip;
        if(!IPAddress.TryParse(to.Host,out ip)||ip.AddressFamily!=AddressFamily.InterNetwork)return null;
        byte[] b=ip.GetAddressBytes();
        bool local=b[0]==10||(b[0]==172&&b[1]>=16&&b[1]<=31)||(b[0]==192&&b[1]==168);
        if(local&&Regex.IsMatch(to.AbsolutePath,@"^/(eportal|portal|login)(/|[.]|$)",RegexOptions.IgnoreCase))return to.AbsoluteUri;
        return null;
    }
    public static string Parse(string data){
        int split=data.IndexOf("\r\n\r\n",StringComparison.Ordinal);
        if(split<0||data.Length>32768)return null;
        var headers=data.Substring(0,split).Split(new[]{"\r\n"},StringSplitOptions.None);
        if(Regex.IsMatch(headers[0],@"^HTTP/1\.[01] 30[12378]( |$)")){
            foreach(var line in headers)
                if(line.StartsWith("Location:",StringComparison.OrdinalIgnoreCase))
                    return SchoolDestination(line.Substring(9).Trim());
        }
        if(Regex.IsMatch(headers[0],@"^HTTP/1\.[01] 200( |$)")){
            // Only literal redirects; never evaluate HTML from the unauthenticated entry.
            var match=Regex.Match(data.Substring(split+4),@"(?:location(?:\.href)?\s*=|location\.replace\s*\(|url\s*=)\s*['""]?(https?://[^'""<>\s)]+)",RegexOptions.IgnoreCase);
            if(match.Success)return SchoolDestination(WebUtility.HtmlDecode(match.Groups[1].Value));
        }
        return null;
    }
    public static async Task<string> Read(IPAddress source,int index,CancellationToken stop){
        try{
            using(var client=new TcpClient(AddressFamily.InterNetwork))
            using(var cutoff=CancellationTokenSource.CreateLinkedTokenSource(stop))
            using(cutoff.Token.Register(()=>client.Close())){
                cutoff.CancelAfter(4200);
                client.Client.Bind(new IPEndPoint(source,0));
                client.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(index));
                await client.ConnectAsync(IPAddress.Parse("1.2.3.4"),80).ConfigureAwait(false);
                byte[] query=Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: 1.2.3.4\r\nConnection: close\r\nAccept: text/html\r\nAccept-Encoding: identity\r\n\r\n");
                var stream=client.GetStream();
                await stream.WriteAsync(query,0,query.Length).ConfigureAwait(false);
                byte[] buf=new byte[32768];int offset=0;
                while(offset<buf.Length && !cutoff.IsCancellationRequested){
                    int n=await stream.ReadAsync(buf,offset,buf.Length-offset).ConfigureAwait(false);
                    if(n==0)break;
                    offset+=n;
                    var part=Encoding.ASCII.GetString(buf,0,offset);
                    if(part.IndexOf("\r\n\r\n",StringComparison.Ordinal)>=0&&part.StartsWith("HTTP/1.")&&part.Length>10&&part[9]=='3')break;
                }
                return Parse(Encoding.ASCII.GetString(buf,0,offset));
            }
        }catch{return null;}
    }
}
