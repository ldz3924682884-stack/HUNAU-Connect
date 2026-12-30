using System;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
class MockNet:INet,IWirelessLease {
    public Link start=new Link("home","home"),campus=new Link("HUNAU","HUNAU");
    public Link active;
    public List<string> joins=new List<string>();
    public double t;public int portals;public int checks; public string scenario;
    public Flow flow;
    public double firstOpen=-1,firstCheck=-1;
    public MockNet(string mode){
        scenario=mode;active=start;
        if(mode=="existing")active=campus;
        if(mode=="offline")active=null;
        flow=new Flow(this);flow.Now=()=>t;
        flow.Wait=m=>{t+=m*.001;
            if((mode=="cancel"||mode=="scan-cancel")&&t>2)flow.Cancel=true;
            if((mode=="user-change"||mode=="scan-change")&&t>3)active=new Link("other","other");
            if(mode=="scan-connected"&&t>=1)active=campus;
            if(mode=="early"&&t>=1&&portals==0)flow.OpenPortal();
            if(mode=="retry"&&t>=7&&portals==1)flow.OpenPortal();
            if(mode=="latecancel"&&t>9)flow.Cancel=true;
            return Task.FromResult(true);
        };
    }
    public Link Current(){return active;}
    public string RouteKey(){
        if(scenario=="no-address" || (scenario=="delayed-address"&&t<8))return null;
        if(scenario=="changed-gateway"&&t<2.2)return "ip|old-gateway";
        if(scenario=="changed-ip"&&t<2.2)return "old-ip|gateway";
        return "ip|gateway";
    }
    public bool Saved(string profile){return scenario!="missing";}
    public int scans;
    public bool Seen{get{return scenario=="scan-incompatible";}}
    public bool Refresh(){scans++;return scenario!="scan-denied";}
    public bool Visible(){
        if(scenario=="scan-delayed")return t>=0.7 && scans==1;
        if(scenario=="scan-second")return scans==2;
        return scenario!="absent"&&!scenario.StartsWith("scan-");
    }
    public void Join(string profile){
        joins.Add(profile);
        if(profile=="HUNAU"){if(scenario!="refused")active=campus;}
        else if(scenario!="lost")active=start;
    }
    public Task<bool> Internet(){
        if(checks==0)firstCheck=t;
        checks++;
        if(scenario=="delayed-address"||scenario=="changed-gateway"||scenario=="changed-ip")return Task.FromResult(true);
        if(scenario=="error")throw new Exception("mock");
        if(scenario.StartsWith("scan-"))return Task.FromResult(true);
        if(scenario=="stuck")return new TaskCompletionSource<bool>().Task;
        if(scenario=="retry"&&portals==2)return Task.FromResult(true);
        return Task.FromResult(scenario=="ok"||scenario=="existing"||scenario=="offline"||scenario=="form"&&portals>0);
    }
    public void Portal(){
        if(portals++==0)firstOpen=t;
        if(scenario=="retry"&&portals==1)throw new Exception("mock browser failure");
    }
}
class Tests {
    static void Require(bool b){if(!b)throw new Exception("failed");}
    [STAThread] public static void Main(){
        Require(Wifi.Compatible("HUNAU",true,"",false));
        Require(!Wifi.Compatible("HUNAU",true,"",true));
        Require(!Wifi.Compatible("HUNAU",false,"HUNAU",false));
        Require(!Wifi.Compatible("HUNAU-Other",true,"HUNAU",false));
        foreach(string mode in "no-address delayed-address changed-gateway changed-ip".Split(' ')){
            var m=new MockNet(mode);m.flow.Run().GetAwaiter().GetResult();
            Require(m.portals==0);
            if(mode=="no-address")Require(m.checks==0&&m.t>=27&&m.active==m.start&&!m.flow.Success);
            else Require(m.flow.Success&&m.firstCheck>=(mode=="delayed-address"?11:5.2));
            Console.WriteLine("PASS "+mode);
        }
        foreach(string mode in "scan-delayed scan-second scan-denied scan-incompatible scan-cancel scan-change scan-connected".Split(' ')){
            var m=new MockNet(mode);m.flow.Run().GetAwaiter().GetResult();
            if(mode=="scan-delayed"||mode=="scan-second")
                Require(m.flow.Success&&m.scans==(mode=="scan-delayed"?1:2)&&m.joins.SequenceEqual(new[]{"HUNAU"}));
            else{
                Require(m.joins.Count==0&&m.portals==0);
                if(mode=="scan-connected")Require(m.flow.Success);
                if(mode=="scan-incompatible"||mode=="scan-denied")Require(m.flow.CanRetry&&m.scans==2);
            }
            Console.WriteLine("PASS "+mode);
        }
        foreach(string s in "ok existing offline form cancel timeout user-change absent refused lost error missing stuck early retry latecancel".Split(' ')){
            var m=new MockNet(s);m.flow.Run().GetAwaiter().GetResult();
            switch(s){
                case "ok":case "offline":case "existing":case "form":
                    Require(m.flow.Success&&m.active.Campus&&m.portals==(s=="form"?1:0)&&m.joins.Count==(s=="existing"?0:1));break;
                case "user-change":Require(m.active.SSID=="other"&&m.joins.Count==1);break;
                case "absent": case "missing": Require(m.joins.Count==0&&m.active==m.start);break;
                case "lost":Require(m.flow.Result.Contains("未能确认")&&m.joins.Count>1);break;
                case "retry":Require(m.portals==2&&m.flow.Success);break;
                default: Require(!m.flow.Success&&m.active==m.start&&m.flow.Result.Contains("已切回"));break;
            }
            if(s=="timeout"||s=="stuck")Require(m.portals==1&&m.t>=128&&m.firstOpen<=8.8&&m.firstOpen>=8);
            if(s=="early")Require(m.portals==1&&m.firstOpen>=3&&m.firstOpen<5);
            if(s=="cancel"||s=="user-change"||s=="error")Require(m.portals==0);
            if(s=="latecancel")Require(m.portals==1&&m.t<13);
            if(s=="absent")Require(m.scans==2&&m.flow.CanRetry&&m.t>=9);
            int count=m.portals;m.flow.OpenPortal();Require(count==m.portals);
            Console.WriteLine("PASS "+s);
        }
        Application.EnableVisualStyles();
        using(var w=new Window(new MockNet("ok"))){
            var rect=w.ClientRectangle;
            foreach(Control c in w.Controls)Require(rect.Contains(c.Bounds));
            Console.WriteLine("PASS form "+rect);
        }
        var policy=PortalProxy.Read();
        Console.WriteLine("Read-only proxy classification: eligible={0}, single loopback={1}",policy.Eligible,policy.Local);
        using(var w=new Wifi()){
            var current=w.Current();
            Console.WriteLine("Read-only: stable route candidate present="+(w.RouteKey()!=null));
            Console.WriteLine("Read-only: connected={0}, onCampus={1}, knownReturnProfile={2}, HUNAUprofile={3}, HUNAUavailable={4}",current!=null,current!=null&&current.Campus,current!=null&&w.Saved(current.Profile),w.Saved("HUNAU"),w.Visible());
        }
    }
}
