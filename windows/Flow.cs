using System;
using System.Threading.Tasks;
using System.Diagnostics;

class Flow {
    readonly INet net;
    public Func<int,Task> Wait=Task.Delay;
    readonly Stopwatch clock=Stopwatch.StartNew();
    public Func<double> Now;
    public Action<string,string> Show=delegate{};
    public bool Cancel, Changed, Manual, Restoring, Success, OnCampus;
    public bool Scanning, CanRetry;
    async Task<bool> FindCampus(){
        Scanning=true;
        try{
            if(net.Visible())return true;
            bool seen=net.Seen;
            Until=Now()+9;
            Show("正在查找 HUNAU","正在刷新附近的 Wi-Fi 列表。找到校园网前会保留当前连接。");
            double again=Now()+4.5;
            bool accepted=net.Refresh();
            while(!Cancel && Now()<Until){
                await Wait(500);
                if(Cancel)return false;
                var current=net.Current();
                if(Other(current)){KeepOther();return false;}
                if(current!=null && current.Campus)return true;
                if(net.Visible())return true;
                seen|=net.Seen;
                if(Now()>=again && Now()<Until){
                    accepted|=net.Refresh();
                    again=double.MaxValue;
                }
            }
            CanRetry=!Cancel;
            Result=seen?"发现 HUNAU，暂不可连接":accepted?"暂未找到 HUNAU":"无法刷新 Wi-Fi 列表";
            Detail=seen?"Windows 未返回与已保存配置匹配的可用连接。请稍后重新查找。":
                accepted?"已刷新两次，仍未发现校园网。请靠近信号覆盖区域再试。":"请检查 Wi-Fi 是否开启，再点下方按钮重新查找。";
            return false;
        }finally{Scanning=false;}
    }
    public void OpenPortal(){
        if(!OnCampus||Cancel||Restoring||Success)return;
        try{
            var a=net.Current();
            if(a==null||!a.Campus)return;
            if(!Manual){Manual=true;Until=Now()+120;}

            Show("正在自动登录","正在打开学校认证页。如需二次验证，请在认证窗口完成。");net.Portal();
        }catch{
            if(!Manual){Manual=true;Until=Now()+120;}
            Show("未能打开认证页","请检查连接后重试，程序不会向 HTTP 入口提交密码。");
        }
    }
    public Link Old;
    public double Until;
    public string Result="",Detail="";
    public Flow(INet n){net=n;Now=()=>clock.Elapsed.TotalSeconds;}
    public bool Recoverable {get{return Changed && Old!=null;}}
    public bool Other(Link a){return a!=null&&!a.Campus&&!a.Same(Old);}
    void KeepOther(){Changed=false;Result="已保留你的新连接";Detail="检测到其他 Wi-Fi，助手没有继续切换。";}
    public async Task Run(){
        try{
            await Attempt();
        }catch(Exception e){
            Result="连接未完成";Detail=e.Message;
        }
        OnCampus=false;
        if(Success)return;
        Manual=false;
        if(Recoverable)await ReturnWifi();
        else if(Cancel){Result="已停止检测";Detail="未切换网络。";}
    }
    async Task<bool> WaitForLease(){
        var wifi=net as IWirelessLease;
        if(wifi==null)return true;
        Until=Now()+27;
        Show("等待网络就绪","已连上 HUNAU。无线网卡的 IPv4 地址与网关稳定 3 秒后将自动继续。");
        string previous=null;
        double since=Now();
        while(!Cancel && Now()<Until){
            var current=net.Current();
            if(Other(current)){KeepOther();return false;}
            var key=current!=null&&current.Campus?wifi.RouteKey():null;
            if(key==null||key!=previous){previous=key;since=Now();}
            else if(Now()-since>=3)return true;
            await Wait(500);
        }
        Result="校园网未就绪";Detail="未等到稳定的 IPv4 地址和默认网关，未发起登录。";
        return false;
    }
    async Task Attempt(){
        Old=net.Current();
        Result="尚未连接";Detail="请确认 Wi-Fi 已开启。";
        if(Old==null||!Old.Campus){
            if(!net.Saved("HUNAU")){Detail="找不到已保存的 HUNAU 配置，请先在 Windows 中连接一次。";return;}
            if(Old!=null&&(string.IsNullOrEmpty(Old.Profile)||!net.Saved(Old.Profile))){
                Detail="无法确认原 Wi-Fi 可以恢复，已保留当前连接。";return;
            }
            if(!await FindCampus())return;
            if(Cancel)return;
            var current=net.Current();
            if(Other(current)){KeepOther();return;}
            if(current==null && Old!=null){
                Result="原 Wi-Fi 已断开";Detail="查找期间原连接发生变化，未主动切网。";CanRetry=true;return;
            }
            if(current==null||!current.Campus){
                Changed=true;
                net.Join("HUNAU");
                Until=Now()+15;
                Show("正在连接 HUNAU",Recoverable?"已记住原 Wi-Fi，可随时切回。":"开始时没有其他 Wi-Fi 连接。");
                while(!Cancel&&Now()<Until){
                    await Wait(450);
                    var a=net.Current();
                    if(Other(a)){KeepOther();return;}
                    if(a!=null&&a.Campus)break;
                }
            }
        }
        if(Cancel)return;
        var link=net.Current();
        if(link==null||!link.Campus){Detail="未能连接 HUNAU。";return;}
        if(!await WaitForLease())return;
        OnCampus=true;
        Until=Now()+5;
        Show("已连接 HUNAU","正在等待学校无感认证。你也可以直接打开认证页。");
        Task<bool> probe=null;
        double next=Now();
        while(!Cancel){
            link=net.Current();
            if(Other(link)){KeepOther();return;}
            if(link==null||!link.Campus){Result="校园网已断开";Detail="等待认证时已离开 HUNAU。";return;}
            // Do not let DNS or either TLS attempt block opening the portal or cancelling.
            if(probe==null && Now()>=next)probe=net.Internet();
            if(probe!=null && probe.IsCompleted){
                bool ready=await probe;
                if(ready){
                    Success=true;Result="HUNAU 已联网";Detail="外网连接验证通过。助手将自动退出，保留校园网连接。";return;
                }
                probe=null;next=Now()+1.5;
            }
            if(Now()>=Until){
                if(Manual){Result="认证等待超时";Detail="未确认外网可用。";return;}
                OpenPortal();
            }
            await Wait(250);
        }
    }
    async Task ReturnWifi(){
        Restoring=true;
        Until=Now()+20;
        Show("正在切回原 Wi-Fi","正在确认无线连接是否已恢复，请稍候。");
        double retry=0;int confirmed=0;
        while(Now()<Until){
            try{
                var a=net.Current();
                if(Other(a)){KeepOther();return;}
                if(a!=null&&a.Same(Old)){
                    if(++confirmed>=3){
                        Result="已切回原 Wi-Fi";
                        Detail=Cancel?"已取消本次连接。":Detail.StartsWith("未确认外网")?"认证等待已超时，未确认外网可用。":Detail;
                        return;
                    }
                }else{
                    confirmed=0;
                    if(Now()>=retry){retry=Now()+7;net.Join(Old.Profile);}
                }
            }catch{confirmed=0;}
            await Wait(600);
        }
        Result="未能确认恢复";Detail="请从 Windows 右下角的 Wi-Fi 列表手动选择原网络。";
    }
}



