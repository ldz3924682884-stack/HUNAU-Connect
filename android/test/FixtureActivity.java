package cn.hunauhelper.local;

import android.os.*;
import android.util.Log;
import android.view.WindowManager;
import java.util.Arrays;

/**
 * Local-only testing APK. Its manifest deliberately omits INTERNET.
 * Only synthetic HTML and synthetic local inputs are used.
 */
public final class FixtureActivity extends MainActivity {
    private static final String TAG="CampusTest";
    static final String FAKE="dummy-'\\\"-中文-\u2028-42!";
    static final String ORIGIN="https://sso.hunau.edu.cn/cas/login";
    static final String FORM="<form id='loginways8' method='post' action='/cas/login' onsubmit='return false'>"+
        "<input class='email-username' name='username' placeholder='请输入邮箱/手机号/学工号'>"+
        "<input type=password name=authcode placeholder='请输入密码'>"+
        "<div class=mycode style='display:none'><input type=text name=verificationcode></div>"+
        "<button type='button' class='exeActionBtn' onclick='window.hit++'>登录</button></form>";
    static final String PRE="<html><head><meta charset=utf-8></head><body><script>window.hit=0</script>"+
            "<form id='loginways8' style='display:none'><input name='username'><input name=authcode type=password></form>";
    static final String[] CASES={FORM, FORM.replace("display:none","display:block"),
        FORM.replace("method='post'","method='get'"),FORM.replace("action='/cas/login'","action='https://outside.invalid/'"),
        FORM,FORM.replace("type=password","type=password value='existing'"),
        FORM+FORM, "<div id=box></div><script>setTimeout(()=>box.innerHTML="+org.json.JSONObject.quote(FORM)+",800)</script>"};
    @Override void checkAccount(){
        if(!getIntent().getBooleanExtra("run",false)){super.checkAccount();return;}
        STORAGE.execute(()->{
            try{
                Vault.clear(this);
                if(Vault.exists(this))throw new Exception();
                Vault.save(this,"sample-account",FAKE);
                if(!Vault.exists(this)||!Arrays.equals(Vault.read(this),new String[]{"sample-account",FAKE}))throw new Exception();
                Vault.save(this,"second","unrelated");
                if(!"second".equals(Vault.read(this)[0]))throw new Exception();
                Vault.clear(this);
                if(Vault.exists(this))throw new Exception();
                Vault.save(this,"sample-account",FAKE);
                Log.i(TAG,"PASS Vault save, read, replace, erase, regenerate");
                runOnUiThread(()->startTest(0));
            }catch(Exception e){Log.e(TAG,"FAIL vault "+e.getClass().getSimpleName());}
        });
    }
    @Override public void onCreate(Bundle b){
        super.onCreate(b);
        if(!getIntent().getBooleanExtra("run",false))getWindow().clearFlags(WindowManager.LayoutParams.FLAG_SECURE);
    }
    void startTest(int i){
        if(i==CASES.length)checkReconnect();
        if(page!=null){page.destroy();page=null;}
        if(i>=CASES.length){
            STORAGE.execute(()->{
                try{Vault.clear(this); Log.i(TAG,"DONE all cases");}catch(Exception error){Log.e(TAG,"FAIL cleanup");}
            });
            return;
        }
        try{
            page=new LoginPage(p,new LoginPage.Host(){
                public boolean active(){return !isFinishing();}
                public void close(){finish();}
                public void fail(String msg){Log.e(TAG,"FAIL page "+i+" "+msg);}
            },STORAGE);
            String url=i==4?"https://other.hunau.edu.cn/":ORIGIN;
            page.web.loadDataWithBaseURL(url,PRE+CASES[i]+"</body></html>","text/html","UTF-8",url);
            main.postDelayed(()->check(i),i==7?3400:2200);
        }catch(Exception e){Log.e(TAG,"FAIL init "+e.getClass().getSimpleName());}
    }
    private boolean simulated, wifiPresent;
    @Override boolean same(android.net.Network n){
        return simulated ? wifiPresent && n==null : super.same(n);
    }
    // Synchronous results on the UI thread, before any scheduled poll can run.
    // The last WebView fixture is intentionally left open with its login submitted.
    void checkReconnect(){
        simulated=true;wifiPresent=true;
        try{
            if(!foreground||page==null||!page.submitted)throw new AssertionError("missing login");
            if(java.net.CookieHandler.getDefault()!=null)throw new AssertionError("ambient cookie handler");
            running=true;verification=new Verification();
            deadline=SystemClock.elapsedRealtime()+30000;
            progress=page.verificationStatus;
            int id=generation;
            LoginPage previous=page;
            receive(id,null,Discovery.PROOF);
            receive(id,null,Discovery.UNKNOWN);
            receive(id,null,Discovery.PROOF);
            receive(id-1,null,Discovery.PROOF);
            if(previous!=page||previous.destroyed||showingSuccess||!running)
                throw new AssertionError("closed before confirmation");
            Log.i(TAG,"PASS failed recheck and stale result keep submitted page");
            receive(id,null,Discovery.PROOF);
            if(!showingSuccess||!previous.destroyed||running||isFinishing())
                throw new AssertionError("success must keep the Activity");
            Log.i(TAG,"PASS consecutive proof closes only the login page");
            home();
            running=true;verification=new Verification();
            progress=p.label("offline",13,Panels.SOFT,false);
            int nextId=generation;
            receive(id,null,Discovery.PROOF);
            receive(nextId,null,Discovery.PROOF);
            if(showingSuccess||!running)throw new AssertionError("reused previous proof");
            wifiPresent=false;
            receive(nextId,null,Discovery.PROOF);
            if(showingSuccess||running)throw new AssertionError("changed network accepted");
            Log.i(TAG,"PASS reconnect starts fresh and rejects Wi-Fi change");
        }catch(Throwable error){Log.e(TAG,"FAIL reconnection "+error);}
        finally{simulated=false;reset();}
    }
    void check(int i){
        boolean filled=i==0||i==1||i==7;
        String expected=filled?org.json.JSONObject.quote(FAKE).replace("\u2028","\\u2028"):(i==5?"'existing'":"''");
        String check="(function(){const a=document.querySelectorAll('input[type=password]'),u=document.querySelectorAll('input[name=username]');"+
             "return a.length>=2 && !a[0].value && !u[0].value && a[1].value==="+expected+
             "&& u[1].value==='"+(filled?"sample-account":"")+"' && window.hit==="+(i==0||i==7?1:0)+";})()";
        page.web.evaluateJavascript(check,result->{
            boolean ok="true".equals(result)&&page.submitted==filled;
            if(!ok)Log.i(TAG,"Debug (synthetic only) result="+result+" state="+page.revision+" url="+page.web.getUrl()+" focus="+hasWindowFocus());
            Log.i(TAG,(ok?"PASS ":"FAIL ")+"WebView "+i+" "+page.status.getText());
            main.post(()->startTest(i+1));
        });
    }
}
