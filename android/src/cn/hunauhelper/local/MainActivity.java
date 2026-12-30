package cn.hunauhelper.local;

import android.Manifest;
import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.net.*;
import android.net.wifi.*;
import android.os.*;
import android.provider.Settings;
import android.view.*;
import android.view.inputmethod.*;
import android.widget.*;
import java.util.concurrent.*;

public class MainActivity extends Activity {
    static final int PICK=15, ACCESS=22;
    static final ExecutorService STORAGE=Executors.newSingleThreadExecutor();
    final ExecutorService transport=Executors.newSingleThreadExecutor();
    final Handler main=new Handler(Looper.getMainLooper());
    Panels p;
    ConnectivityManager cm;
    WifiManager wifi;
    LoginPage page;
    Network selected;
    Future<?> search;
    boolean foreground, hasAccount, running, waitingPicker, showingSuccess;
    TextView progress;
    Verification verification;
    long deadline;
    int generation;
    @Override public void onCreate(Bundle saved){
        super.onCreate(saved);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        cm=getSystemService(ConnectivityManager.class);
        wifi=getApplicationContext().getSystemService(WifiManager.class);
        p=new Panels(this);
        checkAccount();
    }
    void checkAccount(){
        int ticket=++generation;
        STORAGE.execute(()->{
            boolean present=Vault.exists(this);
            runOnUiThread(()->{
                if(ticket!=generation||isFinishing())return;
                hasAccount=present;
                if(present)connect(false);
                else setup();
            });
        });
    }
    @Override protected void onResume(){
        super.onResume();foreground=true;
        // A launcher resume can reuse an existing Activity without a new intent.
        if(showingSuccess&&!isFinishing())connect(false);
    }
    @Override protected void onPause(){foreground=false;super.onPause();}
    @Override protected void onStop(){
        if(running&&!isFinishing())problem("已暂停连接","应用已切到后台。回到前台后，请重新连接。");
        super.onStop();
    }
    @Override protected void onDestroy(){
        reset();transport.shutdownNow();super.onDestroy();
    }
    @Override protected void onNewIntent(Intent i) {
        super.onNewIntent(i);
        if(hasAccount&&!running&&!waitingPicker)connect(false);
    }
    @Override public void onBackPressed(){
        if(running)home();else finish();
    }
    void reset(){
        ++generation;
        running=false;showingSuccess=false;progress=null;verification=null;
        if(search!=null){search.cancel(true);search=null;}
        if(page!=null){page.destroy();page=null;}
        if(selected!=null){
            try{cm.bindProcessToNetwork(null);}catch(RuntimeException ignored){}
            selected=null;
        }
    }
    void setup(){
        reset();
        p.screen("连接校园网","首次保存学校账号。以后连上 HUNAU，打开应用即可登录。");
        EditText user=p.field("统一身份认证账号","学工号、手机号或邮箱",false);
        EditText secret=p.field("密码","请输入统一身份认证密码",true);
        Button save=p.button("保存并连接",true,()->{});
        save.setFilterTouchesWhenObscured(true);
        save.setOnClickListener(v->{
            String a=user.getText().toString().trim(), pass=secret.getText().toString();
            if(a.isEmpty()||a.length()>512){user.setError("请输入有效的账号");user.requestFocus();return;}
            if(pass.isEmpty()||pass.length()>4096){secret.setError("请输入有效的密码");secret.requestFocus();return;}
            getSystemService(InputMethodManager.class).hideSoftInputFromWindow(secret.getWindowToken(),0);
            save.setEnabled(false);user.setEnabled(false);secret.setEnabled(false);
            int ticket=++generation;
            STORAGE.execute(()->{
                try{
                    Vault.save(this,a,pass);
                    runOnUiThread(()->{
                        if(ticket!=generation||isFinishing())return;
                        user.setText("");secret.setText("");hasAccount=true;
                        connect(false);
                    });
                }catch(Exception e){
                    runOnUiThread(()->{
                        if(ticket!=generation||isFinishing())return;
                        save.setEnabled(true);user.setEnabled(true);secret.setEnabled(true);
                        Toast.makeText(this,"本机加密保存失败，请检查设备安全设置。",Toast.LENGTH_LONG).show();
                    });
                }
            });
        });
        secret.setOnEditorActionListener((v,id,event)->id==EditorInfo.IME_ACTION_DONE&&save.performClick());
        p.add(p.card,save,24,-2);
        p.note("仅保存在这台手机","账号和密码使用系统密钥加密。仅在学校统一认证页自动填写，验证码由你完成。");
        p.add(p.stack,p.label("sso.hunau.edu.cn",13,Panels.SOFT,false),9,-2);
    }
    void erase(){
        new AlertDialog.Builder(this).setTitle("清除本机账号？")
            .setMessage("这会删除应用保存的账号和密码。下次连接需要重新输入。")
            .setNegativeButton("取消",null).setPositiveButton("清除",(d,i)->{
                reset();int ticket=generation;
                STORAGE.execute(()->{
                    try{
                        Vault.clear(this);
                        runOnUiThread(()->{if(ticket==generation){hasAccount=false;setup();}});
                    }catch(Exception e){
                        runOnUiThread(()->{if(ticket==generation)problem("未能清除","请重试，或在手机设置中清除本应用的数据。");});
                    }
                });
            }).show();
    }
    void action(String text,Runnable act){p.add(p.card,p.button(text,true,act),0,-2);}
    void extra(String text,Runnable act){p.add(p.card,p.button(text,false,act),12,-2);}
    void manage(){p.add(p.stack,p.link("清除账号或换号",this::erase),10,-2);}
    void home(){
        reset();p.screen("准备就绪","账号已保存在本机。连接 HUNAU 后即可开始认证。");
        action("一键连接",()->connect(false));extra("打开 Wi-Fi 设置",this::pick);manage();
    }
    void problem(String title,String msg){
        reset();p.screen(title,msg);
        action("重新连接",()->connect(false));extra("打开 Wi-Fi 设置",this::pick);manage();
    }
    void success(){
        reset();showingSuccess=true;
        String time=android.text.format.DateFormat.format("HH:mm:ss",System.currentTimeMillis()).toString();
        p.screen("Wi-Fi 已联网",time+" 通过当前 Wi-Fi 连续两次访问外网成功。");
        action("完成",this::finish);extra("重新检测",()->connect(false));manage();
    }
    void pick(){
        reset();waitingPicker=true;
        try{
            startActivityForResult(new Intent(Build.VERSION.SDK_INT>=29?
                    Settings.Panel.ACTION_WIFI:Settings.ACTION_WIFI_SETTINGS),PICK);
        }catch(ActivityNotFoundException ex){
            try{startActivityForResult(new Intent(Settings.ACTION_WIFI_SETTINGS),PICK);}
            catch(ActivityNotFoundException unavailable){waitingPicker=false;home();}
        }
    }
    @Override protected void onActivityResult(int code,int result,Intent data){
        super.onActivityResult(code,result,data);
        if(code==PICK){
            waitingPicker=false;int ticket=generation;
            main.postDelayed(()->{if(ticket==generation&&!isFinishing())connect(false);},900);
        }
    }
    @Override public void onRequestPermissionsResult(int code,String[] perm,int[] results){
        super.onRequestPermissionsResult(code,perm,results);
        if(code==ACCESS)main.post(()->{if(!isFinishing())connect(false);});
    }
    String ssid(){
        try{
            WifiInfo info=wifi.getConnectionInfo();
            String s=info==null?null:info.getSSID();
            if(s==null||s.equals(WifiManager.UNKNOWN_SSID)||s.isEmpty())return null;
            if(s.length()>1&&s.startsWith("\"")&&s.endsWith("\""))s=s.substring(1,s.length()-1);
            return s.isEmpty()?null:s;
        }catch(RuntimeException denied){return null;}
    }
    NetworkCapabilities caps(Network n){
        try{return n==null?null:cm.getNetworkCapabilities(n);}catch(RuntimeException denied){return null;}
    }
    boolean physical(NetworkCapabilities c){
        return c!=null&&c.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)&&!c.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
                &&c.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET);
    }
    Network physicalWifi(){
        try{
            Network active=cm.getActiveNetwork();
            if(physical(caps(active)))return active;
            Network chosen=null;
            for(Network n:cm.getAllNetworks())if(physical(caps(n))){
                if(chosen!=null)return null;
                chosen=n;
            }
            return chosen;
        }catch(RuntimeException denied){return null;}
    }
    boolean same(Network n){
        if(n==null||!n.equals(physicalWifi())||!n.equals(cm.getBoundNetworkForProcess()))return false;
        String s=ssid();
        return s==null||"HUNAU".equals(s);
    }
    void connect(boolean confirmed){
        reset();
        if(!hasAccount||isFinishing())return;
        Network n=physicalWifi();
        String s=ssid();
        if(n==null||(s!=null&&!"HUNAU".equals(s))){
            p.screen("先连接 HUNAU","在系统 Wi-Fi 面板选择 HUNAU。若手机提示暂时无法上网，请保持连接并返回这里。");
            action("选择 Wi-Fi",this::pick);extra("已连接，重新检查",()->connect(false));manage();return;
        }
        if(s==null&&!confirmed){
            boolean canAsk=checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION)!=PackageManager.PERMISSION_GRANTED;
            p.screen("确认当前 Wi-Fi","手机未显示网络名称。请确认已连上 HUNAU，再继续登录。");
            action("我已连接 HUNAU，继续",()->connect(true));
            if(canAsk)extra("允许自动识别 Wi-Fi",()->requestPermissions(new String[]{
                    Manifest.permission.ACCESS_COARSE_LOCATION,Manifest.permission.ACCESS_FINE_LOCATION},ACCESS));
            p.add(p.card,p.link("选择其他 Wi-Fi",this::pick),6,-2);
            p.note("为什么需要位置权限？","安卓可能要求开启定位并授予精确位置权限，应用才能读取 Wi-Fi 名称。应用不读取坐标，也可以每次手动确认。");
            manage();return;
        }
        boolean bound;
        try{bound=cm.bindProcessToNetwork(n);}catch(RuntimeException denied){bound=false;}
        if(!bound){problem("暂时无法连接","无法使用当前 Wi-Fi，请检查网络状态或 VPN 设置。");return;}
        selected=n;running=true;verification=new Verification();
        deadline=SystemClock.elapsedRealtime()+35000;
        final int id=generation;
        p.screen("正在连接","已选择 Wi-Fi，正在查找学校本次认证入口。");
        ProgressBar wait=new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal);wait.setIndeterminate(true);
        p.add(p.card,wait,1,12);
        progress=p.label("正在检查当前 Wi-Fi 能否访问外网…",14,Panels.GREEN,false);
        p.add(p.card,progress,14,-2);p.add(p.card,p.link("取消",this::home),12,-2);
        poll(id,n,false);
        main.postDelayed(()->watch(id,n),1000);
    }
    void changed(){
        problem("Wi-Fi 发生变化","本次连接已停止。请确认仍连接 HUNAU 后重试。");
    }
    boolean current(int id,Network n){
        if(id!=generation||!running||isFinishing())return false;
        if(!same(n)){changed();return false;}
        if(SystemClock.elapsedRealtime()>=deadline){
            if(page==null)problem("尚未确认联网","没有获取到可用的学校入口，外网复检也未通过。请确认连着 HUNAU 后重试。");
            else problem("外网验证超时","当前 Wi-Fi 未连续通过外网检查。请查看学校的验证或设备数量提示，再重新连接。");
            return false;
        }
        return true;
    }
    void watch(int id,Network n){
        if(current(id,n))main.postDelayed(()->watch(id,n),1000);
    }
    void poll(int id,Network n,boolean alternate){
        if(!current(id,n))return;
        if(!foreground){
            main.postDelayed(()->poll(id,n,alternate),400);return;
        }
        boolean seeking=page==null;
        search=transport.submit(()->{
            Discovery.Result result=Discovery.inspect(n::openConnection,seeking,alternate);
            main.post(()->receive(id,n,result));
        });
    }
    void receive(int id,Network n,Discovery.Result result){
        if(!current(id,n))return;
        if(!foreground)result=Discovery.UNKNOWN;
        Verification.Step step=verification.accept(result);
        boolean confirm=step==Verification.Step.CONFIRM;
        switch(step){
            case ONLINE:
                success();return;
            case OPEN:
                try{
                    page=new LoginPage(p,new LoginPage.Host(){
                        public boolean active(){return id==generation&&!isFinishing()&&foreground&&same(n);}
                        public void fail(String msg){if(id==generation)problem("认证未完成",msg);}
                        public void close(){if(id==generation)home();}
                        public void retry(){if(id==generation)connect(false);}
                    },STORAGE);
                    deadline=SystemClock.elapsedRealtime()+180000;
                    progress=page.verificationStatus;
                    page.load(result.entry);
                }catch(Exception e){problem("无法打开登录页","请确认手机已启用 Android System WebView。");return;}
                break;
            case CONFIRM:
                progress.setText("首次外网检查通过，2 秒后复核…");break;
            case WAIT:
                progress.setText(page==null?"正在重新查找认证入口并检查外网…":
                        "外网尚未确认。若页面提示已登录，请稍候，或点「重连」。");break;
        }
        // Never overlap checks. A new attempt cancels this one via generation.
        main.postDelayed(()->poll(id,n,confirm),confirm?2000:3000);
    }
}
