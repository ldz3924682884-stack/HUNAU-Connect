using System;
using System.IO;
using System.Drawing;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

class PortalWindow:Form {
    WebView2 browser;
    CoreWebView2 activeCore;
    CoreWebView2DevToolsProtocolEventReceiver errors;
    string transportError;
    // Only accept browser error identifiers. Never log requests, cookies or URLs.
    internal static string ErrorId(string json){
        if(String.IsNullOrEmpty(json)||json.Length>4096)return null;
        try{
            var map=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(json);
            object type,text,cancelled;
            if(!map.TryGetValue("type",out type)||!Object.Equals(type,"Document")||
                (map.TryGetValue("canceled",out cancelled)&&Object.Equals(cancelled,true))||
                !map.TryGetValue("errorText",out text))return null;
            var match=System.Text.RegularExpressions.Regex.Match(text as string??"", @"\Anet::(ERR_[A-Z0-9_]{2,64})\z");
            return match.Success?match.Groups[1].Value:null;
        }catch{return null;}
    }
    async Task ObserveFailures(CoreWebView2 core){
        try{
            var events=core.GetDevToolsProtocolEventReceiver("Network.loadingFailed");
            errors=events;
            events.DevToolsProtocolEventReceived+=(sender,e)=>{
                if(errors!=events||activeCore!=core||submitted||halted||pendingUrl==null||seenLoginPage)return;
                var id=ErrorId(e.ParameterObjectAsJson);
                if(id!=null)transportError=id;
            };
            await core.CallDevToolsProtocolMethodAsync("Network.enable","{\"maxPostDataSize\":0,\"maxResourceBufferSize\":0,\"maxTotalBufferSize\":0}");
        }catch{if(activeCore==core)errors=null;}
    }
    async Task StopObserving(CoreWebView2 core){
        if(errors==null)return;
        errors=null;transportError=null;
        try{await core.CallDevToolsProtocolMethodAsync("Network.disable","{}");}catch{}
    }
    readonly Panel failure=new Panel{Dock=DockStyle.Fill,BackColor=Color.White,Visible=false};
    readonly Label explanation=new Label{AutoSize=false,TextAlign=ContentAlignment.MiddleCenter,ForeColor=Color.FromArgb(26,54,83)};
    readonly Button again=new Button{Text="重新获取认证入口",Width=236,Height=52,BackColor=Color.FromArgb(9,91,157),ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
    readonly Label status=new Label();
    readonly Func<bool> allowed;
    readonly Action<string> report;
    static bool initialized;
    int serial,stage;
    ulong navigation;
    bool exhausted,halted;
    SchoolLink wifiLink;
    public Func<SchoolLink> StartWireless;
    public Func<CancellationToken,Task<bool>> PreferBrowser;
    public Action UserRetry;
    bool useBrowser,receivedContent,canRestart,unsafeRequest,waitingRetry;
    int responseStatus;
    PortalProxy route=PortalProxy.Native;
    string PathName{get{
        if(wifiLink!=null)return route.Local?"本机代理开启 · 认证走无线网卡":"无线网卡";
        if(useBrowser)return route.Local?"本机代理开启 · 认证直连":"浏览器直连";
        return String.IsNullOrEmpty(route.Label)?"系统网络":route.Label;
    }}
#if LOCAL_FIXTURE
    internal Func<PortalProxy> ReadProxy=()=>PortalProxy.Plain;
    internal string CurrentPath{get{return PathName;}}
#else
    readonly Func<PortalProxy> ReadProxy=PortalProxy.Read;
#endif
#if LOCAL_FIXTURE
    internal bool CanRestart{get{return canRestart;}}
    internal bool Submitted{get{return submitted;}}
    internal bool UsingLink{get{return wifiLink!=null;}}
    internal bool ShowingFailure{get{return failure.Visible&&again.Visible;}}
    internal void ClickRetry(){again.PerformClick();}
    internal Task<string> FixtureCounter(){return activeCore.ExecuteScriptAsync("window.clicks");}
#endif
    readonly Func<CancellationToken,Task<string>> findEntry;
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    bool entered,switched,submitted,fillAttempted,stopping,loading,started;
    bool reachedSso,seenLoginPage,readRequest,retried;
    string pendingUrl,heading,previousFailure;
    public static bool Retriable(string url,bool confirmedRead,bool attempted,bool used,string issue){
        if(!confirmedRead||attempted||used||!SafeLoginUrl(url))return false;
        switch(issue){
            case "ConnectionAborted":case "ConnectionReset":case "Disconnected":
            case "ServerUnreachable":case "CannotConnect":case "HostNameNotResolved":
            case "ErrorHttpInvalidServerResponse":case "Timeout":case "UnexpectedError":case "HTTP 502":case "HTTP 503":case "HTTP 504":return true;
            default:return false;
        }
    }
    static bool SafeLoginUrl(string url){
        if(!Trusted(url))return false;
        var target=new Uri(url);
        if(target.Fragment!=""||System.Text.RegularExpressions.Regex.IsMatch(
            Uri.UnescapeDataString(target.Query),@"[?&](ticket|token|code|access_token|id_token|password|assertion|SAMLResponse|sessionid)=",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase))return false;
        if(System.Text.RegularExpressions.Regex.IsMatch(target.AbsolutePath,@"logout|callback|signout|reset|delete|revoke",System.Text.RegularExpressions.RegexOptions.IgnoreCase))return false;
        return true;
    }
#if LOCAL_FIXTURE
    readonly string script=Bundle.Text("signin.js").Replace("https://sso.hunau.edu.cn","https://auth.fixture.invalid");
#else
    readonly string script=Bundle.Text("signin.js");
#endif
    public static bool Trusted(string url){
#if LOCAL_FIXTURE
        if(url!=null&&url.StartsWith("https://auth.fixture.invalid/",StringComparison.Ordinal))return true;
#endif
        Uri u;return Uri.TryCreate(url,UriKind.Absolute,out u)&&u.Scheme=="https"&&
          u.IsDefaultPort&&u.UserInfo==""&&u.Host.Equals("sso.hunau.edu.cn",StringComparison.OrdinalIgnoreCase);
    }
    public static void Loader(){
        if(!initialized){CoreWebView2Environment.SetLoaderDllFolderPath(Bundle.Loader());initialized=true;}
    }
    public PortalWindow(Func<CancellationToken,Task<string>> finder,Func<bool> usable,Action<string> notify){
        allowed=usable;report=notify;findEntry=finder;
        Text="HUNAU  ·  校园网认证";StartPosition=FormStartPosition.CenterScreen;
        Width=Math.Min(Screen.PrimaryScreen.WorkingArea.Width,1080);
        Height=Math.Min(Screen.PrimaryScreen.WorkingArea.Height,780);
        MinimumSize=new Size(480,360);
        explanation.Font=new Font("Microsoft YaHei UI",12f);
        again.Font=new Font("Microsoft YaHei UI",11f,FontStyle.Bold);
        again.FlatAppearance.BorderSize=0;
        again.Click+=(s,e)=>StartPage();
        failure.Controls.Add(explanation);failure.Controls.Add(again);
        failure.Resize+=(s,e)=>LayoutFailure();
        status.Dock=DockStyle.Top;status.Height=70;status.Padding=new Padding(14,4,14,4);
        status.BackColor=Color.FromArgb(224,240,255);status.ForeColor=Color.FromArgb(14,52,86);
        status.Font=new Font("Microsoft YaHei UI",10f);status.TextAlign=ContentAlignment.MiddleLeft;
        status.Text="正在启动内置浏览器…";
        Controls.Add(failure);Controls.Add(status);
        FormClosing+=(s,e)=>{if(!stopping){e.Cancel=true;Hide();}};
    }
    void LayoutFailure(){
        int w=failure.ClientSize.Width,h=failure.ClientSize.Height;
        int y=Math.Max(0,(h-200)/2);
        explanation.SetBounds(15,y,Math.Max(1,w-30),132);
        again.Location=new Point((w-again.Width)/2,y+143);
    }
    bool Active(){try{return !stopping&&!IsDisposed&&allowed();}catch{return false;}}
    public void End(){if(stopping)return;stopping=true;serial++;stop.Cancel();DropBrowser();Close();Dispose();stop.Dispose();}
    void DropBrowser(){
        activeCore=null;navigation=0;errors=null;transportError=null;
        if(browser!=null){Controls.Remove(browser);browser.Dispose();browser=null;}
        if(wifiLink!=null){wifiLink.Dispose();wifiLink=null;}
    }
    void ShowFailure(string msg,bool retry){
        canRestart=retry&&!seenLoginPage&&!submitted&&!unsafeRequest&&!halted;
        report(msg);
        status.Text=(String.IsNullOrEmpty(heading)?"HUNAU":heading)+"   ·   "+
            (previousFailure??(canRestart?"可重新获取认证入口":"本次自动登录已停止"));
        if(browser!=null)browser.Visible=false;
        explanation.Text=msg;
        again.Visible=canRestart;
        failure.Visible=true;
        LayoutFailure();
    }
    void Note(string msg){
        if(stopping||IsDisposed)return;
        status.Text=(String.IsNullOrEmpty(heading)?"":heading+"    ·    ")+msg;
        report(msg);
    }
    public async void StartPage(){
        if(!Active())return;
#if LOCAL_FIXTURE
        Opacity=0;ShowInTaskbar=false;
#endif
        if(!Visible)Show();
        WindowState=FormWindowState.Normal;Activate();
        if(loading||waitingRetry||submitted||halted||seenLoginPage)return;
        if(started&&!canRestart)return;
        if(canRestart&&UserRetry!=null)UserRetry();
        retried=false;previousFailure=null;
        await OpenEntry(false);
    }
    async Task OpenEntry(bool alternate){
        if(!Active()||halted||seenLoginPage||submitted||unsafeRequest)return;
        var run=++serial;
        loading=true;started=true;canRestart=false;
        stage=0;exhausted=false;entered=false;reachedSso=false;readRequest=false;
        heading=pendingUrl=null;navigation=0;receivedContent=false;responseStatus=0;
        failure.Visible=false;
        try{
            Note(alternate?"正在重新获取学校认证入口…":"正在检查学校登录页的网络路径…");
            Loader();
            PortalProxy next=StartWireless==null?PortalProxy.Native:ReadProxy();
            bool eligible=next.Eligible;
            bool chooseFirstWireless=next.Local&&(!alternate||wifiLink==null);
            bool direct=eligible&&!chooseFirstWireless&&PreferBrowser!=null&&await PreferBrowser(stop.Token);
            if(!Valid(run)||submitted||seenLoginPage)return;
            bool wireless=eligible&&(!direct||(alternate&&useBrowser));
            // Keep cookies on same-path retries. Separate profiles allow distinct
            // browser arguments when a verified GET fails before a login page.
            if(browser!=null&&(activeCore==null||wireless!=(wifiLink!=null)||!next.Same(route)))DropBrowser();
            route=next;
            useBrowser=direct&&!wireless;
            if(browser==null){
                if(wireless){
                    try{wifiLink=StartWireless();}catch{wifiLink=null;}
                    if(wifiLink==null){
                        ShowFailure("校园网连接尚未就绪，无法建立无线连接。未提交密码。",true);
                        return;
                    }
                }
                string args=route.Arguments(wifiLink);
#if LOCAL_FIXTURE
                args+=" --host-resolver-rules=\"MAP * ~NOTFOUND, EXCLUDE 127.0.0.1\" --disable-background-networking";
                if(!route.Local&&wifiLink==null)args+=" --no-proxy-server";
#endif
                var options=args==""?null:new CoreWebView2EnvironmentOptions(args);
                string profile=wifiLink!=null?"SchoolBrowser":route.Local?"PortalBrowser":"Browser";
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Bundle.Root,profile),options);
                if(!Valid(run))return;
                browser=new WebView2{Dock=DockStyle.Fill};
                Controls.Add(browser);browser.BringToFront();
                await browser.EnsureCoreWebView2Async(env);
                if(!Valid(run))return;
                activeCore=browser.CoreWebView2;
                Configure(activeCore);
                await ObserveFailures(activeCore);
                if(!Valid(run))return;
            }
            browser.Visible=true;
            Note("正在向学校获取认证入口（"+PathName+"）。");
            string entry=null;
            try{entry=await findEntry(stop.Token);}catch{}
            if(!Valid(run)||submitted||seenLoginPage||reachedSso)return;
            if(!String.IsNullOrEmpty(entry))activeCore.Navigate(entry);
            else await NextEntry(run,"学校入口没有返回可用跳转");
        }catch{
            if(Valid(run)){DropBrowser();ShowFailure("未能打开认证窗口，未提交密码。",true);}
        }finally{loading=false;}
    }
    void Configure(CoreWebView2 core){
#if LOCAL_FIXTURE
        LocalTest.Stub(core);
#endif
        core.Settings.IsPasswordAutosaveEnabled=false;
        core.Settings.IsGeneralAutofillEnabled=false;
        core.Settings.AreDevToolsEnabled=false;
        core.Settings.IsWebMessageEnabled=false;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsBuiltInErrorPageEnabled=false;
        core.DownloadStarting+=(s,e)=>e.Cancel=true;
        core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.ServerCertificateErrorDetected+=(s,e)=>{
            e.Action=CoreWebView2ServerCertificateErrorAction.Cancel;
            if(core!=activeCore||stopping||!Trusted(e.RequestUri))return;
            HaltCertificate();
        };
        core.AddWebResourceRequestedFilter("https://sso.hunau.edu.cn/*",CoreWebView2WebResourceContext.Document);
#if LOCAL_FIXTURE
        core.AddWebResourceRequestedFilter("https://auth.fixture.invalid/*",CoreWebView2WebResourceContext.Document);
#endif
        core.WebResourceRequested+=(s,e)=>{
            if(core!=activeCore||pendingUrl==null||e.ResourceContext!=CoreWebView2WebResourceContext.Document||e.Request.Uri!=pendingUrl)return;
            readRequest=String.Equals(e.Request.Method,"GET",StringComparison.Ordinal);
            if(!readRequest)unsafeRequest=true;
        };
        core.WebResourceResponseReceived+=(s,e)=>{
            if(core!=activeCore||pendingUrl==null||e.Request.Uri!=pendingUrl)return;
            if(e.Response!=null)responseStatus=e.Response.StatusCode;
        };
        core.ContentLoading+=(s,e)=>{
            if(core==activeCore&&e.NavigationId==navigation&&!e.IsErrorPage)receivedContent=true;
        };
        core.NewWindowRequested+=(s,e)=>{e.Handled=true;if(core==activeCore&&Active()&&!halted&&Trusted(e.Uri))core.Navigate(e.Uri);};
        core.NavigationStarting+=(s,e)=>{
            Uri uri;
            if(core!=activeCore||!Active()||halted||canRestart||!Uri.TryCreate(e.Uri,UriKind.Absolute,out uri)||
                (uri.Scheme!="http"&&uri.Scheme!="https")||uri.UserInfo!=""){e.Cancel=true;return;}
            navigation=e.NavigationId;serial++;readRequest=false;receivedContent=false;responseStatus=0;transportError=null;
            heading=uri.Scheme+"://"+uri.Authority;
            pendingUrl=Trusted(e.Uri)?e.Uri:null;
            if(pendingUrl!=null){reachedSso=true;report("正在请求统一认证页（"+PathName+"）。");}
            status.Text=heading+"   ·   "+(pendingUrl!=null?PathName+"，等待学校响应…":"正在加载…");
            if(!submitted&&!fillAttempted&&!halted){
                if(pendingUrl!=null)WatchSso(serial);
                else if(!reachedSso)WatchEntry(serial,e.Uri);
            }
        };
        core.NavigationCompleted+=(s,e)=>{if(core==activeCore)Complete(s,e);};
    }
    void HaltCertificate(){
        halted=true;serial++;navigation=0;pendingUrl=null;
        ShowFailure("证书校验失败，已停止自动登录。",false);
    }
    bool Valid(int turn){return turn==serial&&!halted&&Active();}
    internal static bool AwaitingDocument(bool loadingContent,int status){
        return !loadingContent&&status==0;
    }
    async void WatchSso(int turn){
        try{
            await Task.Delay(20000,stop.Token);
            if(!Valid(turn)||submitted||pendingUrl==null)return;
            // An image or script may still be pending after a document arrived.
            // Leave a loaded page alone. The overall login timer remains active.
            if(!AwaitingDocument(receivedContent,responseStatus)){
                Note("学校页面已有响应，正在等待加载完成。");return;
            }
            navigation=0;
            activeCore.Stop();
            await SsoFailure(turn,"Timeout");
        }catch(OperationCanceledException){}catch{if(Valid(turn))Note("登录页等待中断。");}
    }
    internal static bool TryFresh(string target,bool read,bool attempted,bool used,string issue,bool customRoute,bool content,int status){
        // A failed CONNECT can surface as Unknown. Only a confirmed, unanswered
        // initial login GET on an eligible route can take the alternate path.
        if(issue=="Unknown"&&customRoute&&AwaitingDocument(content,status))issue="ServerUnreachable";
        return Retriable(target,read,attempted,used,issue);
    }
    async Task SsoFailure(int turn,string issue){
        if(!Valid(turn)||submitted)return;
        var target=pendingUrl;
        if(issue=="Unknown"&&transportError==null){
            await Task.Delay(90);
            if(!Valid(turn)||submitted||target!=pendingUrl)return;
        }
        string code=transportError;
        if(code!=null&&code.StartsWith("ERR_CERT_",StringComparison.Ordinal)){HaltCertificate();return;}
        if(code!=null&&(code.StartsWith("ERR_BLOCKED_",StringComparison.Ordinal)||
            code.StartsWith("ERR_SSL_",StringComparison.Ordinal)||code=="ERR_ACCESS_DENIED")){
            halted=true;navigation=0;pendingUrl=null;
            ShowFailure("浏览器拒绝了连接（"+code+"），已停止自动登录。",false);return;
        }
        string detail=code??issue;
        bool retry=TryFresh(target,readRequest,seenLoginPage||submitted||unsafeRequest,retried,issue,
            wifiLink!=null||useBrowser,receivedContent,responseStatus);
        // This button starts a new entry lookup. It never navigates to the failed URL.
        bool allowFresh=target!=null&&SafeLoginUrl(target);
        pendingUrl=null;navigation=0;
        string phase=responseStatus>0?"已收到 HTTP "+responseStatus:receivedContent?"已开始加载正文":"未确认网页响应";
        string path=wifiLink!=null?wifiLink.Result:PathName;
        if(wifiLink!=null&&path=="未收到登录站点连接")path="无线网卡转发未收到浏览器请求";
        if(retry){
            retried=true;waitingRetry=true;
            previousFailure="首次请求未完成（"+detail+"），已重试";
            Note("登录页中断（"+issue+(code==null?"":" / "+code)+"），将重新获取一次学校入口。");
            try{
#if LOCAL_FIXTURE
                await Task.Delay(150,stop.Token);
#else
                await Task.Delay(1800,stop.Token);
#endif
            }catch(OperationCanceledException){return;}finally{waitingRetry=false;}
            if(!Valid(turn)||submitted||seenLoginPage||unsafeRequest)return;
            await OpenEntry(true);
        }else{
            if(seenLoginPage){ShowFailure("页面跳转中断（"+issue+"），已停止自动重试。",false);return;}
            string cause=detail=="Unknown"&&AwaitingDocument(receivedContent,responseStatus)?"未收到有效网页":"登录页加载中断（"+detail+"）";
            string summary=path.StartsWith("DNS ")?path:cause+"。"+path+(issue=="Unknown"&&phase=="未确认网页响应"?"":"，"+phase);
            ShowFailure(summary+"。未自动提交密码。",allowFresh);
        }
    }
    static bool Trigger(string url){return url==Wifi.Entry||url==EntryPointFinder.WindowsCheck;}
    async void WatchEntry(int turn,string url){
        try{
            await Task.Delay(Trigger(url)?6500:11000);
            if(Valid(turn)&&!submitted)await NextEntry(turn,"等待页面响应超时");
        }catch{}
    }
    async Task NextEntry(int turn,string reason){
        if(!Valid(turn)||submitted||reachedSso)return;
        int state=++serial;navigation=0;
        if(stage>=2){
            exhausted=true;
            ShowFailure(reason+"。两个入口均未到达认证页。未提交密码。",true);
            return;
        }
        stage++;
        Note(reason+(stage==1?"，改用 Windows 联网检测入口。":"，再尝试学校网页入口。"));
        await Task.Delay(450);
        if(Valid(state)&&!submitted&&!reachedSso)browser.CoreWebView2.Navigate(stage==1?EntryPointFinder.WindowsCheck:Wifi.Entry);
    }
    async void Complete(object sender,CoreWebView2NavigationCompletedEventArgs e){
        if(e.NavigationId!=navigation||exhausted||halted||!Active()||canRestart)return;
        var turn=++serial;
        try{
            if(!Valid(turn))return;
            var core=browser.CoreWebView2;
#if LOCAL_FIXTURE
            string injected=LocalTest.SimulateIssue(pendingUrl);
            if(injected!=null){await SsoFailure(turn,injected);return;}
#endif
            if(!e.IsSuccess||e.HttpStatusCode>=400){
                string issue=e.HttpStatusCode>=400?"HTTP "+e.HttpStatusCode:e.WebErrorStatus.ToString();
                if(e.WebErrorStatus.ToString().Contains("Certificate")){
                    HaltCertificate();return;
                }
                if(submitted)ShowFailure("登录后的页面加载失败（"+issue+"），未重发账号密码。",false);
                else if(fillAttempted)ShowFailure("学校页面加载中断，未重复填写或提交。",false);
                else if(reachedSso)await SsoFailure(turn,issue);
                else await NextEntry(turn,"加载失败 ("+issue+")");
                return;
            }
            pendingUrl=null;
            if(submitted){Note("本次已尝试登录。如页面要求二次验证，请在此完成。");return;}
            if(fillAttempted){Note("页面已切换，本次不会重复填入密码。");return;}
            if(!Trusted(core.Source)){
                Note("正在等待学校统一认证跳转。此页不会自动填写密码。");
                if(!entered){
                    for(int t=0;t<6&&Valid(turn);t++){
                        var target=await core.ExecuteScriptAsync("(()=>{const a=Array.from(document.links).filter(a=>a.getClientRects().length && /^https:\\/\\/sso[.]hunau[.]edu[.]cn\\//i.test(a.href) && /统一身份认证|校园网登录|登录|Login/i.test(a.innerText));return a.length===1?a[0].href:''})()");
                        var url=new JavaScriptSerializer().Deserialize<string>(target);
                        if(Valid(turn)&&Trusted(url)){entered=true;core.Navigate(url);return;}
                        await Task.Delay(600);
                    }
                }
                if(Valid(turn)&&!reachedSso&&Trigger(core.Source)){
                    var empty=await core.ExecuteScriptAsync("(()=>{const t=(document.body?.innerText||'').trim();return (!t||t==='Microsoft Connect Test'||t.includes('ERR_EMPTY_RESPONSE'))&&!document.querySelector('form,input,button,iframe')})()");
                    if(empty=="true"){await NextEntry(turn,"未收到校园网登录页");return;}
                }
                if(Valid(turn))Note("未识别为统一登录页。若页面提供「统一身份认证」，请选该入口。不要在此输入密码。");
                return;
            }
            seenLoginPage=true;
            await StopObserving(core);
            if(!Valid(turn)||!Trusted(core.Source))return;
            Note("已到达学校统一认证站点，正在识别登录表单。");
            string lastState="";
            for(int i=0;i<30&&Valid(turn)&&!submitted&&!fillAttempted;i++){
                if(!Trusted(core.Source))return;
                string state=await core.ExecuteScriptAsync(script+"(null)");
                if(!Valid(turn)||!Trusted(core.Source))return;
                lastState=state;
                if(state=="\"ready\""||state=="\"fillable\""){
#if LOCAL_FIXTURE
                    string[] pair=new[]{"dummy","offline-only-test"};
#else
                    var pair=Account.Read();
#endif
                    if(pair==null){Note("未读取到本机账号。请重新设置。");return;}
                    try{
                        if(!Valid(turn)||!Trusted(core.Source)||submitted||fillAttempted)return;
                        fillAttempted=true;
                        var sent=await core.ExecuteScriptAsync(script+"("+new JavaScriptSerializer().Serialize(pair)+")");
                        submitted=sent=="\"sent\"";
                        if(!Valid(turn))return;
                        if(submitted)Note("已点击登录，等待联网。若需验证码，请在这里完成。");
                        else if(sent=="\"filledVerify\"")Note("已填入账号和密码，请完成学校要求的验证码后登录。");
                        else if(sent=="\"filled\"")Note("已填入账号和密码，请在学校页面点「登录」。");
                        else if(sent=="\"occupied\"")Note("账号与保存信息不一致或已有密码，已保留原输入。");
                        else Note("表单发生变化，已停止自动提交。");
                    }finally{Array.Clear(pair,0,pair.Length);}
                    return;
                }
                if(state=="\"verify\""){Note("学校要求验证码或二次验证，请在本窗口完成。");return;}
                if(state=="\"origin\""||state=="\"unsafe\""||state=="\"manual\""){Note("此页不符合安全填写条件，未填写密码。");return;}
                if(state=="\"occupied\""){Note("密码框已有内容，已保留原输入。");return;}
                if(!switched&&i>=2&&state=="\"noPassword\""){switched=true;await core.ExecuteScriptAsync(script+"('switch')");}
                await Task.Delay(500);
            }
            if(Valid(turn)){
                string detail=lastState=="\"noPassword\""?"没有可见的密码框，请选择「密码登录」。":
                    lastState=="\"multiple\""?"检测到多个密码框，无法确定当前表单。":
                    lastState=="\"noUser\""?"未能确认密码框对应的账号框。":
                    lastState=="\"locked\""?"输入框仍处于只读或禁用状态。":
                    lastState=="\"noButton\""?"未识别出学校的密码表单或唯一登录按钮。":"学校页面未返回可识别的控件信息。";
                Note(detail+" 未填写密码。");
            }
        }catch{if(Valid(turn))Note("页面已变化，无法确定登录结果。未重复提交。");}
    }
}
