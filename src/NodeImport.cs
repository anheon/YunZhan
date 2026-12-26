using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace YunZhan {
// A client endpoint is not a managed deployment. In particular it never has
// a deployment proof, a managed status or an SSH identity of its own.
public sealed class ClientNode {
    public string Id=Guid.NewGuid().ToString("N"),Kind="",Secret="",Pin="",Sni="",Obfs="",PublicKey="",ShortId="";
    public int Port;
    static bool Scalar(string value,int max){
        return value!=null&&value.Length<=max&&!value.Any(c=>char.IsControl(c)||c=='\u2028'||c=='\u2029'||char.IsSurrogate(c));
    }
    internal void Validate(){
        Engine.Check(Regex.IsMatch(Id??"",@"\A[a-f0-9]{32}\z")&&Port>=1&&Port<=65535&&
            Scalar(Secret,256)&&!String.IsNullOrWhiteSpace(Secret)&&Scalar(Obfs,128),"请检查节点端口和认证信息。");
        if(Kind=="ss"){
            Engine.Check(Regex.IsMatch(Secret,@"\A[A-Za-z0-9+/]{22}==\z")&&Pin==""&&Obfs==""&&PublicKey==""&&ShortId=="","SS 认证格式无效。");
            return;
        }
        Engine.Check(Machine.DomainOK(Sni),"请填写有效的 TLS 服务器名称（SNI）。");
        if(Kind=="vless"){
            Guid uuid;
            Engine.Check(Guid.TryParseExact(Secret,"D",out uuid)&&Machine.KeyOK("vless",PublicKey)
                &&Regex.IsMatch(ShortId??"",@"\A([a-f0-9]{2}){0,8}\z")&&Obfs==""&&Pin=="","请核对 VLESS Reality 参数。");
        }else{
            Engine.Check((Kind=="hy2"||Kind=="anytls"&&Obfs=="")&&PublicKey==""&&ShortId=="","不支持的节点参数。");
            Engine.Check(Pin==""||Regex.IsMatch(Pin??"",@"\A[a-f0-9]{64}\z"),"SHA-256 证书指纹无效。");
            Engine.Check(Pin!=""||Sni!="yunzhan.invalid","自签名节点缺少证书指纹。");
        }
    }
    internal Machine AsClient(Machine root){
        Validate();
        return new Machine{Id=Id,Name=root.Name,Owner=root.Id,Host=root.Host,Kind=Kind,Port=Port,External=this,Password=Engine.RandomHex()};
    }
    internal static ClientNode FromMachine(Machine m){
        if(m.External!=null){
            m.External.Validate();
            Engine.Check(m.Id==m.External.Id&&m.Kind==m.External.Kind&&m.Port==m.External.Port,"导入信息不匹配。");
            return m.External;
        }
        Engine.Validate(m);
        Engine.Check(m.Ready&&!m.Pending&&!m.Missing,"请先核对节点。");
        Engine.Check(m.Kind!="wg","WireGuard 请使用 YAML 文件导出。");
        var n=new ClientNode{Kind=m.Kind,Port=m.Port,Secret=m.Password,Sni=m.ClientSni==""?"yunzhan.invalid":m.ClientSni,Pin=m.Pin};
        if(n.Kind=="vless"){
            n.Secret=Guid.ParseExact(m.Password.Substring(0,32),"N").ToString();
            n.Sni=m.Domain;n.PublicKey=m.PublicKey;n.ShortId=m.Password.Substring(32,16);n.Pin="";
        }
        n.Validate();return n;
    }
    static string Enc(string s){return Uri.EscapeDataString(s);}
    static string Dec(string s){
        Engine.Check(!Regex.IsMatch(s,"%(?![a-fA-F0-9]{2})"),"链接转义字符不完整。");
        return Uri.UnescapeDataString(s);
    }
    internal static string Link(Machine m){
        var n=FromMachine(m);
        Engine.Check(n.Kind!="ss","Shadowsocks 请使用 YAML 导出。");
        string query="sni="+Enc(n.Sni);
        if(n.Kind=="hy2"){
            query+="&alpn=h3";
            if(n.Obfs!="")query+="&obfs=salamander&obfs-password="+Enc(n.Obfs);
        }
        if(n.Pin!="")query+=(n.Kind=="hy2"?"&pinSHA256=":"&hpkp=")+n.Pin;
        if(n.Kind=="vless")query+="&type=tcp&security=reality&encryption=none&flow=xtls-rprx-vision&fp=chrome&pbk="+n.PublicKey+"&sid="+n.ShortId;
        return (n.Kind=="hy2"?"hysteria2":n.Kind)+"://"+Enc(n.Secret)+"@"+m.Host+":"+n.Port+"/?"+query+"#"+Enc(m.Name+"-"+m.Label);
    }
    internal static ClientNode ParseLink(string input,string host){
        var match=Regex.Match(input.Trim(),@"\A(hy2|hysteria2|anytls|vless)://([^@/?#\s]+)@([0-9.]+):([0-9]{1,5})/?\?([^#\s]*)(?:#.*)?\z");
        Engine.Check(match.Success&&match.Groups[3].Value==host,"需要同一服务器 IPv4 的单节点分享链接，包含端口和 SNI。");
        var n=new ClientNode{Kind=match.Groups[1].Value,Port=int.Parse(match.Groups[4].Value),Secret=Dec(match.Groups[2].Value)};
        if(n.Kind=="hysteria2")n.Kind="hy2";
        var options=new Dictionary<string,string>();
        foreach(string pair in match.Groups[5].Value.Split('&')){
            var kv=pair.Split(new[]{'='},2);
            Engine.Check(kv.Length==2&&!options.ContainsKey(kv[0]),"分享链接存在无效或重复参数。");
            options.Add(kv[0],Dec(kv[1]));
        }
        Func<string,string> get=k=>{string v;if(!options.TryGetValue(k,out v))return "";options.Remove(k);return v;};
        n.Sni=get("sni").ToLowerInvariant();
        foreach(string k in new[]{"insecure","allowInsecure","skip-cert-verify"}){
            string flag=get(k);Engine.Check(flag==""||flag=="0"||flag=="false","链接关闭了证书校验，请使用含可信证书或指纹的链接。");
        }
        if(n.Kind=="vless"){
            Engine.Check(get("security")=="reality"&&get("flow")=="xtls-rprx-vision"&&new[]{"","tcp"}.Contains(get("type"))&&
                new[]{"","none"}.Contains(get("encryption"))&&new[]{"","chrome"}.Contains(get("fp")),"仅支持 Reality + Vision 的 TCP 节点。");
            n.PublicKey=get("pbk");n.ShortId=get("sid").ToLowerInvariant();
        }else{
            n.Pin=get(n.Kind=="hy2"?"pinSHA256":"hpkp").Replace(":","").ToLowerInvariant();
            if(n.Kind=="hy2"){
                string mode=get("obfs");n.Obfs=get("obfs-password");
                Engine.Check(mode==(n.Obfs==""?"":"salamander")&&new[]{"","h3"}.Contains(get("alpn")),"暂不支持此混淆或 ALPN 参数。");
            }
        }
        Engine.Check(options.Count==0,"链接含无法安全转换的参数，请保留原配置。");
        n.Validate();return n;
    }
    static string Quote(string s){return "'"+s.Replace("'","''")+"'";}
    internal string Yaml(){
        Validate();
        if(Kind=="ss")return "    type: ss\n    cipher: 2022-blake3-aes-128-gcm\n    password: "+Quote(Secret)+"\n";
        if(Kind=="vless")return "    type: vless\n    network: tcp\n    tls: true\n    flow: xtls-rprx-vision\n    client-fingerprint: chrome\n    uuid: '"+Secret+
            "'\n    servername: "+Sni+"\n    reality-opts:\n      public-key: '"+PublicKey+"'\n      short-id: '"+ShortId+"'\n";
        return (Kind=="hy2"?"    type: hysteria2\n    alpn: [h3]\n":"    type: anytls\n    client-fingerprint: chrome\n")+
            "    password: "+Quote(Secret)+"\n    sni: "+Quote(Sni)+"\n"+
            (Pin==""?"":"    fingerprint: "+Quote(Pin)+"\n")+
            (Obfs==""?"":"    obfs: salamander\n    obfs-password: "+Quote(Obfs)+"\n");
    }
}
public partial class Machine {
    public List<ClientNode> Imports=new List<ClientNode>();
    [ScriptIgnore] internal ClientNode External;
    internal string ImportSource,ImportAccount;
    internal Machine ImportTarget(string kind){
        var target=New();
        target.Host=Host;target.Ssh=Ssh;target.Name=Name;target.Lightsail=Lightsail;
        target.CopyIdentity(this);target.Kind=kind;target.Owner=Id;target.ParentKey=InlineKey;
        return target;
    }
    internal IEnumerable<Machine> Clients(){
        return Instances().Where(x=>x.Ready&&!x.Pending&&!x.Missing).Concat(Imports.Select(n=>n.AsClient(this))).Concat(Bindings.Where(b=>b.Running).Select(b=>b.Node.AsClient(this)));
    }
    internal void ValidateImports(){
        Engine.Check(Imports!=null&&Imports.Count<=32&&Imports.All(n=>n!=null),"导入列表异常或超过 32 项。");
        foreach(var n in Imports)n.Validate();
        Engine.Check(Imports.Select(n=>n.Id).Concat(Instances(false).Select(m=>m.Id)).Distinct().Count()==Imports.Count+1+Extra.Count&&
            Imports.Select(n=>n.Kind+"/"+n.Port).Distinct().Count()==Imports.Count,"已存在同协议、同端口的导入节点。");
    }
}
public static partial class Engine {
    static void NodeReply(Machine m,Action<string> report,IEnumerable<string> lines,Func<int> status){
        string payload=null,error=null;
        foreach(var line in lines){
            if(line.StartsWith("YZ1|error|"))error=line.Length<=320?line.Substring(10):"读取失败。";
            if(!line.StartsWith("YZ1|node|"))continue;
            Check(payload==null&&line.Length<=4105,"导入回执重复或过长。");
            payload=line.Substring(9);
        }
        Check(status()==0&&error==null&&!String.IsNullOrEmpty(payload),error??"没有收到有效的节点信息。");
        report(payload);
    }
    internal static ClientNode DecodeNode(string payload,string kind,string sni){
        ClientNode result;
        try{
            var json=Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            result=new JavaScriptSerializer{MaxJsonLength=4096,RecursionLimit=4}.Deserialize<ClientNode>(json);
        }catch(Exception){throw new InvalidOperationException("节点信息格式无效。");}
        Check(result!=null&&result.Kind==kind&&(kind=="hy2"||kind=="anytls"||kind=="vless"),"协议与所选节点不符。");
        result.Id=Guid.NewGuid().ToString("N");
        result.Sni=(sni.Trim()==""?result.Sni??"":sni.Trim()).ToLowerInvariant();
        if(result.Sni==""&&!String.IsNullOrEmpty(result.Pin))result.Sni="yunzhan.invalid";
        result.Validate();return result;
    }
}
}
