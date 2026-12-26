using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace YunZhan {
internal sealed class ReclaimReceipt {
    public string Kind="",Deployment="",Secret="",Pin="",Access="",Status="";
    public int Port=0;
}
public static partial class Engine {
    // Keep the local server ID (subscription, feed and history) independent
    // from the original service ID used in owner.json and nftables.
    internal static Machine ReclaimTarget(Machine copy,string kind){
        Check((kind=="hy2"||kind=="anytls")&&!copy.Bindings.Any(b=>b.Node.Kind==kind),
              "该协议无法接管或已有监管记录。");
        var n=copy.Instances().Single(x=>x.Kind==kind);
        Check(!n.InUse&&n.NextPort==0&&n.DeploymentId==""&&n.External==null,"该协议已有档案或待核对操作。");
        return n;
    }
    internal static Machine PreviewReclaim(Machine original,string kind,string blob){
        ReclaimReceipt r;
        try{
            var json=Encoding.UTF8.GetString(Convert.FromBase64String(blob));
            r=new JavaScriptSerializer{MaxJsonLength=4096,RecursionLimit=3}.Deserialize<ReclaimReceipt>(json);
        }catch(Exception){throw new InvalidOperationException("重新接管回执不完整。");}
        Check(r!=null&&r.Kind==kind&&Regex.IsMatch(r.Deployment??"",@"\A[a-f0-9]{32}\z")&&
              Regex.IsMatch(r.Pin??"",@"\A[a-f0-9]{64}\z")&&Regex.IsMatch(r.Secret??"",@"\A[a-f0-9]{64}\z")&&
              (r.Access=="fixed"||r.Access=="dynamic")&&new[]{"ready","stopped","attention","source"}.Contains(r.Status)
              &&(r.Status!="source"||r.Access=="fixed"),"接管信息不匹配，保留原档案。");
        var copy=original.DeepCopy();
        var n=ReclaimTarget(copy,kind);
        Check(!copy.Instances(false).Any(x=>x!=n&&x.InUse&&
              (x.Net==n.Net&&x.Port==r.Port||(x.DeploymentId==""?x.Id:x.DeploymentId)==r.Deployment)),
              "同机已有相同的部署编号或监听端口。");
        var manual=copy.Imports.SingleOrDefault(x=>x.Kind==kind&&x.Port==r.Port);
        if(manual!=null){
            Check(manual.Secret==r.Secret&&manual.Pin==r.Pin&&manual.Obfs=="","已有同端口导入节点的凭据不一致，请先在高级设置中核对。");
            if(copy.ExcludedClients.Remove(manual.Id)&&!copy.ExcludedClients.Contains(n.Id))copy.ExcludedClients.Add(n.Id);
            n.ClientSni=manual.Sni;
            copy.Imports.Remove(manual);
        }
        n.DeploymentId=r.Deployment;n.Password=r.Secret;n.Pin=r.Pin;n.Port=r.Port;
        n.DynamicIp=r.Access=="dynamic";n.MonitorMode=n.Missing=n.Legacy=n.Eligible=false;
        n.State=r.Status=="ready"?"已部署":r.Status=="stopped"?"已停止":"需检查";
        n.Note=r.Status=="source"?"当前 SSH 出口与固定 IP 白名单不同。请在原网络重新检查，或核对访问范围后修复。":
               r.Status=="attention"?"运行检查未通过，请核对服务、端口和防火墙。":"";
        n.Last=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");n.Speed="";
        ValidateGroup(copy);
        return copy;
    }
    internal static Machine ReadDeployment(Machine original,string kind,bool silent=false){
        var target=ReclaimTarget(original.DeepCopy(),kind);
        string blob=null;
        using(var session=new Batch(silent))session.Run(target,"reclaim",x=>blob=x,null);
        return PreviewReclaim(original,kind,blob);
    }
}
public partial class Shell {
    async void Reclaim(Machine m,string kind){
        if(busy||polling){subtitle.Text="正在刷新，请稍后再试。";return;}
        if(!Ask("重新接管 · 只读核对",m.Name+"   "+m.Host+"\nyunzhan-"+kind+
            "\n\n通过 SSH 核对云栈部署清单、证书、端口和来源规则，读取该节点的连接密码。不会重启服务或修改服务器。核对后由你确认是否保存。"))return;
        Busy(true);ReleaseMonitor();bool saved=false;
        try{
            subtitle.Text="正在核对原部署，请稍候…";
            var copy=await Task.Run(()=>Engine.ReadDeployment(m,kind));
            var n=copy.Instances(false).Single(x=>x.Kind==kind);
            string detail=n.Label+"   "+n.Net+" "+n.Port+"   "+(n.DynamicIp?"动态 IP":"固定 IP 白名单")+"   "+n.State+"\n"+n.Note;
            string publish=!n.Ready?"暂不加入可用节点。":!copy.Included(n)?"保留原来的订阅排除设置。":
                "加入整机订阅。"+(copy.AutoSync||copy.Feed!=null&&copy.Feed.Auto?"将按已有设置自动同步。":"需要时手动同步。");
            if(!Ask("确认重新接管",m.Name+"   "+m.Host+"\n"+detail+"\n证书 SHA-256\n"+n.Pin+
                "\n\n先备份，再将凭据加密保存到当前档案。保留其他协议，合并完全匹配的手动节点。"+publish)){
                subtitle.Text="已取消，档案与服务器保持原状。";return;
            }
            Engine.Snapshot(nodes);
            SaveManaged(m,copy);saved=true;
            Hub(copy);
            string warning="";
            try{history.Log(copy.Id,n.Label+" · 重新接管 · "+n.State);}
            catch(Exception){warning="（历史记录未写入）";}
            if(n.Ready&&copy.Included(n))AutoProfile(copy);
            subtitle.Text="已重新接管 "+n.Label+" · "+(n.Note!=""?n.Note:n.State)+warning;
        }catch(Exception ex){
            subtitle.Text=saved?"接管已保存，后续刷新未完成。":"接管未完成，请核对档案。";
            Error(new InvalidOperationException(subtitle.Text+" "+ex.Message));
        }
        finally{Busy(false);}
    }
}
}
