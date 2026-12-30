package cn.hunauhelper.local;

import android.annotation.SuppressLint;
import android.graphics.Bitmap;
import android.net.http.SslError;
import android.view.View;
import android.webkit.*;
import android.widget.LinearLayout;
import android.widget.TextView;
import org.json.JSONArray;
import java.io.*;
import java.util.Arrays;
import java.util.concurrent.Executor;

/** One page session. WebView state and callbacks are confined to the UI thread. */
final class LoginPage extends WebViewClient {
    interface Host {
        boolean active();
        void fail(String reason);
        void close();
        default void retry(){close();}
    }
    final Panels ui;
    final Host host;
    final Executor io;
    final WebView web;
    final TextView status;
    final TextView verificationStatus;
    final TextView origin;
    final String script;
    int revision;
    boolean submitted, switched, destroyed, stopped;
    String current;

    @SuppressLint("SetJavaScriptEnabled")
    LoginPage(Panels ui,Host host,Executor io) throws IOException {
        this.ui=ui;this.host=host;this.io=io;
        try(BufferedReader r=new BufferedReader(new InputStreamReader(ui.host.getAssets().open("signin.js"),"UTF-8"))){
            StringBuilder b=new StringBuilder();String line;
            while((line=r.readLine())!=null)b.append(line).append('\n');
            script=b.toString();
        }
        ui.root.removeAllViews();
        LinearLayout box=ui.col();ui.root.addView(box);
        LinearLayout top=ui.row();top.setPadding(ui.dp(16),ui.dp(4),ui.dp(4),0);
        origin=ui.label("正在打开校园网入口",15,Panels.INK,true);
        top.addView(origin,new LinearLayout.LayoutParams(0,-2,1));
        top.addView(ui.link("重连",host::retry));
        top.addView(ui.link("退出",host::close));ui.add(box,top,0,-2);
        status=ui.label("正在等待学校认证页面…",14,Panels.GREEN,false);
        status.setPadding(ui.dp(16),0,ui.dp(16),ui.dp(3));
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        ui.add(box,status,0,-2);
        verificationStatus=ui.label("等待当前 Wi-Fi 通过外网检查…",13,Panels.SOFT,false);
        verificationStatus.setPadding(ui.dp(16),0,ui.dp(16),ui.dp(10));
        ui.add(box,verificationStatus,0,-2);
        WebView.setWebContentsDebuggingEnabled(false);
        web=new WebView(ui.host);
        web.setSaveEnabled(false);web.setFilterTouchesWhenObscured(true);
        web.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        WebSettings s=web.getSettings();
        s.setJavaScriptEnabled(true);s.setDomStorageEnabled(true);
        s.setCacheMode(WebSettings.LOAD_NO_CACHE);
        s.setAllowFileAccess(false);s.setAllowContentAccess(false);
        s.setAllowFileAccessFromFileURLs(false);s.setAllowUniversalAccessFromFileURLs(false);
        s.setGeolocationEnabled(false);s.setJavaScriptCanOpenWindowsAutomatically(false);
        s.setSupportMultipleWindows(true);s.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        s.setUseWideViewPort(true);s.setLoadWithOverviewMode(true);s.setBuiltInZoomControls(true);
        s.setDisplayZoomControls(false);s.setSavePassword(false);
        CookieManager.getInstance().setAcceptThirdPartyCookies(web,false);
        web.setWebChromeClient(new WebChromeClient(){
            @Override public boolean onConsoleMessage(ConsoleMessage message){return true;}
        });
        web.setWebViewClient(this);
        box.addView(web,new LinearLayout.LayoutParams(-1,0,1));
    }
    void load(String url) {
        if(!PortalRules.allowed(url)){fail("认证入口地址无法核实。");return;}
        CookieManager.getInstance().removeAllCookies(ok->{
            if(alive())web.loadUrl(url);
        });
    }
    boolean alive(){return !destroyed&&!stopped&&host.active();}
    void destroy(){
        if(destroyed)return;
        destroyed=true;revision++;
        if(web.getParent() instanceof LinearLayout)((LinearLayout)web.getParent()).removeView(web);
        web.stopLoading();web.setWebChromeClient(null);web.setWebViewClient(new WebViewClient());
        web.clearHistory();web.clearCache(true);web.destroy();
        CookieManager.getInstance().removeAllCookies(null);
        WebStorage.getInstance().deleteAllData();
    }
    private void fail(String text){
        if(destroyed||stopped)return;
        stopped=true;revision++;
        ui.root.post(()->{if(!destroyed)host.fail(text);});
    }
    @Override public boolean shouldOverrideUrlLoading(WebView view,WebResourceRequest req){
        if(!req.isForMainFrame())return !"https".equals(req.getUrl().getScheme())&&!PortalRules.allowed(req.getUrl().toString());
        revision++;
        if(!PortalRules.allowed(req.getUrl().toString())){
            // A gateway may redirect to an unrelated landing page after login.
            // Cancel the navigation, but keep verifying the Wi-Fi independently.
            if(submitted&&alive()){
                stopped=true;
                status.setText("已拦截登录后的外部跳转，正在核实联网结果。");
            }else fail("已停止打开未识别的跳转地址。请先查看手机的 Wi-Fi 联网状态。");
            return true;
        }
        return !alive();
    }
    @Override public WebResourceResponse shouldInterceptRequest(WebView view,WebResourceRequest req){
        String url=req.getUrl().toString();
        boolean read="GET".equals(req.getMethod())||"HEAD".equals(req.getMethod());
        boolean permitted=req.isForMainFrame()?PortalRules.allowed(url):
                ("https".equals(req.getUrl().getScheme())||PortalRules.allowed(url));
        if(!permitted || (!read && !PortalRules.trusted(url) && !PortalRules.allowed(url)))
            return new WebResourceResponse("text/plain","utf-8",new ByteArrayInputStream(new byte[0]));
        return null;
    }
    @Override public void onReceivedSslError(WebView v,SslErrorHandler h,SslError e){
        h.cancel();fail("网站证书无法验证。请检查手机时间和网络，应用不会忽略证书错误。");
    }
    @Override public void onReceivedError(WebView v,WebResourceRequest req,WebResourceError err){
        if(!req.isForMainFrame()||destroyed||stopped)return;
        if(current!=null&&!req.getUrl().toString().equals(current)&&!req.getUrl().toString().equals(v.getUrl()))return;
        fail("学校页面加载中断（"+err.getErrorCode()+"）。请检查 HUNAU 信号或 VPN 连接后重试。");
    }
    @Override public void onReceivedHttpError(WebView v,WebResourceRequest req,WebResourceResponse res){
        if(req.isForMainFrame())fail("学校页面返回 HTTP "+res.getStatusCode()+"，请稍后重试。");
    }
    @Override public boolean onRenderProcessGone(WebView v,RenderProcessGoneDetail d){
        fail("网页组件已退出。请更新 Android System WebView 后再试。");return true;
    }
    @Override public void onPageStarted(WebView v,String url,Bitmap icon){
        if(!alive())return;
        revision++;current=url;
        if(!PortalRules.allowed(url)){v.stopLoading();fail("页面地址不在学校认证范围内，已停止。");return;}
        origin.setText(PortalRules.trusted(url)?"https://sso.hunau.edu.cn":"校园网网关");
        status.setText(submitted?"正在等待学校返回结果…":"正在加载学校页面…");
        int id=revision;
        v.postDelayed(()->{if(alive()&&id==revision&&v.getProgress()<100)
            fail("学校页面响应超时。请检查 HUNAU 信号或 VPN 连接后重试。");},25000);
    }
    @Override public void onPageFinished(WebView v,String url) {
        if(!alive()||!url.equals(v.getUrl())||!PortalRules.allowed(url))return;
        int id=++revision;current=url;
        if(!PortalRules.trusted(url)){
            status.setText("请查看网关提示。应用不会在此处填写密码。");
            return;
        }
        if(submitted){status.setText("请查看学校提示。本次不会重复自动提交。");return;}
        status.setText("正在识别密码登录表单…");
        v.postDelayed(()->probe(id,0),250);
    }
    boolean ready(int id){
        return alive()&&!submitted&&id==revision&&PortalRules.trusted(web.getUrl())&&web.getUrl().equals(current);
    }
    private void probe(int id,int count){
        if(!ready(id))return;
        boolean tab=!switched&&count==3;
        if(tab)switched=true;
        web.evaluateJavascript(script+(tab?"('switch')":"(null)"),s->{
            if(!ready(id))return;
            if("\"ready\"".equals(s)||"\"fillable\"".equals(s)) {fill(id);return;}
            if("\"occupied\"".equals(s)){status.setText("表单已有内容，请确认后手动登录。");return;}
            if("\"verify\"".equals(s)){status.setText("请在学校页面完成验证。");return;}
            if(count<20){
                web.postDelayed(()->probe(id,count+1),450);
            }else status.setText("未识别到可安全填写的表单，请在学校页面手动登录。");
        });
    }
    private void fill(int id){
        io.execute(()->{
            final String[] pair;
            try{ pair=Vault.read(ui.host); }
            catch(Exception failed){ui.root.post(()->{if(ready(id))fail("无法读取本机账号，请清除后重新保存。");});return;}
            ui.host.runOnUiThread(()->{
                try{
                    if(!ready(id)||!ui.host.hasWindowFocus()){
                        if(ready(id))status.setText("登录窗口已切换，请返回后重新连接。");
                        return;
                    }
                    submitted=true;
                    String json=new JSONArray().put(pair[0]).put(pair[1]).toString()
                            .replace("\u2028","\\u2028").replace("\u2029","\\u2029");
                    // No JS interface or console logging. The script independently checks the document's
                    // true origin, visible form, current target, method and challenge state before filling.
                    web.evaluateJavascript(script+"("+json+")",s->{
                        if(!alive()||id!=revision)return;
                        if("\"sent\"".equals(s)) status.setText("已点击登录，正在等待学校确认。");
                        else if("\"filledVerify\"".equals(s))status.setText("已填写账号和密码，请完成学校验证后登录。");
                        else if("\"filled\"".equals(s))status.setText("已填写，请在学校页面点登录。");
                        else status.setText("表单发生变化，已停止自动操作。请检查学校页面。");
                    });
                }finally{Arrays.fill(pair,null);}
            });
        });
    }
}
