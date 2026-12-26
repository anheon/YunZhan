using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace YunZhan {
public partial class Machine {
    // The root retains the 1.x HY2 identity, including its pin and pending state.
    public static readonly string[] Kinds={"hy2","wg","vless","anytls"};
    public static readonly string[] Labels={"HY2","WireGuard","VLESS","AnyTLS"};
    public string Kind="hy2", Domain="", PublicKey="", Group="", Memo="";
    public int LimitGB;
    public List<Machine> Extra=new List<Machine>();
    [ScriptIgnore] public Dictionary<string,string> Siblings=new Dictionary<string,string>();
    [ScriptIgnore] public bool InUse { get {return HasProfile||Pending;} }
    [ScriptIgnore] public string Label { get {return Kind=="ss"?"Shadowsocks":Labels[Array.IndexOf(Kinds,Kind)];} }
    [ScriptIgnore] public string Net { get {return Kind=="hy2"||Kind=="wg"?"UDP":"TCP";} }
    [ScriptIgnore] public string Owner="";
    public static bool KeyOK(string kind,string key){
        return Regex.IsMatch(key??"",kind=="wg"?@"\A[A-Za-z0-9+/]{43}=\z":@"\A[A-Za-z0-9_-]{43}\z");
    }
    public static bool DomainOK(string value){
        return !String.IsNullOrEmpty(value)&&value.Length<254&&Regex.IsMatch(value,@"\A(?:[a-z0-9][a-z0-9-]{0,62}\.)+[a-z]{2,63}\z");
    }
    public List<Machine> Instances(bool create=true){
        if(Kind!="hy2")return new List<Machine>{this};
        if(create)for(int i=1;i<4;i++){
            if(Extra.Any(x=>x.Kind==Kinds[i]))continue;
            var child=New();child.Kind=Kinds[i];child.Port=new[]{39184,51820,8443,9443}[i];
            Extra.Add(child);
        }
        Owner=Id;
        foreach(var child in Extra){
            child.Name=Name;child.Host=Host;child.Ssh=Ssh;child.SshAuth=SshAuth;child.KeyFile=KeyFile;child.ParentKey=ProtectedKey;
            child.Lightsail=Lightsail;child.Owner=Id;
        }
        return new[]{this}.Concat(Extra).ToList();
    }
    public Machine DeepCopy(){
        var m=Copy();
        m.Feed=Feed==null?null:Feed.Copy();m.NextFeed=NextFeed==null?null:NextFeed.Copy();
        m.ExcludedClients=new List<string>(ExcludedClients);m.Imports=new List<ClientNode>(Imports);m.Bindings=Bindings.Select(b=>b.Copy()).ToList();
        m.Extra=Extra.Select(x=>x.Copy()).ToList();m.Instances(false);
        return m;
    }
    public void Prepare(Machine selected){
        var all=Instances();
        Engine.Check(all.Contains(selected),"档案已变更，请重新选择。");
        selected.Siblings=all.Where(x=>x!=selected&&x.InUse).ToDictionary(x=>x.Kind,x=>{
            using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.ASCII.GetBytes(x.Password))).Replace("-","").ToLowerInvariant();
        });
    }
}
public static partial class Engine {
    internal static void ValidateGroup(Machine root){
        Validate(root);
        Check(root.Kind=="hy2"&&root.Extra!=null&&root.Extra.Count<=3,"服务器档案格式不正确。");
        foreach(var n in root.Extra)Check(n!=null&&n.Extra!=null&&n.Extra.Count==0&&String.IsNullOrEmpty(n.ProtectedKey)&&Machine.Kinds.Contains(n.Kind),"未知协议。");
        root.CheckFeed();root.CheckPolicy();root.ValidateImports();root.ValidateModes();
        Check(root.Extra.All(x=>x.Imports!=null&&x.Imports.Count==0),"导入节点只能保存到服务器档案。");
        var list=root.Instances(false);
        Check(list.Where(n=>n.InUse&&n.Net=="TCP").All(n=>n.Port!=root.Ssh),"已有节点端口与 SSH 端口冲突。");
        Check(list.Select(n=>n.Kind).Distinct().Count()==list.Count&&list.Select(n=>n.Id).Distinct().Count()==list.Count,"协议或身份重复。");
        foreach(var n in list){
            Validate(n);
            Check(String.IsNullOrEmpty(n.PublicKey)||Machine.KeyOK(n.Kind,n.PublicKey),"公钥格式错误。");
            if(n.Kind=="vless"&&n.InUse)Check(Machine.DomainOK(n.Domain),"请核对 VLESS 域名。");
        }
    }
    public static List<Machine> Migrate(){
        var old=System.IO.Path.Combine(Home,"nodes.v1");
        if(System.IO.File.Exists(StorePath))return Read(StorePath);
        if(!System.IO.File.Exists(old))return new List<Machine>();
        var rows=Read(old);
        foreach(var m in rows){m.Instances();if(m.HasProfile)m.State="需检查";}
        Save(StorePath,rows);
        return rows;
    }
    static string Entry(Machine n,string alias){
        Validate(n);
        Check(n.External!=null||n.Ready&&!n.Pending&&!n.Missing,"仅可导出已核对的节点。");
        var b=new StringBuilder("  - name: "+alias+"\n    server: "+n.Host+"\n    port: "+n.Port+"\n    udp: "+(n.Kind=="ss"?"false":"true")+"\n");
        if(n.External!=null)return b.Append(ClientNode.FromMachine(n).Yaml()).ToString();
        if(n.Kind=="wg"){
            Check(Machine.KeyOK(n.Kind,n.PublicKey),"缺少 WireGuard 公钥。");
            var bytes=Enumerable.Range(0,32).Select(i=>Convert.ToByte(n.Password.Substring(i*2,2),16)).ToArray();
            b.AppendLine("    type: wireguard\n    ip: 10.89.0.2\n    mtu: 1380\n    allowed-ips: ['0.0.0.0/0']");
            b.AppendLine("    private-key: '"+Convert.ToBase64String(bytes)+"'\n    public-key: '"+n.PublicKey+"'");
        }else if(n.Kind=="vless"){
            Check(Machine.KeyOK(n.Kind,n.PublicKey)&&Machine.DomainOK(n.Domain),"请检查 VLESS 公钥和域名。");
            b.AppendLine("    type: vless\n    network: tcp\n    tls: true\n    flow: xtls-rprx-vision\n    client-fingerprint: chrome");
            b.AppendLine("    uuid: '"+Guid.ParseExact(n.Password.Substring(0,32),"N")+"'\n    servername: "+n.Domain);
            b.AppendLine("    reality-opts:\n      public-key: '"+n.PublicKey+"'\n      short-id: '"+n.Password.Substring(32,16)+"'");
        }else{
            Check(n.Kind=="hy2"||n.Kind=="anytls","未知协议。");
            b.AppendLine(n.Kind=="hy2"?"    type: hysteria2\n    alpn: [h3]":"    type: anytls\n    client-fingerprint: chrome");
            b.AppendLine("    password: '"+n.Password+"'\n    sni: "+(n.ClientSni==""?"yunzhan.invalid":n.ClientSni)+"\n    fingerprint: '"+n.Pin+"'");
        }
        return b.ToString();
    }
    public static string Bundle(IEnumerable<Machine> selected,bool test=false,int port=7890){
        var list=selected.ToList();
        Check(list.Count>0&&(!test||list.Count==1),"请选择节点。");
        if(!test)return ClientProfile(list,new Machine(),false);
        var b=new StringBuilder(Header(port));
        var aliases=new List<string>();
        foreach(var n in list){
            string alias="YZ-"+(aliases.Count+1)+"-"+n.Label;
            aliases.Add(alias);b.Append(Entry(n,alias));
        }
        return b.AppendLine("rules:\n  - MATCH,"+aliases[0]).ToString();

    }
}
}
