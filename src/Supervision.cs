using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;

namespace YunZhan {
public sealed class BindingRecord {
    public string Source="",Seal="",Backup="",BackupSeal="";
    public ClientNode Node;
    public bool Running,Dynamic,Failed,Unverified;
    internal BindingRecord Copy(){return (BindingRecord)MemberwiseClone();}
    internal string Status {get{return Unverified?"需重新检查":Failed?"运行失败":Running?"上次核对运行中":"上次核对已停止";}}
    internal void Validate(){
        Engine.Check(Node!=null&&((Source=="jp-hy2"&&Node.Kind=="hy2"&&!String.IsNullOrEmpty(Node.Pin))||
            (Source=="jp-ss-download"&&Node.Kind=="ss"))&&Regex.IsMatch(Seal??"",@"\A[0-9a-f]{64}\z")&&
            (Backup==""&&BackupSeal==""||Regex.IsMatch(BackupSeal??"",@"\A[0-9a-f]{64}\z")&&Regex.IsMatch(Backup??"",@"\A/root/yz-"+Source+@"-[a-z0-9_]{8}\z")),"监管记录不匹配，请核对原档案。");
        Engine.Check(!Running||!Failed&&!Unverified,"服务状态不一致。");
        Node.Validate();
    }
}
public partial class Machine {
    public bool MonitorMode,AutoSync;
    public List<BindingRecord> Bindings=new List<BindingRecord>();
    internal string AdminSource,AdminOperation;
    internal int AdminPort;
    internal bool AdminRotate;
    internal void MarkRestored(){
        foreach(var part in Instances(false))if(part.HasProfile)part.State="需检查";
        foreach(var b in Bindings){b.Running=b.Failed=false;b.Unverified=true;}
    }
    IEnumerable<int> ReservedPorts(string source){
        yield return Ssh;
        if(Feed!=null)yield return Feed.Port;
        if(NextFeed!=null)yield return NextFeed.Port;
        foreach(var n in Instances(false)){
            if(n.InUse)yield return n.Port;
            if(n.NextPort!=0)yield return n.NextPort;
        }
        foreach(var i in Imports)yield return i.Port;
        foreach(var b in Bindings)if(b.Source!=source)yield return b.Node.Port;
    }
    internal void CheckBoundPort(string source,int port){
        Engine.Check(port>=1024&&port<=65535&&!ReservedPorts(source).Contains(port),
            "目标端口与 SSH、订阅或其他节点冲突，请核对已停止和待确认节点。");
    }
    internal void ValidateModes(){
        Engine.Check(Bindings!=null&&Bindings.Count<=2&&Bindings.All(x=>x!=null)&&
            Bindings.Select(x=>x.Source).Distinct().Count()==Bindings.Count,"监管记录异常。");
        foreach(var b in Bindings){
            b.Validate();
            Engine.Check(!Imports.Any(x=>x.Id==b.Node.Id||x.Kind==b.Node.Kind&&x.Port==b.Node.Port)&&
                !Instances(false).Any(x=>x.Id==b.Node.Id||x.InUse&&x.Kind==b.Node.Kind),"已有相同节点，不能重复监管。");
        }
        Engine.Check(Extra.All(x=>x.Bindings!=null&&x.Bindings.Count==0),"请为服务器保存监管记录。");
    }
    internal string AdminRequest(){
        var prior=Bindings.SingleOrDefault(x=>x.Source==AdminSource);
        Engine.Check(External==null&&Kind=="hy2"&&(AdminSource=="jp-hy2"||AdminSource=="jp-ss-download")&&
            new[]{"adopt","check","start","stop","restart","configure","restore","upgrade","remove"}.Contains(AdminOperation)&&
            (AdminOperation=="adopt")== (prior==null),"请先核对服务监管状态。");
        if(prior!=null)prior.Validate();
        if(AdminOperation=="configure")CheckBoundPort(AdminSource,AdminPort);
        return new JavaScriptSerializer().Serialize(new {act="supervise",kind="hy2",source=AdminSource,
            reservedPorts=AdminOperation=="restore"?ReservedPorts(AdminSource).Distinct().ToArray():new int[0],
            operation=AdminOperation,backup=prior==null?"":prior.Backup,backupSeal=prior==null?"":prior.BackupSeal,seal=prior==null?"":prior.Seal,newPort=AdminPort,rotate=AdminRotate?1:0,
            access=RequestedDynamic==true?"dynamic":"fixed"});
    }
    internal BindingRecord ApplyBinding(string encoded){
        var record=new JavaScriptSerializer{MaxJsonLength=4096,RecursionLimit=5}.Deserialize<BindingRecord>(
            Encoding.UTF8.GetString(Convert.FromBase64String(encoded)));
        Engine.Check(record!=null&&record.Source==AdminSource,"服务回执来源不一致。");
        record.Validate();
        var prior=Bindings.SingleOrDefault(x=>x.Source==AdminSource);
        var n=record.Node;
        if(prior!=null){
            Engine.Check(prior.Node.Pin==n.Pin&&(AdminOperation=="restore"|| (AdminOperation=="configure"?n.Port==AdminPort:n.Port==prior.Node.Port))&&
                (AdminOperation=="restore"||AdminOperation=="configure"||AdminOperation=="upgrade"||record.Seal==prior.Seal),"配置或证书不匹配，请核实后再操作。");
            n.Id=prior.Node.Id;
            if(record.Backup==""){record.Backup=prior.Backup;record.BackupSeal=prior.BackupSeal;}
            Bindings.Remove(prior);
        }else{
            Engine.Check(AdminOperation=="adopt"&&record.Backup!="","未收到已验证的备份。");
            var old=Imports.SingleOrDefault(x=>x.Kind==n.Kind&&x.Port==n.Port);
            if(old!=null){
                Engine.Check(old.Secret==n.Secret&&old.Pin==n.Pin,"已有同端口连接信息不一致，请先在高级设置中核对。");
                n.Id=old.Id;Imports.Remove(old);
            }
        }
        if(AdminOperation!="remove")Bindings.Add(record);
        ValidateModes();
        return record;
    }
}
public partial class Shell {
#if TEST
    internal void TestServicePage(Machine m,string page){
        var sample=new ServiceList();
        sample.Append("item:unit|jp-hy2.service|active|enabled");
        sample.Append("item:unit|wg-quick@wg0.service|exited|enabled");
        sample.Append("item:unit|yunzhan-anytls.service|active|enabled");
        sample.Append("item:unit|yunzhan-hy2.service|active|enabled");
        sample.Append("listing:ok");
        listings[m.Id]=sample;
        if(page=="manage")BoundPage(m,m.Bindings.Single());
        else if(page=="advanced")Advanced(m);
        else Hub(m);
    }
#endif
    internal static string DiscoveredKind(string name){
        if(name=="jp-hy2.service")return "HY2";
        if(name=="jp-ss-download.service")return "Shadowsocks";
        if(name.StartsWith("wg-quick@")||name=="wireguard.service")return "WireGuard";
        if(name.StartsWith("hysteria"))return "HY2";
        if(name.StartsWith("sing-box"))return "sing-box";
        if(name.StartsWith("shadowsocks"))return "Shadowsocks";
        if(name.StartsWith("xray"))return "Xray";
        if(name.Length>16&&name.StartsWith("yunzhan-")&&name.EndsWith(".service")){
            int i=Array.IndexOf(Machine.Kinds,name.Substring(8,name.Length-16));
            if(i>=0)return Machine.Labels[i];
        }
        return "";
    }
    void RenderDiscovery(Machine m,StackPanel panel){
        ServiceList list;
        if(!listings.TryGetValue(m.Id,out list))return;
        foreach(var row in list.Rows.Where(r=>r.Group=="unit"&&r.State!="missing")){
            string label=DiscoveredKind(row.Name);
            if(label==""||m.Bindings.Any(x=>x.Source+".service"==row.Name)||
                m.Instances(false).Any(n=>n.InUse&&"yunzhan-"+n.Kind+".service"==row.Name))continue;
            if(row.Name=="yunzhan-hy2.service"||row.Name=="yunzhan-anytls.service"){
                string kind=row.Name=="yunzhan-hy2.service"?"hy2":"anytls";
                panel.Children.Add(Pad(Card(Split(Heading(label+"   ·   仅监控",row.Label+"   "+row.Status),
                    Lite("重新接管",()=>Reclaim(m,kind))),White,14),0,8));
                continue;
            }
            bool known=row.Name=="jp-hy2.service"||row.Name=="jp-ss-download.service";
            string note=row.Name.StartsWith("yunzhan-")?"请恢复原档案后管理":label=="WireGuard"?"独立隧道，保留原设置":"暂无兼容的监管模板";
            panel.Children.Add(Pad(Card(Split(Heading(label+"   ·   仅监控",row.Label+"   "+row.Status),
                known?(FrameworkElement)Lite("完全监管",()=>Standalone(m,row.Label,"adopt")):T(note,12,Muted)),White,14),0,8));
        }
    }
    void BoundRows(Machine m){
        foreach(var b in m.Bindings){
            var n=b.Node.AsClient(m);
            Add(Card(Split(Heading(n.Label+"   ·   完全监管",n.Net+" "+n.Port+"   "+b.Status),
                Actions(b.Running?Lite("测速",()=>Bench(m,n)):null,Btn("管理",()=>BoundPage(m,b)))),White,14),8);
        }
    }
    void Advanced(Machine m){
        Page("我的服务器","高级设置",m.Name+"   ·   自动发现不读取连接密码");
        Add(Actions(Lite("返回管理",()=>Hub(m)),Lite("备用手动导入（"+m.Imports.Count+"）",()=>ImportPage(m))));
        Add(Tip("手动导入仅保存连接信息，供测速、分享和导出使用，不授予服务控制权。需要维护时请在服务器页选择完全监管。"),12);
        Add(Actions(Btn(m.AutoSync?"关闭自动同步":"开启自动同步",()=>{
            if(!m.AutoSync&&!Ask("开启自动同步","仅更新已关联的 Clash 本地订阅。成功部署、变更或移除节点后会自动更新原文件，保留外部分流。仍需在 Clash 中重新载入。"))return;
            m.AutoSync=!m.AutoSync;
            try{Persist();}catch{m.AutoSync=!m.AutoSync;throw;}
            Advanced(m);
        }),Lite("返回管理",()=>Hub(m))),12);
        Add(Tip("订阅内含明文凭据。最后一个节点移除或配置存在冲突时保留原文件，并提示人工核对。"),10);
    }
    void NativeMode(Machine m,Machine n){
        if(!Ask(n.MonitorMode?"恢复完全监管":"解除监管",n.Label+"   "+n.Port+"\n仅改变云栈本机管理权限。保留服务、端口及原档案，不会卸载或重启。"))return;
        Engine.Snapshot(nodes);
        n.MonitorMode=!n.MonitorMode;
        try{Persist();}catch{n.MonitorMode=!n.MonitorMode;throw;}
        AutoProfile(m);Hub(m);
    }
    void BoundPage(Machine m,BindingRecord b){
        string source=b.Source;
        var n=b.Node.AsClient(m);
        Page("我的服务器",n.Label+"  /  完全监管",source+"   ·   "+n.Net+" "+n.Port);
        Add(Actions(Lite("返回管理",()=>Hub(m)),Btn("检查",()=>Standalone(m,source,"check")),
            Lite("启动",()=>Standalone(m,source,"start")),Lite("停止",()=>Standalone(m,source,"stop")),Lite("重启",()=>Standalone(m,source,"restart"))));
        var port=Field(n.Port.ToString(),5);
        var rotate=Option("生成新密码，原密码失效",false);
        var wide=Option("动态 IP · 放行任意 IPv4 来源",b.Dynamic);
        Add(Card(V(Labeled("监听端口",port),Pad(wide,0,8),Pad(rotate,0,8),Pad(Actions(Btn("应用并重启",()=>{
            int p;Engine.Check(int.TryParse(port.Text,out p)&&p>=1024&&p<=65535&&p!=m.Ssh&&(m.Feed==null||p!=m.Feed.Port)&&(m.NextFeed==null||p!=m.NextFeed.Port),"请核对端口。");
            m.CheckBoundPort(source,p);
            Standalone(m,source,"configure",p,wide.IsChecked==true,rotate.IsChecked==true);
        }),Lite("更新内核",()=>Standalone(m,source,"upgrade"))),0,12))),14);
        if(b.Backup!="")Add(Split(T("最近的服务器备份  "+b.Backup,13,Muted),Lite("恢复备份",()=>Standalone(m,source,"restore"))),10);
        Add(Actions(Lite("解除监管",()=>{
            if(!Ask("解除监管","保留远端服务和配置，仅移除本机监管及关联凭据。历史备份和已导出文件仍需妥善保管。"))return;
            Engine.Snapshot(nodes);
            var copy=m.DeepCopy();copy.Bindings.RemoveAll(x=>x.Source==source);
            SaveManaged(m,copy);AutoProfile(copy);Hub(copy);
        }),Btn("卸载服务",()=>Standalone(m,source,"remove"),"#FFF1F0","#BB3940")),15);
    }
    void SaveManaged(Machine m,Machine copy){
        Engine.Check(nodes.Contains(m),"档案已改变，请重新打开。");
        var next=nodes.Select(x=>x==m?copy:x).ToList();
        Engine.Save(Engine.StorePath,next);nodes=next;
    }
    async void Standalone(Machine m,string source,string action,int port=0,bool wide=false,bool rotate=false){
        if(busy||polling){subtitle.Text="正在刷新，请稍后再试。";return;}
        if(action=="adopt"&&m.Instances(false).Any(n=>n.InUse&&n.Kind==(source=="jp-hy2"?"hy2":"ss"))){
            MessageBox.Show("同协议已有云栈档案，已保留原服务。","云栈");return;
        }
        string title=action=="adopt"?"完全监管":action=="configure"?"应用配置":action=="restore"?"恢复备份":verbs[action];
        string warning=action=="adopt"?"将通过 SSH 校验独立服务、文件权限及防火墙，创建仅 root 可读的服务器备份，并加密保存客户端参数。不会重装或重启。":
            action=="restore"?"将从已校验的上一次服务器备份恢复程序、密码、端口和来源策略，并重启。当前配置会另行备份。":
            action=="remove"?"将停止并卸载此服务，移除配置和专属规则。旧订阅失效，服务器保留受保护备份。":
            action=="configure"?"端口 "+port+"，"+Mode(wide)+(rotate?"，重置密码":"，保留密码")+"。将启动或重启此服务，请核对云防火墙。":
            action=="upgrade"?"仅升级到已固定校验值的版本。运行中的服务会重启，已停止的服务保持停止。":"只操作所选服务。";
        if(action!="check"&&!Ask(title,m.Name+"   "+m.Host+"\n"+source+"\n\n"+warning))return;
        Busy(true);ReleaseMonitor();
        try{
            var copy=m.DeepCopy();copy.AdminOperation=action;copy.AdminSource=source;
            copy.AdminPort=port;copy.RequestedDynamic=wide;copy.AdminRotate=rotate;
            if(action!="check")Engine.Snapshot(nodes);
            if(action!="adopt"&&action!="check"){
                // A lost reply must not leave credentials marked usable.
                var prior=m.Bindings.Single(x=>x.Source==source);
                bool run=prior.Running,verified=prior.Unverified;
                prior.Running=false;prior.Unverified=true;
                try{Persist();}catch{prior.Running=run;prior.Unverified=verified;throw;}
            }
            string payload=null;
            await Task.Run(()=>{using(var session=new Engine.Batch())session.Run(copy,"supervise",x=>payload=x,()=>{});});
            var record=copy.ApplyBinding(payload);
            copy.RequestedDynamic=null;copy.AdminSource=copy.AdminOperation=null;
            SaveManaged(m,copy);
            if(action=="remove")listings.Remove(m.Id);
            history.Log(copy.Id,source+" · "+title);
            if(action!="check")AutoProfile(copy);
            Hub(copy);subtitle.Text=title+"完成。"+(record.Backup!=""?"备份  "+record.Backup:"");
        }catch(Exception ex){
            if(nodes.Contains(m)&&action!="adopt"){
                var prior=m.Bindings.SingleOrDefault(x=>x.Source==source);
                if(prior!=null){
                    prior.Running=false;prior.Unverified=true;
                    try{Persist();}catch(Exception storage){Error(storage);}
                    Hub(m);
                }
            }
            Error(ex);
        }
        finally{Busy(false);}
    }
}
}
