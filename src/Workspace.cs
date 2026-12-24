using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Path=System.IO.Path;
namespace YunZhan {
public partial class Shell {

    History history,sim;
    Preferences prefs;
    Machine watching;
    Action paint;
    DispatcherTimer clock;
    bool polling;
    Engine.Batch idleMonitor;
    int monitorReads;
    void ReleaseMonitor(){
        var old=idleMonitor;idleMonitor=null;
        if(old!=null)Task.Run(()=>old.Dispose());
    }
    int cursor;
    readonly System.Diagnostics.Stopwatch pollClock=System.Diagnostics.Stopwatch.StartNew();
    long nextPoll;
    readonly Dictionary<string,string> problems=new Dictionary<string,string>();
    History Db(Machine root){return root.Demo?sim:history;}
    static string Stamp(){return DateTime.Now.ToString("MM-dd HH:mm");}
    static WrapPanel Actions(params UIElement[] views){
        var panel=new WrapPanel();
        foreach(var view in views)if(view!=null)panel.Children.Add(Pad((FrameworkElement)view,0,4,8,4));
        return panel;
    }
    static CheckBox Option(string title,bool on){
        return new CheckBox{Content=title,Foreground=B(Ink),IsChecked=on,FontSize=14,
            VerticalAlignment=VerticalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
    }
    static ComboBox Choice(int current,params string[] list){
        return new ComboBox{ItemsSource=list,SelectedIndex=current,Height=34,MinWidth=130,FontSize=14,
            VerticalContentAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};
    }
    static FrameworkElement Stat(string label,string value){
        return Card(V(T(label,12,Muted),Pad(T(value,21,Ink,true),0,6)),White,16);
    }
    static Grid Row(params FrameworkElement[] items){
        for(int i=0;i<items.Length-1;i++)Pad(items[i],0,0,10);
        return Cols(Enumerable.Repeat(1d,items.Length).ToArray(),items);
    }
    static string SizeOf(long bytes){
        if(bytes<0)return "—";
        return bytes>=1000000000?(bytes/1e9).ToString("0.00")+" GB":bytes>=1000000?
            (bytes/1e6).ToString("0.0")+" MB":(bytes/1e3).ToString("0.0")+" KB";
    }
    static void Theme(int pick){
        dark=pick==2||pick==0&&Convert.ToInt32(Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)??1)==0;
    }
    void Init(bool preview){
        history=new History(preview);sim=new History(true);
        prefs=history.Recent<Preferences>("prefs",null,1).FirstOrDefault()??new Preferences();
        Theme(prefs.Theme);history.Trim(prefs);
        if(!preview){
            clock=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
            clock.Tick+=delegate{Tick();};clock.Start();
        }
        Closed+=delegate{ReleaseMonitor();if(clock!=null)clock.Stop();history.Dispose();sim.Dispose();};
    }
    string Warning(Machine m,Sample s){
        if(problems.ContainsKey(m.Id))return problems[m.Id];
        if(s==null&&m.LoginMode=="password")return "账号密码登录 · 请手动刷新监控";
        if(s==null)return "尚未采集 · 打开监控后可手动刷新";
        if(s.At>History.Now)return "系统时间已回调 · 请刷新监控";
        if(History.Now-s.At>600)return "上次采集已超过 10 分钟 · 请刷新";
        if(s.Disk>=90||s.Mem>=90||s.Cpu>=90)return "资源占用超过 90% · 查看性能";
        if(m.LimitGB>0&&Db(m).Total(m.Id,true)>=m.LimitGB*.9e9)return "本月已观测流量超过提醒值的 90%";
        if(m.Instances().Any(x=>x.Ready&&s.Units.ContainsKey(x.Kind)&&s.Units[x.Kind]!="active"))return "协议状态变化 · 请重新检查";
        return "上次采集  "+History.Local(s.At);
    }
    void Dashboard(){
        var block=V();Add(block);
        paint=delegate{
            block.Children.Clear();
            var all=nodes.SelectMany(m=>m.Instances()).Where(n=>n.InUse).ToList();
            var traffic=nodes.Select(m=>history.Total(m.Id,true)).Where(n=>n>=0).ToList();
            block.Children.Add(Row(Stat("服务器",nodes.Count+" 台"),Stat("上次核对可用",all.Count(n=>n.Ready)+" / "+all.Count),
                Stat("本月已观测流量",traffic.Count>0?SizeOf(traffic.Sum()):"—"),Stat("待检查",all.Count(n=>!n.Ready&&n.State!="已停止").ToString())));
            block.Children.Add(Pad(Actions(Btn("添加服务器",()=>Edit(null),Blue,White,40,"plus"),
                Lite("批量测速",SpeedPage,"speed"),Lite("组合导出",()=>Profiles(null),"down"),Lite("备份",Backup,"backup")),0,16));
            foreach(var m in nodes)block.Children.Add(Pad(ServerCard(m),0,12));
        };paint();
    }
    FrameworkElement ServerCard(Machine m){
        var s=Db(m).Last(m.Id);
        var title=V(T(m.Name,17,Ink,true),Pad(T((m.Group==""?"":m.Group+"  /  ")+(m.Demo?"离线演示":m.Host)+"   "+m.OS,12,Muted),0,5));
        var tags=new WrapPanel();
        if(!m.Demo&&!m.Instances(false).Any(x=>x.InUse))tags.Children.Add(Pad(Chip("仅监控",true),0,5,6));
        else foreach(var n in m.Instances())tags.Children.Add(Pad(Chip(n.Label+" · "+(n.Ready?"正常":n.InUse?n.State:m.Demo||n.State=="已卸载"?"未部署":"未核实"),n.Ready),0,5,6));
        var info=V(Split(Cols(new[]{1d,9},Tile("server"),Pad(title,8)),Lite("管理",()=>Hub(m),"arrow")),Pad(tags,0,10));
        if(s!=null)info.Children.Add(Pad(T("CPU  "+s.Cpu+"%      内存  "+s.Mem+"%      磁盘  "+s.Disk+"%      本月  "+SizeOf(Db(m).Total(m.Id,true)),13,Ink),0,12));
        info.Children.Add(Pad(T(Warning(m,s),12,Muted),0,9));
        return Card(info);
    }
    void Pick(Action<Machine> select){
        Page("我的服务器","我的服务器","按分组、名称或地址查找服务器");
        var field=Field("");var rows=V();
        Action refresh=delegate{
            rows.Children.Clear();
            foreach(var m in nodes.Where(x=>(x.Name+" "+x.Group+" "+x.Host+" "+x.Memo).IndexOf(field.Text,StringComparison.OrdinalIgnoreCase)>=0))
                rows.Children.Add(Pad(ServerCard(m),0,12));
        };
        field.TextChanged+=delegate{refresh();};refresh();
        Add(Split(Pad(field,0,0,12),Btn("添加服务器",()=>Edit(null),Blue,White,40,"plus")));
        Add(rows);Add(Card(Split(Heading("离线演示","不连接主机，退出后清空所有演示记录。"),Lite("打开演示",()=>select(example),"play"))),12);
    }
    void MonitorOnly(Machine m){
        Add(Actions(Btn("监控与记录",()=>Monitor(m),Blue,White,40,"pulse"),
            Lite("检查已有服务",async ()=>{
                var copy=m.DeepCopy();
                try{
                    var sample=await Inspect(copy,true);
                    var next=nodes.Select(x=>x==m?copy:x).ToList();
                    Engine.Save(Engine.StorePath,next);nodes=next;
                    StoreReading(copy,sample);Hub(copy);
                }catch(OperationCanceledException){subtitle.Text="已取消服务检查。";}
                 catch(Exception ex){Error(ex);}
            }),Lite("编辑档案",()=>Edit(m))));
        if(m.Memo!="")Add(T(m.Memo,13,Muted),8);
        var metrics=V();Add(metrics,14);
        paint=delegate{
            metrics.Children.Clear();
            var s=history.Last(m.Id);
            if(s!=null)metrics.Children.Add(Row(Stat("CPU",s.Cpu+"%"),Stat("内存",s.Mem+"%"),
                Stat("磁盘",s.Disk+"%"),Stat("TCP 连接",s.Connections.ToString())));
            metrics.Children.Add(Pad(T(Warning(m,s),13,Muted),0,10));
        };
        paint();
        Add(Card(V(Split(T("服务器状态",17,Ink,true),Chip("仅监控",true)),
            Pad(T(m.InventoryText,14,Ink),0,12),
            Pad(T("这里只采集主机指标，不接管现有服务。管理原有云栈节点请恢复对应档案。",13,Muted),0,7))),16);
        Add(Card(Split(Pad(Heading("部署协议（可选）","手动选择协议并通过预检后，仍需确认才会安装。"),0,0,12),
            Lite("选择协议",()=>Deploy(m),"plus"))),12);
        Add(Btn("移除档案",()=>Forget(m),White,Muted),14);
    }
    public void Hub(Machine m){
        Page("我的服务器",m.Name,m.Demo?"离线演示  /  数据为模拟值，操作不联网":m.Host+"   ·   SSH "+m.Ssh+"   "+m.OS,m);
        if(!m.Demo&&!m.Instances(false).Any(n=>n.InUse)){MonitorOnly(m);return;}
        var list=m.Instances();
        Add(Actions(list.Any(x=>!x.InUse)?Btn("部署协议",()=>Deploy(m),Blue,White,40,"plus"):Btn("批量管理",()=>Batch(m),Blue,White,40,"box"),Lite("网络测速",()=>Bench(m),"speed"),
            Lite("导出配置",()=>Profiles(m),"down"),Lite("监控与记录",()=>Monitor(m),"pulse")));
        if(m.Memo!="")Add(T(m.Memo,13,Muted),8);
        Add(Split(T("协议管理",18,Ink,true),list.Any(x=>x.InUse)?(UIElement)Btn("全部检查",()=>RunGroup(m,list.Where(n=>n.InUse).ToList(),"check"),Gray,Blue,34,"check"):T("选择协议开始部署",13,Muted)),14);
        foreach(var n in list){
            string hint=n.Ready?"已部署":n.Pending?"待确认":n.InUse?n.State:n.Eligible?"可部署":m.Demo||n.State=="已卸载"?"未部署":"未核实";
            string meta=n.Net+"  /  "+n.Port+"    "+(n.InUse?n.AccessLabel:"");
            var row=Cols(new[]{1.25,1,1.15},V(T(n.Label,16,Ink,true),Pad(T(meta,12,Muted),0,6)),Chip(hint,n.Ready),
                V(T(n.Speed==""?"未测速":n.Speed,14,Ink,true),Pad(T(n.Last==""?"暂无记录":n.Last,11,Muted),0,4)));
            Add(Card(Split(row,Actions(n.Ready?Lite("测速",()=>Bench(m,n)):null,
                !n.InUse?Lite("部署",()=>Deploy(m,n)):Btn("管理",()=>Manage(m,n),Blue,White,38))),White,16),9);
        }
        Add(Actions(list.Any(x=>x.InUse)&&list.Any(x=>!x.InUse)?Lite("批量管理",()=>Batch(m)):null,
             m.Demo?Lite("重置演示",()=>{sim.Dispose();sim=new History(true);example=Machine.Example();Hub(example);}):Lite("编辑档案",()=>Edit(m))),13);
        Add(T("状态为上次核对结果。网络切换或恢复备份后，请重新检查。",12,Muted),6);
    }
    void Forget(Machine m){
        if(!Ask("移除档案","仅删除本机记录，保留历史与备份。"))return;
        Engine.Snapshot(nodes);
        var next=nodes.Where(x=>x!=m).ToList();Engine.Save(Engine.StorePath,next);nodes=next;Home();
    }
    async void Tick(){
        bool minimized=WindowState==WindowState.Minimized;
        long now=pollClock.ElapsedMilliseconds;
        long interval=minimized?300000:watching==null?30000:5000;
        if(minimized)ReleaseMonitor();
        // On return to the foreground, shorten a pending five-minute wait.
        else nextPoll=Math.Min(nextPoll,now+interval);
        if(busy||polling||now<nextPoll)return;
        var target=watching;
        if(demoPage&&(target==null||!target.Demo))return;
        if(target!=null&&target.Demo&&target!=example)return;
        if(target==null||!target.Demo){
            if(!prefs.Auto||nodes.Count==0)return;
            if(target==null){
                var available=nodes.Where(x=>x.LoginMode!="password").ToList();
                if(available.Count==0)return;
                target=available[cursor++%available.Count];
            }else if(target.LoginMode=="password")return;
        }
        nextPoll=now+interval;
        polling=true;
        try{await Collect(target,true);if(!busy&&paint!=null)paint();}
        catch(Exception ex){
            problems[target.Id]="刷新失败 · "+ex.Message;
            if(IsLoaded&&!busy&&paint!=null)subtitle.Text="最近自动采集失败，可手动刷新或核对 SSH 登录。";
        }
        finally{polling=false;}
    }
    async Task Collect(Machine m,bool silent,System.Threading.CancellationToken cancel=default(System.Threading.CancellationToken)){
        Sample sample;
        if(m.Demo){
            var old=sim.Last(m.Id);long t=History.Now;
            if(old==null){
                for(int i=36;i>=1;i--){
                    long at=t-5*i;
                    var seed=new Sample{At=at,Boot="demo",Cpu=18+(int)(6*Math.Sin(i*.48)+5*Math.Cos(i*1.7)),Mem=32+i%5,Disk=23,
                        Up=760500-i*5,Connections=18+i%8,Rx=(37-i)*22000000L,Tx=(37-i)*3000000L};
                    foreach(var n in m.Instances().Where(x=>x.Ready)){
                        seed.Bytes[n.Kind]=at*(Array.IndexOf(Machine.Kinds,n.Kind)+1)*100000;
                        seed.Run[n.Kind]="demo";
                    }
                    sim.Record(m.Id,seed);
                }
                old=sim.Last(m.Id);
            }
            sample=new Sample{At=t,Boot="demo",Cpu=12+(int)(t%17),Mem=36+(int)(t%8),Disk=23,
                Up=760500+t%1000,Connections=32,Rx=100000000+(old==null?0:old.Rx),Tx=6000000+(old==null?0:old.Tx)};
            foreach(var n in m.Instances()){
                sample.Units[n.Kind]=n.Ready?"active":"inactive";
                if(n.Ready){sample.Memory[n.Kind]=12000000;sample.Restarts[n.Kind]=0;
                    sample.Bytes[n.Kind]=t*(Array.IndexOf(Machine.Kinds,n.Kind)+1)*100000;sample.Run[n.Kind]="demo";}
            }
        }else{
            var lines=new List<string>();var copy=m.DeepCopy();
            if(silent&&watching==m&&WindowState!=WindowState.Minimized){
                // A checked-out connection never belongs to another page or management action.
                var page=paint;
                var channel=idleMonitor;
                idleMonitor=null;
                if(channel==null){channel=new Engine.Batch(true);monitorReads=0;}
                bool keep=false;
                try{
                    await Task.Run(()=>channel.Run(copy,"stats",lines.Add,()=>{}));
                    keep=++monitorReads<12&&IsLoaded&&watching==m&&page==paint&&WindowState!=WindowState.Minimized;
                }finally{
                    if(keep)idleMonitor=channel;
                    else channel.Dispose();
                }
            }else{
                ReleaseMonitor();
                await Task.Run(()=>{
                    using(var session=new Engine.Batch(silent))
                        session.Run(copy,"stats",lines.Add,null,cancel:cancel);
                });
            }
            if(demoPage||!nodes.Contains(m)||!IsLoaded||m.Host!=copy.Host||m.Ssh!=copy.Ssh)return;
            sample=Sample.Parse(lines);
        }
        Db(m).Record(m.Id,sample);problems.Remove(m.Id);
    }
    public void Monitor(Machine m){
        Page("我的服务器",m.Name+"  /  监控",m.Demo?"离线演示 · 模拟采集":"统计所有非回环网卡的收发总量，实际账单以服务商为准。",m);
        watching=m;nextPoll=pollClock.ElapsedMilliseconds+5000;
        var box=V();var period=Choice(0,"实时记录","分钟均值","小时均值","每日均值");
        var metric=Choice(0,"CPU %","内存 %","磁盘 %","接收 KB/s","发送 KB/s");
        Action redraw=delegate{
            box.Children.Clear();var db=Db(m);var s=db.Last(m.Id);
            box.Children.Add(Pad(T(Warning(m,s),13,Muted),0,6,0,12));
            if(s!=null){
                box.Children.Add(Row(Stat("CPU",s.Cpu+"%"),Stat("内存",s.Mem+"%"),Stat("磁盘",s.Disk+"%"),Stat("TCP 连接",s.Connections.ToString())));
                box.Children.Add(Pad(Row(Stat("接收 / 秒",!s.RateKnown?"—":SizeOf(s.Down)),Stat("发送 / 秒",!s.RateKnown?"—":SizeOf(s.Sent)),
                    Stat("今日流量",SizeOf(db.Total(m.Id))),Stat("本月流量",SizeOf(db.Total(m.Id,true)))),0,10));
                var data=db.Series(m.Id,new[]{1,60,3600,86400}[period.SelectedIndex],50,History.Now);
                var values=data.Select(x=>String.IsNullOrEmpty(x[metric.SelectedIndex+1])?-1:double.Parse(x[metric.SelectedIndex+1])/(metric.SelectedIndex>=3?1000:1)).ToArray();
                var bars=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Height=85,Columns=Math.Max(1,values.Length)};
                double max=metric.SelectedIndex<3?100:values.Length==0?1:Math.Max(1,values.Max());
                for(int i=0;i<values.Length;i++)bars.Children.Add(new Border{Background=B(values[i]<0?Muted:Blue),Margin=M(1),MaxWidth=36,Height=values[i]<0?5:2+80*values[i]/max,
                    VerticalAlignment=VerticalAlignment.Bottom,ToolTip=History.Local(long.Parse(data[i][0]))+"   "+(values[i]<0?"缺少连续样本":values[i].ToString("0.0"))});
                box.Children.Add(Pad(Card(V(T("已运行 "+s.Up/86400+" 天 "+s.Up%86400/3600+" 小时    ·    最近 "+data.Count+" 条记录"+(values.Any(v=>v<0)?"    ·    灰色表示缺少连续样本":""),13,Muted),Pad(bars,0,9))),0,12));
                if(!m.Instances(false).Any(x=>x.InUse))return;
                var units=V(T("服务状态与今日进出流量",16,Ink,true));
                foreach(var n in m.Instances().Where(x=>x.InUse)){
                    string kind=n.Kind,state;
                    s.Units.TryGetValue(kind,out state);
                    string label=state=="active"?"运行中":state=="inactive"?"已停止":state=="failed"?"运行失败":"待检查";
                    long total=db.Total(m.Id+"-"+kind);
                    string traffic=total>=0?SizeOf(total):state!="active"?"—":s.Bytes.ContainsKey(kind)?"等待下次采样":"系统未提供计数";
                    var detail=new List<string>();
                    if(s.Memory.ContainsKey(kind))detail.Add("内存 "+SizeOf(s.Memory[kind]));
                    if(s.Restarts.ContainsKey(kind))detail.Add("自动重启 "+s.Restarts[kind]+" 次");
                    if(total>=0&&state=="active"&&!s.Bytes.ContainsKey(kind))detail.Add("当前计数不可用");
                    units.Children.Add(Pad(Split(T(n.Label+"    "+label),T(traffic,14,Muted)),0,10));
                    if(detail.Count>0)units.Children.Add(Pad(T(String.Join("    ·    ",detail),12,Muted),0,4));
                }
                units.Children.Add(Pad(T("服务流量包含转发。主机总流量独立统计。",12,Muted),0,10));
                box.Children.Add(Pad(Card(units),0,12));
            }
        };
        paint=redraw;period.SelectionChanged+=delegate{redraw();};metric.SelectionChanged+=delegate{redraw();};
        Add(Actions(Btn("立即刷新",async ()=>{
            if(polling){subtitle.Text="自动采集正在进行，请等待本次采集结束后再刷新。";return;}
            Busy(true);
            try{await Collect(m,false,m.Demo?default(System.Threading.CancellationToken):ReadProgress("正在连接 SSH，刷新监控…"));}
            catch(OperationCanceledException){problems[m.Id]="已取消刷新";}
            catch(Exception ex){problems[m.Id]="采集失败 · "+ex.Message;}
            finally{EndRead();Busy(false);}subtitle.Text=m.Demo?"离线演示 · 模拟采集":"统计所有非回环网卡的收发总量，实际账单以服务商为准。";redraw();
        }),Lite("返回管理",()=>Hub(m)),period,metric));
        if(m.Demo)Collect(m,false).GetAwaiter().GetResult();
        redraw();Add(box);
        Records(Db(m),m.Id);
    }
    void Records(History db,string id){
        var lines=db.Recent<string>("log",id,25);
        Add(Card(V(T("最近操作",16,Ink,true),Pad(T(lines.Count==0?"暂无操作记录":String.Join("\n",lines),13,Muted),0,10))),14);
    }

}
}
