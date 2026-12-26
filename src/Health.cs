using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace YunZhan {
public partial class Machine {
    internal bool Detailed;
    public List<string> Watched=new List<string>();
}
public sealed class ServiceRow {
    internal string Group,Name,State,Detail;
    internal string Id {get{return Group+"|"+Name;}}
    internal bool Service {get{return Group=="unit"||Group=="docker"||Group=="podman";}}
    internal bool Failed {get{return State=="failed"||State=="dead";}}
    internal bool Running {get{return State=="active"||State=="running";}}
    internal string Label {get{
        if(Group=="port")return State.ToUpperInvariant()+"  "+Name;
        if(Group=="process")return Name+"   ·   PID "+State;
        if(Group!="unit")return Name+"   ·   "+(Group=="docker"?"Docker":"Podman");
        string title=Name.Substring(0,Name.Length-8);
        switch(title){
            case "ssh":case "sshd":return "远程登录（"+title+"）";
            case "cron":return "定时任务（cron）";
            case "systemd-journald":return "系统日志（journald）";
            case "systemd-timesyncd":return "时间同步（timesyncd）";
            case "nginx":return "网站服务（Nginx）";
        }
        return title;
    }}
    internal string Status {get{
        if(Group=="port")return Detail==""?"未提供进程":Detail;
        if(Group=="process")return Detail+" MB";
        if(State=="missing")return "未检测到";
        if(Failed)return "运行失败";
        if(Running)return "运行中";
        if(State=="exited"&&Group=="unit")return "已执行";
        if(State=="activating"||State=="restarting")return "启动中";
        if(State=="deactivating")return "停止中";
        if(State=="reloading")return "重新加载中";
        if(State=="paused")return "已暂停";
        if(State=="inactive"||State=="exited"||State=="stopped"||State=="created"||State=="configured")
            return Detail=="disabled"?"未启用":"未运行";
        return "状态未知";
    }}
    internal string Startup {get{
        switch(Detail){
            case "enabled":return "开机启动";
            case "disabled":return "不随系统启动";
            case "static":return "按需启动";
            case "masked":return "已禁用";
            default:return "";
        }
    }}
}
public sealed class ServiceList {
    internal long At=History.Now;
    internal readonly List<ServiceRow> Rows=new List<ServiceRow>();
    readonly HashSet<string> ids=new HashSet<string>();
    internal string Issues="";
    internal bool Complete {get{return Issues=="ok";}}
    internal void Append(string line){
        if(line.StartsWith("listing:")){Issues=line.Substring(8);return;}
        var f=line.Substring(5).Split('|');
        if(f.Length!=4||f[1].Length==0||line.Length>270||line.Any(char.IsControl)||Rows.Count>=9000||
            !new[]{"unit","docker","podman","port","process"}.Contains(f[0]))return;
        if(f[0]=="unit"&&(!f[1].EndsWith(".service",StringComparison.Ordinal)||f[1].Length<=8))return;
        var row=new ServiceRow{Group=f[0],Name=f[1],State=f[2],Detail=f[3]};
        if(!row.Service||ids.Add(row.Id))Rows.Add(row);
    }
    internal IEnumerable<ServiceRow> Followed(Machine m){
        foreach(var row in Rows.Where(x=>x.Service&&m.Watched.Contains(x.Id)))yield return row;
        foreach(string id in m.Watched.Where(x=>!ids.Contains(x))){
            var f=id.Split('|');
            if(f.Length!=2||f[1]==""||f[0]=="unit"&&(f[1].Length<=8||!f[1].EndsWith(".service")))continue;
            var row=new ServiceRow{Group=f[0],Name=f[1],State="missing",Detail=""};
            if(row.Service)yield return row;
        }
    }
    internal string Summary(Machine m){
        var services=Rows.Where(x=>x.Service).ToList();
        var watched=services.Where(x=>m.Watched.Contains(x.Id)).ToList();
        int failed=services.Count(x=>x.Failed);
        string text=services.Count+" 项服务和容器";
        if(failed>0)text+=" · "+failed+" 项运行失败";
        if(m.Watched.Count>0){
            text+=" · 关注 "+m.Watched.Count+" 项";
            var down=watched.FirstOrDefault(x=>!x.Running);
            if(down!=null)text+=" · "+down.Label+" "+down.Status;
            else if(watched.Count<m.Watched.Count)text+=" · 部分未找到";
            else text+="，均在运行";
        }
        return text+(Complete?"":" · 信息不完整");
    }
}
public partial class Shell {
    readonly Dictionary<string,ServiceList> listings=new Dictionary<string,ServiceList>();
    void RememberListing(Machine m,Sample sample){
        if(sample.Listing!=null)listings[m.Id]=sample.Listing;
    }
    static FrameworkElement Meter(string title,int percent,string text){
        var strip=new ProgressBar{Value=percent,Maximum=100,Foreground=B(percent>=90?"#D97706":Blue),
            Background=B("#EAF1FF"),Height=6,BorderThickness=M(0)};
        return V(T(title,14,Ink,true),Pad(T(percent+"%",23,Ink,true),0,4),Pad(strip,0,9),Pad(T(text,12,Muted),0,8));
    }
    bool Historical(Machine m,long at){
        return problems.ContainsKey(m.Id)||at>History.Now||History.Now-at>600;
    }
    FrameworkElement Overview(Machine m,Sample s){
        bool stale=s==null||Historical(m,s.At);
        var status=V();
        if(s==null){status.Children.Add(T(Warning(m,s),14,Muted));return Card(status);}
        string age=History.Local(s.At);
        string up=s.Up>=86400?s.Up/86400+" 天 "+s.Up%86400/3600+" 小时":s.Up/3600+" 小时 "+s.Up%3600/60+" 分钟";
        status.Children.Add(Split(T((stale?"历史数据 · ":"更新于 ")+age+"    ·    已运行 "+up,13,Muted),
            Chip(stale?"待刷新":s.Cpu>=90||s.Mem>=90||s.Disk>=90?"占用较高":"资源使用正常",!stale&&s.Cpu<90&&s.Mem<90&&s.Disk<90)));
        string warning=Warning(m,s,true);
        if(warning!="")status.Children.Add(Pad(T(warning,14,Ink,true),0,10));
        status.Children.Add(Pad(Cols(new[]{1d,1,1},
            Pad(Meter("处理器",s.Cpu,s.Cpu>=90?"当前占用较高":"当前使用率"),0,0,14),
            Pad(Meter("内存",s.Mem,s.MemoryTotal>0?"共 "+SizeOf(s.MemoryTotal):"当前使用率"),7,0,7),
            Pad(Meter("磁盘",s.Disk,s.DiskTotal>0?"剩余 "+SizeOf(s.DiskFree):"当前使用率"),14)),0,15));
        var network=stale?"上次记录":!s.RateKnown?"等待下一次采样":"下载 "+SizeOf(s.Down)+"/s     上传 "+SizeOf(s.Sent)+"/s";
        status.Children.Add(Pad(Split(T("本月已记录流量  "+SizeOf(history.Total(m.Id,true))+(history.HasGap(m.Id)?" · 采样不完整":"")+" · 以云商账单为准",14,Ink,true),
            T(network,13,Muted)),0,16));
        return Card(status);
    }
    FrameworkElement ServiceSummary(Machine m){
        ServiceList list;
        string title=listings.TryGetValue(m.Id,out list)?list.Summary(m):"服务清单待刷新";
        string updated=list==null?"":(Historical(m,list.At)?"历史记录  ":"更新于 ")+History.Local(list.At)+"  ·  ";
        string note=m.Instances(false).Any(n=>n.InUse)?"只读查看":m.InventoryText;
        return Card(Split(Pad(V(T(title,15,Ink,true),Pad(T(updated+note,12,Muted),0,6)),0,0,8),
            Lite("查看服务",()=>Services(m),"arrow")),White,16);
    }
    async void RefreshHost(Machine m,Action done){
        if(busy||polling){subtitle.Text="正在采集，请稍后刷新。";return;}
        Busy(true);
        try{await Collect(m,false,ReadProgress("正在读取主机状态与服务…"));}
        catch(OperationCanceledException){problems[m.Id]="已取消刷新。";}
        catch(Exception ex){problems[m.Id]="未能刷新 · "+ex.Message;}
        finally{EndRead();Busy(false);}
        done();
    }
    internal void Services(Machine m){
        Page("我的服务器",m.Name+"  /  系统服务","扫描与关注只读。兼容服务须另行确认后才会完全监管。");
        watching=m;nextPoll=pollClock.ElapsedMilliseconds+5000;
        var find=Field("",100);find.MinWidth=100;
        var category=Choice(0,"全部服务","已关注","运行失败","运行中","未运行","容器","监听端口","进程 · 内存前 50");
        var order=Choice(0,"默认排序","按名称","按状态");
        int page=0;const int count=10;
        var results=V();
        Action draw=null;
        draw=delegate{
            results.Children.Clear();
            ServiceList list;
            if(problems.ContainsKey(m.Id))results.Children.Add(Pad(T(problems[m.Id],13,Muted),0,4,0,8));
            if(!listings.TryGetValue(m.Id,out list)){results.Children.Add(T("暂无服务清单，点击「刷新」读取。"));return;}
            results.Children.Add(T((Historical(m,list.At)?"历史记录，请刷新  ":"记录时间  ")+History.Local(list.At)+"    ·    "+list.Summary(m),13,Muted));
            if(!list.Complete)results.Children.Add(Pad(T("部分项目无法读取或达到显示上限。仅查询本机已运行且可访问的容器接口。",12,Muted),0,6));
            IEnumerable<ServiceRow> rows=list.Rows;
            switch(category.SelectedIndex){
                case 1:rows=list.Followed(m);break;
                case 2:rows=rows.Where(x=>x.Service&&x.Failed);break;
                case 3:rows=rows.Where(x=>x.Service&&x.Running);break;
                case 4:rows=rows.Where(x=>x.Service&&(x.Status=="未运行"||x.Status=="未启用"));break;
                case 5:rows=rows.Where(x=>x.Group=="docker"||x.Group=="podman");break;
                case 6:rows=rows.Where(x=>x.Group=="port");break;
                case 7:rows=rows.Where(x=>x.Group=="process");break;
                default:rows=rows.Where(x=>x.Service);break;
            }
            var needle=find.Text.Trim();
            if(needle!="")rows=rows.Where(x=>(x.Label+" "+x.Name+" "+x.Status).IndexOf(needle,StringComparison.OrdinalIgnoreCase)>=0);
            if(order.SelectedIndex==1)rows=rows.OrderBy(x=>x.Label);
            else if(order.SelectedIndex==2)rows=rows.OrderBy(x=>x.Status).ThenBy(x=>x.Label);
            else if(category.SelectedIndex<6)rows=rows.OrderByDescending(x=>x.Failed).ThenByDescending(x=>m.Watched.Contains(x.Id)).ThenByDescending(x=>x.Running);
            var all=rows.ToList();int last=Math.Max(0,(all.Count-1)/count);page=Math.Min(page,last);
            var prev=Lite("上一页",()=>{if(page>0)page--;draw();});prev.IsEnabled=page>0;
            var next=Lite("下一页",()=>{if(page<last)page++;draw();});next.IsEnabled=page<last;
            results.Children.Add(Split(T(all.Count+" 项   ·   第 "+(page+1)+" / "+(last+1)+" 页",13,Muted),Actions(prev,next)));
            foreach(var row in all.Skip(page*count).Take(count)){
                bool marked=m.Watched.Contains(row.Id);
                var left=V(T(row.Label,14,Ink,true));
                if(row.Startup!="")left.Children.Add(Pad(T(row.Startup,12,Muted),0,3));
                var state=T(row.Status,13,row.Running?Green:row.Failed?"#D97706":Muted,true);
                FrameworkElement content=Cols(new[]{2d,1},Pad(left,0,0,10),state);
                if(row.Group=="unit"&&(row.Name=="jp-hy2.service"||row.Name=="jp-ss-download.service")){
                    var bound=m.Bindings.SingleOrDefault(x=>x.Source+".service"==row.Name);
                    if(bound==null)left.Children.Add(Pad(Lite("完全监管",()=>Standalone(m,row.Label,"adopt")),0,6));
                    else left.Children.Add(Pad(Lite("管理服务",()=>BoundPage(m,bound)),0,6));
                }
                if(row.Service)content=Split(content,Btn(marked?"已关注":"关注",()=>{
                    var old=m.Watched;
                    m.Watched=new List<string>(old);
                    if(marked)m.Watched.Remove(row.Id);else m.Watched.Add(row.Id);
                    try{Persist();}catch{m.Watched=old;throw;}
                    draw();
                },marked?"#EAF1FF":Gray,Blue,32));
                results.Children.Add(Pad(Card(content,White,12,9),0,6));
            }
        };
        Add(Actions(Btn("刷新",()=>RefreshHost(m,draw),Blue,White,40,"pulse"),Lite("返回管理",()=>Hub(m)),category,order));
        Add(Labeled("搜索名称、端口或进程",find),10);Add(results,12);
        find.TextChanged+=delegate{page=0;draw();};
        category.SelectionChanged+=delegate{page=0;draw();};order.SelectionChanged+=delegate{page=0;draw();};
        paint=draw;draw();
    }
}
}
