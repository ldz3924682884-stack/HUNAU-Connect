using System;
using System.Windows.Forms;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
class LocalTest {
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    [STAThread] public static void Main(){
        Bundle.Init();
        Bundle.Root=Path.GetFullPath("local-fixture");
        Application.EnableVisualStyles();
        using(var f=new Form()){
            f.Opacity=0;f.ShowInTaskbar=false;
            var timer=new Timer{Interval=70000};timer.Tick+=(s,e)=>Environment.Exit(2);timer.Start();
            f.Shown+=async(s,e)=>{
                try{await Test(f);Environment.ExitCode=0;}
                catch(Exception x){Console.WriteLine(x);Environment.ExitCode=1;}
                f.Close();
            };
            Application.Run(f);
        }
    }
    static int windowsQueries,schoolQueries,otherRequests,ssoQueries;
    const string login="https://auth.fixture.invalid/login?service=example";
    const string failedConnect="https://auth.fixture.invalid/reject-connect";
    const string schoolPage="https://auth.fixture.invalid/school";
    const string panelPage="https://auth.fixture.invalid/panel";
    const string innerPage="https://auth.fixture.invalid/inner";
    const string abort="https://auth.fixture.invalid/abort";
    const string formPage="https://auth.fixture.invalid/login?fresh=1";
    const string verifyPage="https://auth.fixture.invalid/verify";
    static int aborted,shownForms,submissions,seenVerify;
    public static string SimulateIssue(string pending){
        if(pending==abort){aborted++;return "ConnectionAborted";}
        return null;
    }
    public static void Stub(CoreWebView2 core){
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
        core.WebResourceRequested+=(sender,e)=>{
            if(e.Request.Uri==failedConnect)return; // Real WebView2 CONNECT to a loopback-only 503 fixture
            string body="";
            if(e.Request.Uri==login){
                ssoQueries++;
                e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("offline test")),503,"Unavailable","Content-Type: text/html\r\nCache-Control: no-store");
                return;
            }
            if(e.Request.Method=="POST")submissions++;
            if(e.Request.Uri==schoolPage||e.Request.Uri==innerPage){
                body="<meta charset='utf-8'><meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; form-action 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'\">"+
                     SchoolMarkup+"<script>window.clicks=0;document.addEventListener('submit',e=>{e.preventDefault();window.clicks++})</script>";
            }
            else if(e.Request.Uri==panelPage){
                body="<meta charset='utf-8'><iframe src='/inner' width='800' height='500'></iframe><script>window.clicks=0;window.onload=()=>{document.querySelector('iframe').contentDocument.addEventListener('submit',e=>{e.preventDefault();window.clicks++})}</script>";
            }
            else if(e.Request.Uri==abort){body="<html>interrupted</html>";}
            else if(e.Request.Uri==formPage||e.Request.Uri==verifyPage){
                shownForms++;
                bool verify=e.Request.Uri==verifyPage;
                if(verify)seenVerify++;
                body="<meta charset='utf-8'><meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; form-action 'none'; script-src 'unsafe-inline'\">"+
                    "<form method='post'><input name='username'><input type='password'>"+(verify?"<input name='captcha'>":"")+
                    "<button type='submit'>登录</button></form><script>window.clicks=0; document.forms[0].onsubmit=e=>{e.preventDefault();window.clicks++}</script>";
            }
            else if(e.Request.Uri==EntryPointFinder.WindowsCheck){windowsQueries++;body="Microsoft Connect Test";}
            else if(e.Request.Uri==Wifi.Entry){schoolQueries++;body="<html><body></body></html>";}
            else if(!e.Request.Uri.EndsWith("favicon.ico"))otherRequests++;
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body)),200,"OK","Content-Type: text/html\r\nCache-Control: no-store");
        };
    }
    static async Task EntryTests(){
        Check(EntryPointFinder.Parse("")==null,"empty response");
        Check(EntryPointFinder.Parse("HTTP/1.1 200 OK\r\n\r\nMicrosoft Connect Test")==null,"non-portal content");
        Check(EntryPointFinder.Parse("HTTP/1.1 302 Found\r\nLocation: https://sso.hunau.edu.cn/\r\n\r\n")=="https://sso.hunau.edu.cn/","school redirect");
        Check(EntryPointFinder.Parse("HTTP/1.1 200 OK\r\n\r\n<script>location.href='https://sso.hunau.edu.cn/'</script>")=="https://sso.hunau.edu.cn/","literal HTML jump");
        Check(EntryPointFinder.Parse("HTTP/1.1 302 Found\r\nLocation: https://sso.hunau.edu.cn.example.invalid/\r\n\r\n")==null,"foreign host");
        Check(EntryPointFinder.SchoolDestination("http://127.0.0.1/portal")==null&&EntryPointFinder.SchoolDestination("file:///bad")==null&&EntryPointFinder.SchoolDestination("https://user@hunau.edu.cn/")==null,"invalid destination rejection");
        bool end=false;
        using(var window=new PortalWindow(t=>Task.FromResult<string>(null),()=>true,note=>{if(note.Contains("两个入口"))end=true;})){
            window.StartPage();
            for(int i=0;i<150&&!end;i++)await Task.Delay(100);
            window.End();
            Check(end && windowsQueries==1 && schoolQueries==1 && otherRequests==0,"WebView empty response -> Windows page -> school -> stop");
        }
        Check(PortalWindow.Retriable(login,true,false,false,"ConnectionReset"),"retry interrupted GET");
        Check(!PortalWindow.Retriable(login,false,false,false,"ConnectionReset"),"unknown method blocked");
        Check(!PortalWindow.Retriable(login,true,true,false,"ConnectionAborted"),"no repeat after submission");
        Check(!PortalWindow.Retriable(login,true,false,true,"Timeout"),"no second retry");
        Check(!PortalWindow.Retriable(login,true,false,false,"CertificateExpired"),"no retry on failed certificate");
        Check(!PortalWindow.Retriable(login+"&ticket=dummy",true,false,false,"Timeout"),"no ticket replay");
        bool stopped=false;
        using(var window=new PortalWindow(t=>Task.FromResult(login),()=>true,note=>{if(note.Contains("未自动提交密码"))stopped=true;})){
            window.StartPage();
            for(int i=0;i<60&&!stopped;i++)await Task.Delay(100);
            window.End();
            Console.WriteLine("mock SSO requests: "+ssoQueries+"; trigger counts: "+windowsQueries+", "+schoolQueries);
            Check(stopped&&ssoQueries==2&&windowsQueries==1&&schoolQueries==1,"WebView login failure stays at SSO and stops after one retry");
        }
    }
    static async Task Until(Func<bool> ok){
        for(int i=0;i<130&&!ok();i++)await Task.Delay(60);
        if(!ok())throw new Exception("fixture timed out");
    }
    static async Task RecoveryTests(){
        Check(PortalWindow.Retriable(abort,true,false,false,"ConnectionAborted"),"abort eligible before login");
        Check(!PortalWindow.Retriable(abort+"?code=example",true,false,false,"ConnectionAborted")&&
            !PortalWindow.Retriable(abort+"?access_token=example",true,false,false,"Timeout"),"no OAuth code or token replay");
        Check(!PortalWindow.AwaitingDocument(true,0)&&!PortalWindow.AwaitingDocument(false,200)&&PortalWindow.AwaitingDocument(false,0),"watchdog leaves pages with headers or content alone");
        int entries=0,restarts=0;bool clicked=false;
        using(var window=new PortalWindow(t=>Task.FromResult(++entries==1?abort:formPage),()=>true,n=>{if(n.Contains("已点击登录"))clicked=true;})){
            window.StartWireless=()=>new SchoolLink(System.Net.IPAddress.Loopback,0,()=>true);
            window.PreferBrowser=t=>Task.FromResult(true);
            window.StartPage();
            await Until(()=>clicked);
            Check(entries==2&&aborted==1&&shownForms==1&&window.UsingLink,"simulated ConnectionAborted switches from browser to wireless and gets fresh entry");
            window.StartPage();await Task.Delay(280);
            Check(window.Submitted&&entries==2&&await window.FixtureCounter()=="1"&&submissions==0,"reopen after success cannot resubmit, dummy form click once");
            window.End();
        }
        entries=0;clicked=false;
        using(var window=new PortalWindow(t=>Task.FromResult(++entries<=2?abort:formPage),()=>true,n=>{if(n.Contains("已点击登录"))clicked=true;})){
            window.UserRetry=()=>restarts++;
            window.StartPage();
            await Until(()=>window.CanRestart);
            Check(window.ShowingFailure&&entries==2&&!window.Submitted,"two aborts stop on local retry panel with no submission");
            window.ClickRetry();
            await Until(()=>clicked);
            Check(restarts==1&&entries==3&&await window.FixtureCounter()=="1","manual retry gets a new entry and completes once");
            window.End();
        }
        entries=0;
        bool valid=true,waiting=false;
        using(var window=new PortalWindow(t=>{entries++;return Task.FromResult(abort);},()=>valid,n=>{if(n.Contains("重新获取一次")){waiting=true;valid=false;}})){
            window.StartPage();
            await Until(()=>waiting);await Task.Delay(450);
            Check(entries==1&&!window.Submitted,"network change during retry prevents a second entry");
            window.End();
        }
        entries=0;
        bool verify=false;
        using(var window=new PortalWindow(t=>{entries++;return Task.FromResult(verifyPage);},()=>true,n=>{if(n.Contains("验证码"))verify=true;})){
            window.StartPage();
            await Until(()=>verify);window.StartPage();await Task.Delay(280);
            Check(entries==1&&seenVerify==1&&!window.Submitted&&!window.CanRestart&&await window.FixtureCounter()=="0","verification stays interactive without auto-retry");
            window.End();
        }
    }
    static async Task ProxyRecovery(){
        Check(PortalWindow.TryFresh(failedConnect,true,false,false,"Unknown",true,false,0),"one new entry allowed on initial, confirmed unanswered GET");
        Check(!PortalWindow.TryFresh(failedConnect,false,false,false,"Unknown",true,false,0)&&
              !PortalWindow.TryFresh(failedConnect,true,false,true,"Unknown",true,false,0)&&
              !PortalWindow.TryFresh(failedConnect,true,true,false,"Unknown",true,false,0)&&
              !PortalWindow.TryFresh(failedConnect,true,false,false,"Unknown",false,false,0),"no fallback on POST, prior retry, submission, or unmanaged unknown path");
        Check(!PortalWindow.TryFresh(failedConnect,true,false,false,"Unknown",true,true,0)&&
              !PortalWindow.TryFresh(failedConnect,true,false,false,"Unknown",true,false,200)&&
              !PortalWindow.TryFresh(failedConnect+"?code=unused",true,false,false,"Unknown",true,false,0)&&
              !PortalWindow.TryFresh(failedConnect,true,false,false,"CertificateExpired",true,false,0),"no unknown retry after content, HTTP response, auth code or certificate failure");
        Check(PortalWindow.ErrorId("{\"type\":\"Document\",\"errorText\":\"net::ERR_TUNNEL_CONNECTION_FAILED\"}")=="ERR_TUNNEL_CONNECTION_FAILED"&&
            PortalWindow.ErrorId("{\"type\":\"Image\",\"errorText\":\"net::ERR_OTHER\"}")==null&&
            PortalWindow.ErrorId("{\"type\":\"Document\",\"errorText\":\"net::ERR_OTHER https://fixture.invalid/\"}")==null&&
            PortalWindow.ErrorId("{\"type\":\"Document\",\"canceled\":true,\"errorText\":\"net::ERR_ABORTED\"}")==null,
            "only diagnostic codes from failed document loads, never request text");
        int entries=0,chosen=0,first=SchoolLink.Requests;
        bool clicked=false,wireless=false,unknown=false,tunnelCode=false;
        using(var proxy=new System.Net.Sockets.TcpClient(System.Net.Sockets.AddressFamily.InterNetwork)){
            proxy.Client.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,0));
            int port=((System.Net.IPEndPoint)proxy.Client.LocalEndPoint).Port;
            using(var window=new PortalWindow(t=>Task.FromResult(++entries==1?failedConnect:formPage),()=>true,n=>{
                if(n.Contains("认证走无线网卡"))wireless=true;
                if(n.Contains("已点击登录"))clicked=true;
                if(n.Contains("Unknown"))unknown=true;
                if(n.Contains("ERR_TUNNEL_CONNECTION_FAILED"))tunnelCode=true;
                Console.WriteLine("fixture: "+n);
            })){
                window.StartWireless=()=>new SchoolLink(System.Net.IPAddress.Loopback,0,()=>true);
                window.ReadProxy=()=>PortalProxy.Parse(true,"127.0.0.1:"+port,"localhost;10.*","",false);
                window.PreferBrowser=t=>{chosen++;return Task.FromResult(true);};
                window.StartPage();
                await Until(()=>clicked||window.CanRestart);
                Check(wireless&&SchoolLink.Requests>first,"real WebView2 login reached WLAN mock even with manual proxy enabled");
                Check(tunnelCode,"WebView2 surfaces specific proxy tunnel error for failed CONNECT");
                Check(unknown&&clicked&&entries==2&&chosen==1&&!window.UsingLink&&window.CurrentPath.Contains("认证直连"),
                    "real failed CONNECT Unknown leads to a fresh entry on alternate route");
                Check(window.Submitted&&submissions==0&&await window.FixtureCounter()=="1","fresh local form handled once with no POST sent");
                window.End();
            }
        }
    }
    // Synthetic controls with the school's field names. No real page, scripts,
    // cookie values, OAuth parameters or user credentials are part of the fixture.
    const string SchoolMarkup=
        "<div style='display:none'><form id='loginways8' method='post'><input name='username'><input type='password' name='authcode'></form></div>"+
        "<form id='sms' style='display:none'><input type='text' name='authcode' placeholder='请输入六位数短信验证码'></form>"+
        "<form id='loginways8' class='otherways-login tabs-content type2' method='post' style='margin-left:1150px;width:450px'>"+
        "<p>密码登录</p><div class='login-input'><span><input type='text' name='username' class='email-username' placeholder='请输入邮箱/手机号/学工号'></span>"+
        "<span><input type='password' name='authcode' placeholder='请输入密码' autocomplete='off'></span>"+
        "<span class='mycode' style='display:none'><input type='text' class='captcha' name='verificationcode' placeholder='请输入验证码'></span></div>"+
        "<button class='exeActionBtn ie8borderraidus'>登 录</button><p><a class='forgetPassword'>忘记密码</a></p></form>";
    static async Task SchoolChecks(CoreWebView2 core,string mock){
        string render="document.body.innerHTML="+new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(SchoolMarkup)+
            ";window.f=document.forms[2];window.u=f.elements.username;window.p=f.elements.authcode;window.btn=f.querySelector('button');"+
            "window.clicks=0;window.changes=0;f.addEventListener('submit',e=>{e.preventDefault();window.clicks++});"+
            "p.addEventListener('input',()=>window.changes++);window.scrollTo(0,0);";
        string run=mock+"(['dummy','offline-only-test'])";
        await core.ExecuteScriptAsync(render);
        Check(await core.ExecuteScriptAsync(mock+"(null)")=="\"ready\"","HUNAU visible password form among duplicate IDs, hidden OTP and template");
        Check(await core.ExecuteScriptAsync(run)=="\"sent\"","HUNAU form activates exeActionBtn");
        Check(await core.ExecuteScriptAsync("u.value==='dummy'&&p.value==='offline-only-test'&&window.changes===1&&window.clicks===1&&document.forms[0].elements.authcode.value===''&&document.forms[1].elements.authcode.value===''&&f.elements.verificationcode.value===''")=="true","only active username and masked password filled");
        Check(await core.ExecuteScriptAsync("p.getBoundingClientRect().right<=innerWidth+1")=="true","cropped password brought into view");
        Check(await core.ExecuteScriptAsync(run)=="\"occupied\""&&await core.ExecuteScriptAsync("window.clicks===1&&window.changes===1")=="true","never overwrite an existing password or resubmit");
        await core.ExecuteScriptAsync(render+"btn.remove()");
        Check(await core.ExecuteScriptAsync(mock+"(null)")=="\"fillable\""&&await core.ExecuteScriptAsync(run)=="\"filled\""&&
            await core.ExecuteScriptAsync("p.value==='offline-only-test'&&window.clicks===0")=="true","fill verified school pair without depending on a button");
        await core.ExecuteScriptAsync(render+"f.appendChild(btn.cloneNode(true))");
        Check(await core.ExecuteScriptAsync(run)=="\"filled\""&&await core.ExecuteScriptAsync("window.clicks===0")=="true","ambiguous submit buttons never clicked");
        await core.ExecuteScriptAsync(render+"f.querySelector('.mycode').style.display='block'");
        Check(await core.ExecuteScriptAsync(run)=="\"filledVerify\""&&await core.ExecuteScriptAsync("p.value==='offline-only-test'&&!f.elements.verificationcode.value&&window.clicks===0")=="true","visible captcha pauses after password, captcha left empty");
        await core.ExecuteScriptAsync(render+"u.value='someone-else'");
        Check(await core.ExecuteScriptAsync(run)=="\"occupied\""&&await core.ExecuteScriptAsync("!p.value&&window.clicks===0")=="true","different username never gets stored password");
        await core.ExecuteScriptAsync(render+"p.type='text';p.placeholder='请输入六位数短信验证码'");
        Check(await core.ExecuteScriptAsync(run)=="\"noPassword\""&&await core.ExecuteScriptAsync("!p.value&&!u.value")=="true","authcode text input cannot receive password");
        await core.ExecuteScriptAsync(render+"f.method='get'");
        Check(await core.ExecuteScriptAsync(run)=="\"unsafe\""&&await core.ExecuteScriptAsync("!p.value&&!u.value")=="true","reject password in GET form");
        await core.ExecuteScriptAsync(render+"btn.formAction='https://other.invalid/'");
        Check(await core.ExecuteScriptAsync(run)=="\"unsafe\""&&await core.ExecuteScriptAsync("!p.value&&!u.value")=="true","foreign submit override never filled");
        await core.ExecuteScriptAsync(render+"document.forms[0].parentElement.style.display='block'");
        Check(await core.ExecuteScriptAsync(run)=="\"multiple\""&&await core.ExecuteScriptAsync("!p.value")=="true","two active password panels require manual choice");
        await core.ExecuteScriptAsync(render+"u.addEventListener('input',()=>{p.type='text'})");
        Check(await core.ExecuteScriptAsync(run)=="\"changed\""&&await core.ExecuteScriptAsync("!p.value")=="true","masked field type rechecked after username events");
        await core.ExecuteScriptAsync(render+"u.value='dummy';u.readOnly=true");
        Check(await core.ExecuteScriptAsync(run)=="\"sent\""&&await core.ExecuteScriptAsync("p.value==='offline-only-test'&&window.clicks===1")=="true","prefilled matching username needs password only");
    }
    static async Task SchoolIntegration(){
        foreach(string page in new[]{schoolPage,panelPage}){
            bool clicked=false;string last="";
            using(var window=new PortalWindow(t=>Task.FromResult(page),()=>true,n=>{last=n;if(n.Contains("已点击登录"))clicked=true;})){
                window.StartPage();
                try{
                    await Until(()=>clicked);
                    Check(await window.FixtureCounter()=="1"&&window.Submitted&&submissions==0,
                        page==schoolPage?"school password login end to end, one click, no outgoing POST":"same-origin SSO iframe one click, no outgoing POST");
                }catch{Console.WriteLine("fixture stop state: "+last);throw;}
                finally{window.End();}
            }
        }
    }
    static async Task Test(Form f){
        var packed=Account.Pack("dummy","offline-only-test");
        var fields=Account.Unpack(packed);
        Check(fields!=null&&fields[0]=="dummy"&&fields[1]=="offline-only-test","DPAPI round trip");
        packed[packed.Length-1]^=1;Check(Account.Unpack(packed)==null,"tamper rejection");
        Check(PortalWindow.Trusted("https://sso.hunau.edu.cn/")&&!PortalWindow.Trusted("http://sso.hunau.edu.cn/")&&!PortalWindow.Trusted("https://sso.hunau.edu.cn.example.invalid")&&!PortalWindow.Trusted("http://1.2.3.4/")&&!PortalWindow.Trusted("https://a@sso.hunau.edu.cn/"),"HTTPS exact origin");
        PortalWindow.Loader();
        var b=new WebView2{Dock=DockStyle.Fill};f.Controls.Add(b);
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Bundle.Root,"testprofile"));
        await b.EnsureCoreWebView2Async(env);
        var core=b.CoreWebView2;
        var folder=Directory.CreateDirectory(Path.Combine(Bundle.Root,"page")).FullName;
        File.WriteAllText(Path.Combine(folder,"form.html"),"<meta charset='utf-8'><meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; form-action 'none'; style-src 'unsafe-inline'\"><form method='post'><input name='username'><input type='password'><button type='submit'>登录</button></form>");
        core.SetVirtualHostNameToFolderMapping("fixture.invalid",folder,CoreWebView2HostResourceAccessKind.DenyCors);
        var nav=new TaskCompletionSource<bool>();core.NavigationCompleted+=(s,e)=>nav.TrySetResult(e.IsSuccess);
        core.Navigate("https://fixture.invalid/form.html");Check(await nav.Task,"local mock page");
        string prod=Bundle.Text("signin.js");
        Check(await core.ExecuteScriptAsync(prod+"(['dummy','offline-only-test'])")=="\"origin\"","no untrusted autofill");
        string mock=prod.Replace("https://sso.hunau.edu.cn","https://fixture.invalid");
        await core.ExecuteScriptAsync("window.clicks=0;document.forms[0].onsubmit=e=>{e.preventDefault();window.clicks++}");
        Check(await core.ExecuteScriptAsync(mock+"(null)")=="\"ready\"","standard login form recognized");
        await core.ExecuteScriptAsync("document.forms[0].action='https://elsewhere.invalid/'");
        Check(await core.ExecuteScriptAsync(mock+"(null)")=="\"unsafe\"","reject cross-origin action");
        await core.ExecuteScriptAsync("document.forms[0].action='/login';document.forms[0].insertAdjacentHTML('beforeend','<input name=captcha>')");
        Check(await core.ExecuteScriptAsync(mock+"(null)")=="\"verify\"","pause for verification");
        await core.ExecuteScriptAsync("document.querySelector('[name=captcha]').remove()");
        Check(await core.ExecuteScriptAsync(mock+"(['dummy','offline-only-test'])")=="\"sent\"","login clicked");
        Check(await core.ExecuteScriptAsync("window.clicks===1&&document.forms[0].elements[0].value==='dummy'&&document.forms[0].elements[1].value==='offline-only-test'")=="true","field values and exactly one submission");
        await SchoolChecks(core,mock);
        b.Dispose();
        await LeaseDnsTest.Run();await RouteTest.Run(f);await EntryTests();await RecoveryTests();await ProxyRecovery();await SchoolIntegration();
    }
}
