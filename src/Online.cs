using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace YunZhan {
public sealed class FeedDevice {
    public string Name="",Secret="";
    internal string Digest {
        get {using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.ASCII.GetBytes(Secret))).Replace("-","").ToLowerInvariant();}
    }
}
public sealed class FeedConfig {
    public string Domain="",Revision="";
    public int Port=10443;
    public bool Auto;
    public List<FeedDevice> Devices=new List<FeedDevice>();
    internal FeedConfig Copy(){
        return new FeedConfig{Revision=Revision,Domain=Domain,Port=Port,Auto=Auto,
            Devices=Devices.Select(d=>new FeedDevice{Name=d.Name,Secret=d.Secret}).ToList()};
    }
    internal void Validate(){
        Engine.Check(Machine.DomainOK(Domain)&&Port>=1024&&Port<=65535&&Regex.IsMatch(Revision??"",@"\A[a-f0-9]{32}\z"),
            "请使用有效域名和 1024–65535 端口。");
        Engine.Check(Devices!=null&&Devices.Count<=16&&Devices.All(d=>d!=null&&!String.IsNullOrWhiteSpace(d.Name)&&
            d.Name.Length<=28&&!d.Name.Any(char.IsControl)&&Regex.IsMatch(d.Secret??"",@"\A[a-f0-9]{64}\z"))&&
            Devices.Select(d=>d.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==Devices.Count&&
            Devices.Select(d=>d.Secret).Distinct().Count()==Devices.Count,"请填写不同的设备名称，最多 16 台。");
    }
    internal string Link(FeedDevice device){
        Validate();Engine.Check(Devices.Contains(device),"设备已撤销。");
        return "https://"+Domain+":"+Port+"/s/"+device.Secret+".yaml";
    }
}
internal sealed class FeedReceipt {
    public string Revision {get;set;}
    public string Domain {get;set;}
    public int Port {get;set;}
    public int Count {get;set;}
    internal FeedConfig RemoteConfig(){
        Engine.Check(Count>=0&&Count<=16,"远端设备数量无效。");
        var config=new FeedConfig{Domain=Domain,Port=Port,Revision=Revision};
        config.Validate();
        return config;
    }
    public bool Active {get;set;}
    public Dictionary<string,long> Times {get;set;}
}
public partial class Machine {
    // An unfinished publication is persisted before SSH. A lost response must
    // be reconciled against the service revision before issuing another write.
    public FeedConfig Feed,NextFeed;
    public bool RemovingFeed;
    internal string FeedOperation;
    internal bool FeedPending {get{return NextFeed!=null||RemovingFeed;}}
    internal void CheckFeed(){
        if(Feed!=null)Feed.Validate();
        if(NextFeed!=null)NextFeed.Validate();
        Engine.Check(!RemovingFeed||Feed!=null&&NextFeed==null,"订阅操作冲突。");
        Engine.Check(Extra.All(n=>n.Feed==null&&!n.FeedPending),"订阅只能绑定服务器。");
    }
    internal string FeedRequest(){
        Engine.Check(Kind=="hy2"&&External==null&&new[]{"publish","remove","status","devices"}.Contains(FeedOperation),"订阅操作无效。");
        CheckFeed();
        var next=NextFeed;
        string profile="";
        if(FeedOperation=="devices")Engine.Check(Feed!=null&&next!=null&&next.Devices.Count<=Feed.Devices.Count,
            "请先核对设备授权。");
        if(FeedOperation=="publish"){
            Engine.Check(next!=null&&next.Port!=Ssh&&!Instances(false).Any(n=>n.InUse&&n.Net=="TCP"&&n.Port==next.Port)
                &&!Bindings.Any(b=>b.Node.Kind=="ss"&&b.Node.Port==next.Port),"请避开已有 TCP 服务与 SSH 端口。");
            if(next.Devices.Count>0){
                Engine.CheckRefresh(this,true);
                var selected=Clients().Where(n=>n.Kind!="wg"&&Included(n)).ToList();
                if(selected.Count>0){
                    var list=Engine.SubscriptionNodes(this).Where(n=>n.Kind!="wg");
                    profile=Convert.ToBase64String(Encoding.UTF8.GetBytes(Engine.ClientProfile(list,this,true)));
                }
            }
            Engine.Check(profile.Length<=240000,"订阅过大，请减少规则或节点。");
        }
        Engine.Check(FeedOperation!="remove"||Feed!=null&&RemovingFeed,"没有可移除的订阅。");
        return new JavaScriptSerializer().Serialize(new {act="feed",kind="hy2",id=Id,host=Host,operation=FeedOperation,
            expected=Feed==null?"":Feed.Revision,revision=next==null?"":next.Revision,domain=next==null?"":next.Domain,
            port=next==null?0:next.Port,devices=next==null?new string[0]:next.Devices.Select(d=>d.Digest).ToArray(),profile=profile});
    }
    internal bool UnexpectedRevision(FeedReceipt reply){
        return reply!=null&&reply.Revision!=(Feed==null?"":Feed.Revision)&&
            !(RemovingFeed&&reply.Revision=="")&&!(NextFeed!=null&&reply.Revision==NextFeed.Revision);
    }
    internal void ResolveFeed(FeedReceipt reply){
        Engine.Check(reply!=null&&reply.Times!=null&&reply.Times.Count<=16&&reply.Times.Values.All(t=>t>=0&&t<253402300800L),
            "订阅回执无效。");
        if(NextFeed!=null&&NextFeed.Revision==reply.Revision)Feed=NextFeed;
        else if(RemovingFeed&&reply.Revision=="")Feed=null;
        else Engine.Check(reply.Revision==(Feed==null?"":Feed.Revision),"远端版本与本机不符，请恢复最新档案，旧版不会覆盖远端。");
        RemovingFeed=false;NextFeed=null;
    }
}
public partial class Shell {
    internal void Online(Machine m,FeedReceipt receipt=null){
        Page("我的服务器","在线订阅",m.Name+"   ·   HTTPS   /   每台设备一个链接");
        Add(Actions(Lite("返回管理",()=>Hub(m)),Lite("订阅选项",()=>Profiles(m)),
            m.Feed!=null||m.FeedPending?Btn("核对远端状态",()=>PublishFeed(m,null,"status")):null));
        if(m.FeedPending){
            Add(Tip("上一次操作的结果尚未确认。请核对远端状态，确认前暂停分享与同步。"),12);return;
        }
        var f=m.Feed;
        if(f==null){
            var domain=Field("",253);var port=Field("10443",5);var name=Field("我的手机",28);
            Add(Card(V(Heading("启用前准备","域名 A 记录须直指本机公网 IPv4。需要服务器上已有该域名的标准 Let’s Encrypt 证书。"),
                Pad(Row(Labeled("订阅域名",domain),Labeled("独立 TCP 端口",port)),0,14),Pad(Labeled("第一台设备",name),0,12),
                Pad(Btn("启用并创建设备",()=>{
                    int p;Engine.Check(int.TryParse(port.Text,out p),"端口格式不正确。");
                    Engine.Check(m.Clients().Any(n=>n.Kind!="wg"&&m.Included(n)),"请先保存至少一个非 WireGuard 节点。");
                    var initial=new FeedConfig{Domain=domain.Text.Trim().ToLowerInvariant(),Port=p};
                    initial.Devices.Add(new FeedDevice{Name=name.Text.Trim(),Secret=Engine.RandomHex()});
                    PublishFeed(m,initial,"publish");
                }),0,16))),12);
            Add(Tip("部署独立的低权限服务，不修改防火墙。请自行核对 TCP 入站规则。没有证书时可使用「导出手机配置」。"),12);
            return;
        }
        var active=receipt==null?"上次保存的配置":receipt.Active?"服务运行中":"服务未运行";
        Add(Card(V(Heading(f.Domain+"   /   TCP "+f.Port,active+"   ·   已授权 "+f.Devices.Count+" / 16 台设备"),
            Pad(Actions(Btn("立即同步",()=>PublishFeed(m,f.Copy(),"publish")),Lite(f.Auto?"关闭自动同步":"开启自动同步",()=>{
                if(!f.Auto&&!Ask("自动同步在线订阅","节点和订阅选项变更后，将通过 SSH 发布到此服务器。所有获授权设备都能下载更新。"))return;
                f.Auto=!f.Auto;try{Persist();}catch{f.Auto=!f.Auto;throw;}Online(m,receipt);
            }),Lite("卸载在线订阅",()=>PublishFeed(m,null,"remove"))),0,10))),12);
        Add(T("只发布已保存的非 WireGuard 节点。设备共享节点密码，撤销链接后已下载的凭据仍可使用。",13,Muted),12);
        foreach(var d in f.Devices){
            long t;
            string last=receipt!=null&&receipt.Times.TryGetValue(d.Digest,out t)?
                "最近下载  "+DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime.ToString("MM-dd HH:mm"):
                "核对状态可查看服务本次启动后的下载时间";
            Add(Card(V(Heading(d.Name,last),Pad(Actions(Btn("复制 HTTPS 链接",()=>{if(Ask("复制订阅链接","链接可下载全部节点凭据。剪贴板历史可能保留副本，确认复制？"))Clipboard.SetText(f.Link(d));}),
                Lite("重置链接",()=>{var c=f.Copy();c.Devices[f.Devices.IndexOf(d)].Secret=Engine.RandomHex();PublishFeed(m,c,"devices");}),
                Lite("撤销授权",()=>{var c=f.Copy();c.Devices.RemoveAt(f.Devices.IndexOf(d));if(c.Devices.Count==0)c.Auto=false;PublishFeed(m,c,"devices");})),0,6)),White,14),8);
        }
        if(f.Devices.Count>0)Add(Lite("紧急撤销全部链接",()=>{
            var next=f.Copy();next.Devices.Clear();next.Auto=false;
            PublishFeed(m,next,"devices");
        }),10);
        if(f.Devices.Count<16){
            var name=Field("",28);
            Add(Card(V(Labeled("新设备名称",name),Pad(Btn("添加设备",()=>{
                var c=f.Copy();c.Devices.Add(new FeedDevice{Name=name.Text.Trim(),Secret=Engine.RandomHex()});PublishFeed(m,c,"publish");
            }),0,10))),10);
        }
        Add(T("证书续期后请立即同步。链接仅限本人使用，避免经过第三方订阅转换服务。",13,Muted),10);
    }
    void QueueFeed(Machine m){
        if(m.Feed==null||!m.Feed.Auto||m.FeedPending)return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
            if(!nodes.Contains(m)||m.Feed==null||!m.Feed.Auto||m.FeedPending)return;
            if(busy||polling){subtitle.Text="在线同步暂缓，请在设备管理中立即同步。";return;}
            PublishFeed(m,m.Feed.Copy(),"publish",true);
        }));
    }
    void FeedConflict(Machine m,FeedReceipt remote){
        Page("我的服务器","订阅版本冲突",m.Name+" · 保留远端现有授权");
        Add(Actions(Lite("返回管理",()=>Hub(m)),Btn("重新核对",()=>PublishFeed(m,null,"status"))));
        if(remote.Revision==""){
            Add(Tip("同一服务器未找到订阅服务。请核实主机身份后再清理本地订阅记录。"),12);
            Add(Lite("清理本地订阅记录",()=>{
                if(!Ask("清理失效记录","仅清除本机链接与待确认状态，保留节点和原备份。"))return;
                var copy=m.DeepCopy();copy.Feed=copy.NextFeed=null;copy.RemovingFeed=false;
                Engine.Snapshot(nodes);SaveManaged(m,copy);Hub(copy);
            }),10);
            return;
        }
        var observed=remote.RemoteConfig();
        Add(Card(Heading(observed.Domain+" · TCP "+observed.Port,"远端有 "+remote.Count+" 台授权设备。建议先恢复最新档案。缺少最新备份时可重新绑定，届时所有设备都需重新添加。")),12);
        Add(Btn("重新绑定并撤销全部链接",()=>PublishFeed(m,observed.Copy(),"devices",false,observed)),12);
    }
    async void PublishFeed(Machine m,FeedConfig next,string op,bool automatic=false,FeedConfig observed=null){
        if(busy||polling){subtitle.Text="正在刷新，请稍后重试。";return;}
        bool writing=op!="status";
        try{
            bool recovery=observed!=null;
            Engine.Check(!recovery||(!automatic&&op=="devices"&&next!=null&&next.Devices.Count==0),"请重新核对订阅。");
            Engine.Check(nodes.Contains(m)&&(!writing||!m.FeedPending||recovery),"请核对远端状态。");
            var request=m.DeepCopy();
            request.FeedOperation=op;
            if(recovery)request.Feed=observed;
            if(writing){
                if(next!=null)next.Revision=Guid.NewGuid().ToString("N");
                request.NextFeed=next;request.RemovingFeed=op=="remove";
                request.FeedRequest();
                string note=op=="remove"?"卸载专属订阅服务及配置，所有订阅链接失效。保留证书、代理节点和防火墙。":
                    next.Domain+"   /   TCP "+next.Port+(op=="devices"?"\n只更新授权，保留上次发布的配置。设备授权 ":"\n发布已保存的节点和规则。设备授权 ")+next.Devices.Count+" 台。重启独立订阅服务，已撤销或重置的旧链接将失效。"+
                    (m.Feed==null?"\n将读取本机证书并建立 HTTPS 服务，不修改入站规则。":"")+
                    (op=="publish"&&!m.Clients().Any(n=>n.Kind!="wg"&&m.Included(n))?"\n没有可发布的节点，暂停全部下载。":"");
                if(op=="devices"){
                    note=next.Domain+" · TCP "+next.Port+"\n"+(next.Devices.Count==0?
                        "撤销所有设备的订阅链接，清空在线配置并关闭自动同步。重新添加设备后才能下载。":
                        "将更新设备授权并重启订阅服务。证书异常时暂停下载，保留新的授权。")+
                        "\n已下载的节点凭据仍然有效。"+(recovery?"\n重新绑定会放弃本机旧授权及待确认操作。":"");
                }
                if(!automatic&&!Ask(op=="remove"?"卸载在线订阅":"发布在线订阅",m.Name+"\n"+note))return;
                if((m.Feed!=null||recovery)&&!automatic)Engine.Snapshot(nodes);
                var oldNext=m.NextFeed;bool oldRemove=m.RemovingFeed;
                m.NextFeed=next;m.RemovingFeed=request.RemovingFeed;
                try{Persist();}catch{m.NextFeed=oldNext;m.RemovingFeed=oldRemove;throw;}
            }
            Busy(true);ReleaseMonitor();
            string blob=null;
            await Task.Run(()=>{using(var channel=new Engine.Batch())channel.Run(request,"feed",s=>blob=s,()=>{});});
            var receipt=new JavaScriptSerializer{MaxJsonLength=4096,RecursionLimit=5}.Deserialize<FeedReceipt>(
                Encoding.UTF8.GetString(Convert.FromBase64String(blob)));
            var before=m.Feed;var pending=m.NextFeed;bool removing=m.RemovingFeed;
            if(!writing&&m.UnexpectedRevision(receipt)){FeedConflict(m,receipt);return;}
            m.ResolveFeed(receipt);
            try{Persist();}catch{m.Feed=before;m.NextFeed=pending;m.RemovingFeed=removing;throw;}
            if(writing)Engine.Check(m.Feed==next,"远端未应用本次修改。");
            history.Log(m.Id,"在线订阅 · "+(op=="remove"?"卸载":op=="publish"?"同步":op=="devices"?"更新授权":"状态核对"));
            if(!automatic){Online(m,receipt);if(op=="status"&&pending!=null&&m.Feed!=pending)subtitle.Text="上次修改未生效，已保留原授权。";}
            else subtitle.Text="在线订阅已更新，客户端刷新后生效。";
            if(op=="devices"&&!receipt.Active)subtitle.Text=next.Devices.Count==0?
                "已撤销全部链接，订阅已暂停。":"新授权已保存，订阅服务已暂停。请核对证书和服务后立即同步。";
        }catch(Exception ex){
            if(!automatic&&nodes.Contains(m)&&m.FeedPending)Online(m);
            MessageBox.Show("在线订阅操作未完成。请核对远端状态，旧链接可能仍有效。\n"+ex.Message,"云栈");
        }finally{Busy(false);}
    }
}
}
