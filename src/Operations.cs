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

    static readonly Dictionary<string,string> verbs=new Dictionary<string,string>{
        {"check","检查"},{"install","部署"},{"start","启动"},{"stop","停止"},{"restart","重启"},{"upgrade","更新内核"},{"repair","检查并修复"},{"remove","卸载"}};
    static string Mode(bool wide){return wide?"动态 IP · 允许任意 IPv4 来源":"固定 IP · 仅允许当前 SSH 来源";}
    public void Deploy(Machine root,Machine only=null){
        Page("我的服务器","部署协议",root.Name+"    /    可与其他协议共存。检查通过并确认后才安装。");
        var available=root.Instances().Where(x=>!x.InUse&&!root.Bindings.Any(b=>b.Node.Kind==x.Kind)&&!root.Imports.Any(i=>i.Kind==x.Kind)).ToList();
        if(available.Count==0){Add(Card(Heading("没有待部署协议","可在服务列表管理现有节点。")));Add(Lite("返回管理",()=>Hub(root)),15);return;}
        var selected=new Dictionary<Machine,CheckBox>();var ports=new Dictionary<Machine,TextBox>();
        Add(Split(T("选择一项或多项",17,Ink,true),Lite("全选",()=>{foreach(var c in selected.Values)c.IsChecked=true;})));
        string[] intro={"Hysteria 2 · UDP","用户态隧道 · UDP","REALITY + Vision · TCP","连接复用 · TCP"};
        var domain=Field(root.Instances().First(n=>n.Kind=="vless").Domain,253);
        foreach(var n in available){
            var c=Option(n.Label,n==only);selected[n]=c;
            var port=Field(n.Port.ToString(),5);port.Width=95;ports[n]=port;
            var block=V(Cols(new[]{1.1,2.3,1.2},c,T(intro[Array.IndexOf(Machine.Kinds,n.Kind)],13,Muted),H(T("端口  ",13,Muted),port)));
            if(n.Kind=="vless"){
                var sub=Pad(Labeled("获授权的独立 TLS 1.3 站点域名 · 不含协议和路径",domain),0,10);
                sub.Visibility=c.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
                c.Checked+=delegate{sub.Visibility=Visibility.Visible;};c.Unchecked+=delegate{sub.Visibility=Visibility.Collapsed;};
                block.Children.Add(sub);
            }
            Add(Card(block,White,14),9);
        }
        var wide=Option("动态 IP 模式 · 允许任意 IPv4 来源访问所选端口",false);
        Add(Card(V(wide,Pad(T("默认仅允许当前 SSH 来源。请单独核对云防火墙，不会自动放行。",12,Muted),0,8)),White,16),12);
        Add(Actions(Btn("检查并继续",()=>{
            var chosen=available.Where(n=>selected[n].IsChecked==true).ToList();
            Engine.Check(chosen.Count>0,"请至少选择一种协议。");
            var used=new HashSet<int>(root.Instances().Where(x=>x.InUse).Select(x=>x.Port)){root.Ssh};
            Engine.Check(!chosen.Any(n=>root.Imports.Any(x=>x.Kind==n.Kind)),"已有该协议的导入节点，请先核对已有服务，避免重复部署。");
            foreach(var imported in root.Imports)used.Add(imported.Port);
            if(root.Feed!=null)used.Add(root.Feed.Port);
            if(root.NextFeed!=null)used.Add(root.NextFeed.Port);
            foreach(var b in root.Bindings)used.Add(b.Node.Port);
            var values=new Dictionary<Machine,int>();
            foreach(var n in chosen){
                int p;Engine.Check(int.TryParse(ports[n].Text,out p)&&p>=1024&&p<=65535&&used.Add(p),"请为每个协议选择独立的 1024–65535 端口，避开 SSH。");
                if(n.Kind=="vless")Engine.Check(Machine.DomainOK(domain.Text.Trim().ToLowerInvariant()),"请为 VLESS 输入有效域名。");
                values[n]=p;
            }
            foreach(var n in chosen){n.Port=values[n];if(n.Kind=="vless")n.Domain=domain.Text.Trim().ToLowerInvariant();}
            RunGroup(root,chosen,"install",wide.IsChecked==true);
        }),Lite("返回管理",()=>Hub(root))),12);
    }
    void Batch(Machine root){
        Page("我的服务器","批量管理",root.Name+" · 按所选顺序逐一操作");
        var selection=new Dictionary<Machine,CheckBox>();
        foreach(var n in root.Instances().Where(x=>x.InUse&&!x.MonitorMode)){
            var c=Option(n.Label+"    "+n.Net+" "+n.Port+"    "+n.State,true);
            selection[n]=c;Add(Card(c,White,14),9);
        }
        Action<string> run=op=>RunGroup(root,selection.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToList(),op);
        Add(Actions(Lite("检查",()=>run("check")),Lite("启动",()=>run("start")),Lite("停止",()=>run("stop")),
            Lite("重启",()=>run("restart")),Btn("卸载",()=>run("remove"),"#FFF1F0","#BB3940")),16);
        Add(Lite("返回管理",()=>Hub(root)),12);
    }
    Machine ResetProfile(Machine root,Machine n){
        Engine.Check(nodes.Contains(root)&&root.Instances(false).Contains(n)&&n.CanReset,"请重新检查服务状态。");
        Engine.Snapshot(nodes);
        var updated=root.DeepCopy();
        var item=updated.Instances(false).Single(x=>x.Id==n.Id);
        item.Password=Engine.RandomHex();item.DeploymentId=item.ClientSni="";item.FinishRevision(false);item.Pin=item.PublicKey=item.Speed=item.Note="";item.State="待检查";
        item.Missing=item.Eligible=item.Pending=item.DynamicIp=item.Legacy=false;
        var next=nodes.Select(x=>x==root?updated:x).ToList();
        Engine.Save(Engine.StorePath,next);
        nodes=next;
        return updated;
    }
    public void Manage(Machine root,Machine n){
        Page("我的服务器",n.Label+"  /  "+root.Name,n.Net+" "+n.Port+"    ·    "+root.Host);
        Action<string> run=op=>RunGroup(root,new List<Machine>{n},op);
        Add(Card(V(Split(Heading(n.State,"上次操作   "+(n.Last==""?"暂无记录":n.Last)),Chip(n.AccessLabel)),
            Pad(Actions(Btn("检查连接",()=>run("check")),n.Ready?Lite("单独测速",()=>Bench(root,n)):null,
            n.Ready?Lite("导出配置",()=>Profiles(root,n)):null),0,14))));
        if(n.HasProfile&&!n.Legacy)Add(Lite("解除监管",()=>NativeMode(root,n)),10);
        if(n.CanReset){
            Add(Card(V(Heading("远端未发现服务","确认主机地址无误后，可以只重置这一个协议。"),
                Pad(Lite("备份并重置",()=>{
                    if(!Ask("重置本地凭据","当前协议将生成新凭据，不会修改主机。请确认原服务确已移除。"))return;
                    var updated=ResetProfile(root,n);AutoProfile(updated);
                    Hub(updated);
                    history.Log(root.Id,n.Label+" 已重置本地档案");
                }),0,14))),12);
        }else if(!n.Legacy&&n.HasProfile){
            var wide=Option("动态 IP 模式",n.RepairDynamic);
            if(n.Kind!="wg"&&n.AccessKnown&&n.NextPort==0){
                var endpoint=Field(n.Port.ToString(),5);
                var rotate=Option("重置连接凭据，旧凭据失效",false);
                Add(Card(V(Labeled("监听端口",endpoint),Pad(rotate,0,8),Pad(Lite("应用端口及凭据",()=>{
                    int p;Engine.Check(int.TryParse(endpoint.Text,out p)&&p>=1024&&p<=65535&&p!=root.Ssh&&(root.Feed==null||p!=root.Feed.Port)&&(root.NextFeed==null||p!=root.NextFeed.Port),"请核对端口。");
                    Engine.Check(!root.Instances().Any(x=>x!=n&&x.InUse&&x.Port==p)&&!root.Bindings.Any(x=>x.Node.Port==p)&&!root.Imports.Any(x=>x.Port==p),"目标端口已有节点。");
                    Engine.Check(p!=n.Port||rotate.IsChecked==true,"没有需要保存的改动。");
                    RunGroup(root,new List<Machine>{n},"repair",n.DynamicIp,p,rotate.IsChecked==true);
                }),0,8))),10);
            }
            if(n.NextPort!=0)Add(Tip("上次更改结果待核对，请先检查连接。"),10);
            if(!n.AccessKnown)Add(Tip("当前访问模式未确认。修复默认仅允许当前 SSH 来源。如需动态 IP，请手动勾选。"),12);
            Add(Card(V(Heading("维护","启停只影响当前服务，停止后重启主机仍可能自动启动。"),
                Pad(Actions(Lite("启动",()=>run("start")),Lite("停止",()=>run("stop")),Lite("重启",()=>run("restart")),
                    n.Ready?Lite("更新内核",()=>run("upgrade")):null,
                    Btn("卸载节点",()=>run("remove"),"#FFF1F0","#BB3940")),0,10),
                Pad(Split(wide,Lite("检查并修复",()=>RunGroup(root,new List<Machine>{n},"repair",wide.IsChecked==true))),0,12),
                Pad(T("修复会按当前选择更新访问范围并重启服务。动态模式允许任意 IPv4 来源。",12,Muted),0,8))),12);
        }else Add(Tip(n.Legacy?"旧版节点缺少文件清单，仅可检查与导出。":"部署回执不完整，已保留原凭据。请先检查连接。"),12);
        if(n.Note!="")Add(Card(V(T("最近记录",15,Ink,true),Pad(T(n.Note,13,Muted),0,8))),12);
        Add(Lite("返回管理",()=>Hub(root)),14);
    }
    async Task Execute(Engine.Batch batch,Machine root,Machine n,string op,bool? wide,Action<string> echo,System.Threading.CancellationToken cancel=default(System.Threading.CancellationToken)){
        try{
            if(op=="install"||op=="repair")n.RequestedDynamic=wide;
#if TEST
            if(testGroup){Simulate(n,op,wide??n.DynamicIp);return;}
#endif
            root.Prepare(n);
            await Task.Run(()=>batch.Run(n,op,msg=>Dispatcher.Invoke(()=>{if(msg!="source:changed")echo(msg);}),
                ()=>Dispatcher.Invoke(()=>Engine.MarkForCheck(n,op,Persist)),
                pin=>Dispatcher.Invoke(()=>Ask("恢复节点的本地档案",
                    root.Name+"  "+root.Host+"  "+n.Label+"  "+n.Port+"\n\n已核对归属及文件清单。请核对证书 SHA-256 指纹：\n"+pin+
                    "\n\n确认后只保存本地档案，不改变远端状态，跳过此协议的部署。如需修复，请返回协议管理。")),cancel));
            if(n.OS!="")root.OS=n.OS;
            n.Last=Stamp();
        }finally{n.RequestedDynamic=null;}
    }
    string ConfirmText(Machine root,List<Machine> rows,string op,bool? wide){
        string text=root.Name+"   "+root.Host+"\n\n"+String.Join("\n",rows.Select(n=>n.Label+"   "+n.Net+" "+n.Port+
            (wide.HasValue?"   "+Mode(wide.Value):"")));
        if(op=="install")text+="\n\n只安装上面列出的协议，保留其他服务。将写入独立目录、开机服务和防火墙规则。\n通用内核或自定义服务名可能无法识别协议，请确认没有重复部署，并已备份主机。";
        if(op=="upgrade")text+="\n\n将核对 sing-box 版本，已是 1.14.10 时跳过。只更新更早的稳定版，先校验下载包和现有配置，再重启所选协议。健康检查失败会尝试恢复旧内核。请先保留主机快照。";
        if(op=="repair")text+="\n\n将重新设置访问范围并重启所选服务。";
        if(wide.HasValue)text+="\n云防火墙不会自动更改。动态模式扩大公网访问范围。";
        if(op=="remove")text+="\n\n将删除所选服务、密钥及其规则。导出的旧配置将失效，无法通过恢复备份撤销。";
        return text;
    }
    static void AppendNote(Machine n,string line){
        n.Note=(n.Note+"\n"+line).Trim();
        if(n.Note.Length>3000)n.Note=n.Note.Substring(n.Note.Length-3000);
    }
    internal async void RunGroup(Machine root,List<Machine> list,string op,bool? wide=null,int port=0,bool rotate=false){
        if(busy)return;
        if(list.Any(n=>n.MonitorMode)){MessageBox.Show("请先恢复完全监管。","云栈");return;}
        if(list.Count==0){MessageBox.Show("暂无所选协议，请先选择或部署。","云栈");return;}
        if(op!="check"&&op!="install"&&list.Any(n=>n.Legacy||n.Missing||n.Pending)){
            MessageBox.Show("请先检查未确认的节点，旧节点仅支持只读操作。","云栈");return;
        }
        if(op!="check"&&list.Any(n=>n.NextPort!=0)){MessageBox.Show("请先检查上次更改结果。","云栈");return;}
        if(op!="check"&&op!="install"&&!Ask("确认"+verbs[op],ConfirmText(root,list,op,wide)+
            (port==0?"":"\n目标端口 "+port+(rotate?"，重置连接凭据":"，保留凭据")+"。请核对云防火墙。")))return;
        Page("我的服务器",verbs[op]+"协议",root.Name+"    /    首次连接请核对 SSH 主机指纹");
        var bar=new ProgressBar{Minimum=0,Maximum=list.Count,Height=6,Foreground=B(Blue)};
        var logs=V();var failed=new List<Machine>();
        Add(bar);Add(logs,12);Busy(true);
        var batch=new Engine.Batch();
        bool committed=false;
        try{
            if(op!="check")Engine.Snapshot(nodes);
            if(port!=0){
                var target=list.Single();
                target.NextPort=port;
                if(rotate)target.NextPassword=Engine.RandomHex();
            }
            var cancel=(op=="check"||op=="install")?ReadProgress("正在通过 SSH 只读检查…"):default(System.Threading.CancellationToken);
            var passed=new List<Machine>();
            foreach(var n in list){
                var status=T("正在检查…",13,Muted);
                logs.Children.Add(Pad(Card(Split(status,Chip(n.Label)),White,15),0,8));
                n.Note="";
                Action<string> echo=line=>{status.Text=line;AppendNote(n,line);};
                try{
                    await Execute(batch,root,n,op=="install"?"check":op,op=="install"?null:wide,echo,cancel);
                    cancel.ThrowIfCancellationRequested();
                    if(op=="install"&&n.InUse){
                        status.Text="已找回 "+n.Label+" 档案，已跳过部署。"+(n.State=="需检查"?"请到协议管理核对并修复。":n.State);
                        bar.Value++;
                    }else{
                        if(op=="install")Engine.Check(n.Eligible,"已有服务，请先核对档案。");
                        passed.Add(n);
                        if(op=="check"&&!n.InUse&&!n.Eligible)
                            status.Text="未发现本次部署的服务，可返回管理页更换端口并重新预检。";
                        else status.Text=(op=="upgrade"||op=="remove")?n.Note:n.State;
                    }
                }catch(OperationCanceledException){status.Text="已取消";throw;}
                catch(Exception ex){
                    echo(ex.Message);if(op=="upgrade"||op=="remove")status.Text=n.Note;
                    failed.Add(n);n.State="需检查";n.Missing=false;n.Eligible=false;
                }
                Persist();
                if(op!="install"&&op!="check"&&!failed.Contains(n))committed=true;
                history.Log(root.Id,n.Label+" · "+(op=="install"?"预检":verbs[op])+" · "+n.State);
                if(op!="install"||failed.Contains(n))bar.Value++;
            }
            EndRead();
            cancel.ThrowIfCancellationRequested();
            if(op=="install"&&passed.Count>0){
                if(!Ask("确认部署通过检查的协议",ConfirmText(root,passed,op,wide))){
                    Add(T("已取消部署。没有写入服务器。",14,Muted),12);
                }else foreach(var n in passed){
                    var status=T(n.Label+"  正在部署",13,Ink,true);Add(status,12);
                    n.Note="";
                    try{
                        await Execute(batch,root,n,"install",wide,msg=>{status.Text=n.Label+"   "+msg;AppendNote(n,msg);});
                        status.Text=(n.Label+"   已部署\n"+n.Note).TrimEnd();
                    }catch(Exception ex){
                        failed.Add(n);n.State="需检查";n.Eligible=false;
                        AppendNote(n,ex.Message);status.Text=n.Label+"   "+n.Note;
                    }
                    Persist();if(!failed.Contains(n))committed=true;
                    history.Log(root.Id,n.Label+" · 部署 · "+n.State);bar.Value++;
                }
            }
            if(committed&&failed.Count==0)AutoProfile(root);
            if(failed.Count>0)Add(Tip("未完成 "+failed.Count+" 项。其他协议保持各自的结果。回执不明时请先检查，确认后再部署。"),12);
        }catch(OperationCanceledException){Add(Tip("已取消连接，已停止后续操作。"),12);}
        catch(Exception ex){Add(Tip("已暂停后续操作。"+ex.Message+" 请先备份现有档案。"),12);}
        finally{
            EndRead();batch.Dispose();
            Busy(false);
            Add(Actions(Btn("返回管理",()=>Hub(root)),failed.Count>0?Lite("复查失败项",()=>RunGroup(root,failed,"check")):null,
                root.Instances().Any(n=>n.Ready)?Lite("立即测速",()=>Bench(root)):null,
                root.Instances().Any(n=>n.Ready)?Lite("导出配置",()=>Profiles(root)):null),15);
        }
    }

}
}
