using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Threading;

class Window:Form {
    static Color Ink=Color.FromArgb(18,41,65),Blue=Color.FromArgb(9,91,157),Soft=Color.FromArgb(235,243,251);
    Label head,info,time;
    Button back,extend,portal;
    TextBox address;
    Flow flow;
    bool done; string lastNote="";
    PortalWindow login;
    readonly System.Windows.Forms.Timer ticker=new System.Windows.Forms.Timer{Interval=250};
    readonly INet mock;
    Label Add(string s,int x,int y,int w,int h,float size,Color c,bool bold=false){
        var l=new Label {Text=s,Bounds=new Rectangle(x,y,w,h),ForeColor=c,Font=new Font("Microsoft YaHei UI",size*0.75f,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Point),AutoSize=false,TextAlign=ContentAlignment.MiddleLeft};
        Controls.Add(l);return l;
    }
    Button ActionButton(string title,int x,int width){
        var b=new Button{Text=title,Bounds=new Rectangle(x,262,width,42),FlatStyle=FlatStyle.Flat,BackColor=Blue,ForeColor=Color.White,Cursor=Cursors.Hand,Font=new Font("Microsoft YaHei UI",10.5f,FontStyle.Bold,GraphicsUnit.Point)};
        b.FlatAppearance.BorderSize=0;Controls.Add(b);return b;
    }
    public Window(INet simulation=null){
        mock=simulation;Text="HUNAU 一键联网";BackColor=Color.White;StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;ClientSize=new Size(500,336);
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Add("HUNAU    /    校园网助手",32,22,300,26,14,Blue,true);
        Add("自动登录",387,22,81,26,13,Blue,true).TextAlign=ContentAlignment.MiddleRight;
        head=Add("正在检查 Wi-Fi",30,60,440,45,26,Ink,true);
        info=Add("检查已保存的无线连接配置。",32,107,436,64,15,Color.FromArgb(66,86,109));
        address=new TextBox {ReadOnly=true,BorderStyle=BorderStyle.None,Text=Wifi.Entry,BackColor=Color.White,ForeColor=Ink,Bounds=new Rectangle(32,177,432,26),Font=new Font("Consolas",12,FontStyle.Regular),Visible=false};
        Controls.Add(address);
        time=Add("",32,208,436,32,14,Blue,true);
        back=ActionButton("取消",318,150);extend=ActionButton("再等 2 分钟",184,122);
        portal=ActionButton("开始自动登录",32,140);portal.Visible=false;
        portal.Click+=async(s,e)=>{
            if(done && flow!=null && flow.CanRetry){await Run();return;}
            if(!done&&flow!=null)flow.OpenPortal();
        };
        extend.ForeColor=Blue;extend.BackColor=Soft;extend.Visible=false;
        back.Click+=(s,e)=>Stop();extend.Click+=(s,e)=>{if(flow!=null&&flow.Manual)flow.Until=Math.Max(flow.Until,flow.Now())+120;};
        FormClosing+=(s,e)=>{if(!done && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Stop();}};
        ticker.Tick+=(s,e)=>RefreshClock();Shown+=async(s,e)=>await Run();
        AutoScaleDimensions=new SizeF(96f,96f);AutoScaleMode=AutoScaleMode.Dpi;
    }
    void Stop(){
        if(done){Close();return;}
        if(flow!=null && !flow.Restoring){
            flow.Cancel=true;back.Enabled=false;extend.Visible=portal.Visible=address.Visible=false;
            head.Text="正在停止检测";info.Text="等待当前连接检查结束。";
        }
    }
    void RefreshClock(){
        if(flow==null||done)return;
        int sec=Math.Max(0,(int)Math.Ceiling(flow.Until-flow.Now()));
        time.Text=flow.Scanning?"刷新附近网络   ·   剩余 "+sec+" 秒":
            flow.Restoring?"正在确认原网络   ·   "+sec+" 秒":
            flow.Manual?(flow.Recoverable?"超时后切回原 Wi-Fi":"超时后停止检测")+"   ·   "+sec+" 秒":
            flow.OnCampus?"仍未联网时，"+sec+" 秒后开始自动登录":"正在连接   ·   "+sec+" 秒";
    }
    void Status(string title,string text){
        if(flow.Restoring&&login!=null){login.End();login=null;}
        head.Text=title;info.Text=text;back.Text=flow.Restoring?"恢复中…":flow.Recoverable?"立即切回原网络":"停止检测";
        portal.Visible=flow.OnCampus&&!flow.Restoring;address.Visible=false;
        portal.Text=flow.Manual?"查看认证窗口":"开始自动登录";
        back.ForeColor=portal.Visible?Ink:Color.White;back.BackColor=portal.Visible?Soft:Blue;
        back.Enabled=!flow.Restoring;extend.Visible=flow.Manual; RefreshClock();
    }
    async Task Run(){
        lastNote="";done=false;flow=null;portal.Visible=false;back.Text="取消";time.Text="";
        head.Text="正在检查 Wi-Fi";info.Text="检查已保存的无线连接配置。";
        Wifi real=null;
        try{
            if(mock==null){
                real=new Wifi();
                real.LaunchPortal=()=>{
                    if(login==null||login.IsDisposed)login=new PortalWindow(real.FindEntry,
                        ()=> !done&&flow.OnCampus&&!flow.Success&&!flow.Cancel&&!flow.Restoring&&real.RouteKey()!=null&&(real.Current()??new Link("","")).Campus,
                        message=>{if(!done&&flow.OnCampus){lastNote=message;info.Text=message;}});
                    login.StartWireless=real.CreateLink;login.PreferBrowser=real.BrowserRoute;
                    login.UserRetry=()=>{if(flow.Manual)flow.Until=Math.Max(flow.Until,flow.Now()+120);};
                    login.StartPage();
                };
            }
            flow=new Flow(mock??real);flow.Show=Status;ticker.Start();
            await flow.Run();
            head.Text=flow.Result;info.Text=(!flow.Success&&!flow.Cancel&&(flow.Detail.Contains("超时")||flow.Detail.Contains("已离开 HUNAU"))&&lastNote!="")?"上次认证进度    "+lastNote:flow.Detail;
        }catch(Exception err){head.Text="无法开始连接";info.Text=err.Message;}
        finally{ticker.Stop();done=true;if(login!=null){login.End();login=null;}if(real!=null)real.Dispose();}
        bool ok=flow!=null&&flow.Success;
        extend.Visible=address.Visible=portal.Visible=false;back.Enabled=true;back.Text="关闭";
        back.BackColor=Blue;back.ForeColor=Color.White;
        time.Text=ok?"连接成功":"自动登录仅限学校统一认证站点";
        if(flow!=null && flow.CanRetry){
            portal.Text="重新查找并连接";portal.Visible=true;
            back.BackColor=Soft;back.ForeColor=Ink;time.Text="未切换网络";
        }
        if(ok){await Task.Delay(3300);if(!IsDisposed)Close();}
    }
}
class Program {
    [STAThread] static void Main(){
        bool first;
        using(var guard=new Mutex(true,@"Local\HunauOneClickWifi_2412",out first)){
            if(!first){MessageBox.Show("助手已在运行，请从任务栏打开。","HUNAU 一键联网");return;}
            Bundle.Init();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            bool edit=Array.IndexOf(Environment.GetCommandLineArgs(),"--account")>=0||Control.ModifierKeys==Keys.Shift;
            if((edit||!Account.Exists||!Account.Usable())&&!Account.Setup())return;
            Application.Run(new Window());
        }
    }
}
