using System;
using System.Text;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

[assembly:AssemblyTitle("云栈 VPS 助手")]
[assembly:AssemblyDescription("私人 VPS 部署、测速与配置管理")]
[assembly:AssemblyProduct("云栈 VPS 助手")]
[assembly:AssemblyCompany("YunZhan contributors")]
[assembly:AssemblyCopyright("Copyright (c) 2026 YunZhan contributors")]
[assembly:AssemblyVersion("3.5.1.0")]
[assembly:AssemblyFileVersion("3.5.1.0")]
namespace YunZhan {
public partial class Machine {
 public string DeploymentId="",ClientSni="";
 public string Id="",Name="",Host="",KeyFile="",Password="",Pin="",State="待检查",Note="",OS="",Capacity="",Last="",Speed="";
 // The last read-only observation conveys no ownership or install permission.
 public string Inventory="";
 internal string InventoryText {get{
    switch(Inventory){
        case "hy2":return "检测到 HY2 / Hysteria 服务或残留，已保留原状。";
        case "present":return "发现已有服务、配置或防火墙规则，已保留原状。";
        case "clear":return "未发现已知服务冲突。部署前仍会重新检查。";
        case "unknown":return "部分服务信息无法读取，仍可监控主机。";
        default:return "尚未检查已有服务。";
    }
 }}
 public int Ssh=22,Port=39184,NextPort;
 public string NextPassword="";
 internal void FinishRevision(bool updated){
    if(NextPort==0)return;
    if(updated){Port=NextPort;if(NextPassword!="")Password=NextPassword;}
    NextPort=0;NextPassword="";
 }
 public bool Eligible,Legacy;
 public bool Pending,Lightsail,DynamicIp;
 [ScriptIgnore] public bool? RequestedDynamic;
 [ScriptIgnore] public bool Missing;
 [ScriptIgnore] public bool CanReset {get{return Missing&&State=="未发现服务"&&HasProfile&&!Pending;}}
 internal void BeginCheck(){
    Missing=Eligible=false;
    if(HasProfile)State="需检查";
 }
 public bool HasProfile {get{return Regex.IsMatch(Pin??"",@"\A[0-9a-f]{64}\z");}}
 public bool Ready {get{return State=="已部署"&&HasProfile&&!MonitorMode;}}
 [ScriptIgnore] public bool AccessKnown {get{return !Missing&&!Pending&&(Ready||State=="已停止"&&HasProfile);}}
 [ScriptIgnore] public bool RepairDynamic {get{return AccessKnown&&DynamicIp;}}
 [ScriptIgnore] public string AccessLabel {get{return !AccessKnown?"访问模式未确认":DynamicIp?"动态 IP":"固定 IP";}}
 public void Reopen(){
    Eligible=false;Missing=false;
    if(Pending||State=="未发现服务")State="需检查";
    if(State=="检查通过"||(State=="已部署"&&!HasProfile))State="待检查";
 }
 public Machine Copy(){return (Machine)MemberwiseClone();}
 public static Machine New(){return new Machine{Id=Guid.NewGuid().ToString("N"),Password=Engine.RandomHex()};}
}
public static partial class Engine {
 public static string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"YunZhanVPS");
 public static string StorePath {get{return Path.Combine(Home,"nodes.v2");}}
 public static string Script(){using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("remote.py"),Encoding.UTF8))return r.ReadToEnd().Replace("\r\n","\n");}
 public static string RandomHex(){var a=new byte[32];using(var rng=new RNGCryptoServiceProvider())rng.GetBytes(a);return BitConverter.ToString(a).Replace("-","").ToLowerInvariant();}
 public static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
 public static void Validate(Machine m){
   Check(m!=null,"请选择真实档案。");
   Check((m.NextPort==0&&m.NextPassword=="")||(m.NextPort>=1024&&m.NextPort<=65535&&m.NextPort!=m.Ssh&&
        (m.NextPassword==""||Regex.IsMatch(m.NextPassword??"",@"\A[a-f0-9]{64}\z"))),"待核对的配置无效。");
   Check(m.Watched!=null&&m.Watched.Count<=512&&m.Watched.All(item=>!String.IsNullOrEmpty(item)&&item.Length<=165&&!item.Any(char.IsControl)),"关注服务清单无效或超过 512 项。");
   Check(Regex.IsMatch(m.Id??"",@"\A[0-9a-f]{32}\z")&&Regex.IsMatch(m.Password??"",@"\A[a-f0-9]{64}\z"),"凭据不完整。");
   Check(m.ClientSni==""||((m.Kind=="hy2"||m.Kind=="anytls")&&m.HasProfile&&Machine.DomainOK(m.ClientSni)),"节点 SNI 无效。");
   Check(m.DeploymentId==""||((m.Kind=="hy2"||m.Kind=="anytls")&&m.HasProfile&&Regex.IsMatch(m.DeploymentId??"",@"\A[a-f0-9]{32}\z")),"原部署身份无效。");
   Check(!String.IsNullOrWhiteSpace(m.Name)&&m.Name.Length<=42&&!m.Name.Any(char.IsControl),"请填写 1 至 42 个字符的名称。");
   IPAddress ip=null;
   Check(!String.IsNullOrEmpty(m.Host)&&IPAddress.TryParse(m.Host,out ip)&&ip.AddressFamily==AddressFamily.InterNetwork&&ip.ToString()==m.Host,"请填写标准的公网 IPv4 地址。");
   var a=ip.GetAddressBytes();int x=a[0],y=a[1],z=a[2];
   Check(!(x==0||x==10||x==127||x>=224||(x==169&&y==254)||(x==172&&y>=16&&y<=31)||(x==100&&y>=64&&y<=127)||(x==192&&(y==168||(y==0&&(z==0||z==2))))||(x==198&&(y==18||y==19||(y==51&&z==100)))||(x==203&&y==0&&z==113)),"仅接受公网 IPv4，不支持内网或示例地址。");
   Check(m.Ssh>0&&m.Ssh<65536&&m.Port>=(m.External==null?1024:1)&&m.Port<65536,"SSH 端口范围 1–65535，节点端口范围 1024–65535。");
   Check(String.IsNullOrEmpty(m.KeyFile)||(Regex.IsMatch(m.KeyFile,@"^[a-zA-Z]:\\")&&!m.KeyFile.Any(char.IsControl)&&!m.KeyFile.Contains("\"")&&!m.KeyFile.EndsWith("\\")&&!m.KeyFile.EndsWith(".pub",StringComparison.OrdinalIgnoreCase)),"请选择本机 SSH 私钥文件，不能选择 .pub 公钥。");
   Check(m.SshAuth==""||m.SshAuth=="key"||m.SshAuth=="password"&&!m.HasIdentity,"SSH 登录方式与私钥不匹配，请编辑档案。");
   Check(m.InlineKey.Length<=100000&&(m.InlineKey==""||String.IsNullOrEmpty(m.KeyFile)),"请只选择一种 SSH 私钥来源。");
   Check(String.IsNullOrEmpty(m.Pin)||m.HasProfile,"证书指纹无效。");
 }
 public static void Atomic(string path,byte[] bytes){
   var tmp=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".tmp");
   try{using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))s.Write(bytes,0,bytes.Length);
     if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
   }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 public static void Save(string path,List<Machine> list){
   var rows=list.ToList();ValidateRows(rows);
   var raw=Encoding.UTF8.GetBytes("YZ2\n"+new JavaScriptSerializer().Serialize(rows));
   var enc=ProtectedData.Protect(raw,null,DataProtectionScope.CurrentUser);
   Check(enc.Length<4194304,"档案超过 4 MB，原文件未改动。");
   Directory.CreateDirectory(Path.GetDirectoryName(path));Atomic(path,enc);
 }
 public static void ExportBackup(string path,List<Machine> list){
   Check(String.Equals(Path.GetExtension(path),".yzbak",StringComparison.OrdinalIgnoreCase),"请将备份保存为 .yzbak 文件。");
   Check(!File.Exists(path),"文件已存在，请为备份选择新文件名。");
   string staging=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".part");
   try{Save(staging,BackupRows(list));Read(staging);File.Move(staging,path);}
   finally{if(File.Exists(staging))File.Delete(staging);}
 }
 static void ValidateRows(List<Machine> rows){
   Check(rows!=null,"备份结构错误。");
   foreach(var m in rows)ValidateGroup(m);
   Check(rows.Select(x=>x.Host).Distinct().Count()==rows.Count,"档案内有重复地址。");
   Check(rows.Select(x=>x.Id).Distinct().Count()==rows.Count,"档案内有重复编号。");
 }
 public static List<Machine> Merge(List<Machine> existing,List<Machine> imported){
   ValidateRows(existing);ValidateRows(imported);
   var list=new List<Machine>(existing);
   foreach(var m in imported){
      if(list.Any(y=>m.Id==y.Id||m.Host==y.Host||String.Equals(m.Name,y.Name,StringComparison.OrdinalIgnoreCase)))continue;
      var copy=m.DeepCopy();copy.Reopen();copy.MarkRestored();list.Add(copy);
   }
   return list;
 }
 public static List<Machine> Upsert(List<Machine> list,Machine existing,Machine edited){
    var m=edited.DeepCopy();Validate(m);
    string previous=existing==null?null:existing.Id;
    if(existing!=null){
        Check(list.Any(x=>x.Id==previous)&&m.Id==previous,"原档案已变化，请重新打开。");
        Check(existing.Host==m.Host||existing.Feed==null&&existing.NextFeed==null,"请先移除在线订阅。");
        Check(existing.Imports.Count==0&&existing.Bindings.Count==0||existing.Host==m.Host,"请先移除已导入的本地节点，再更换服务器地址。");
        Check(!existing.Instances(false).Any(x=>x.InUse)||(existing.Host==m.Host&&existing.Port==m.Port),"节点未确认移除，不能替换地址或端口。");
        if(existing.Host!=m.Host){
           // Keep the editable server fields only. Each host owns all four identities.
           var fresh=Machine.New();
           fresh.Name=m.Name;fresh.Host=m.Host;fresh.Port=m.Port;fresh.Ssh=m.Ssh;
           fresh.CopyIdentity(m);fresh.Lightsail=m.Lightsail;
           fresh.Group=m.Group;fresh.Memo=m.Memo;fresh.LimitGB=m.LimitGB;
           fresh.Instances();m=fresh;
        }
    }
    foreach(var part in m.Instances(false))part.Reopen();
    if(!m.Pending&&!m.HasProfile)m.State="待检查";
    var next=list.Where(x=>x.Id!=previous).ToList();
    Check(!next.Any(x=>String.Equals(x.Name,m.Name,StringComparison.OrdinalIgnoreCase)||x.Host==m.Host),"此名称或地址已有档案。");
    next.Insert(0,m);ValidateRows(next);return next;
 }
 public static Machine ForgetMissing(Machine m){
    Check(m.CanReset,"请先重新检查并确认原服务已经移除。");
    var fresh=Machine.New();fresh.Name=m.Name;fresh.Host=m.Host;fresh.Port=m.Port;
    fresh.Ssh=m.Ssh;fresh.CopyIdentity(m);fresh.Lightsail=m.Lightsail;return fresh;
 }
 public static List<Machine> Read(string path){
   var size=new FileInfo(path).Length;
   Check(size>0&&size<4194304,"档案为空或体积异常。");
   try{
     string s=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser));
     Check(s.StartsWith("YZ2\n",StringComparison.Ordinal)||s.StartsWith("YZ1\n",StringComparison.Ordinal),"文件版本不受支持。");
     var l=new JavaScriptSerializer().Deserialize<List<Machine>>(s.Substring(4));
     ValidateRows(l);foreach(var m in l)foreach(var part in m.Instances(false))part.Reopen();return l;
   }catch(CryptographicException){throw new InvalidDataException("解密失败。请确认备份完整，并使用创建备份时的电脑和 Windows 账号。");}
 }
 public static string Recover(List<Machine> good){
   Check(good.Count>0,"备份中没有可恢复的档案。");
   string old=StorePath+".unreadable-"+Guid.NewGuid().ToString("N").Substring(0,10);
   File.Copy(File.Exists(StorePath)?StorePath:Path.Combine(Home,"nodes.v1"),old,false);
   Save(StorePath,good);return old;
 }
 public static string Profile(Machine m,bool test,int port){
   return Bundle(new[]{m},test,port);
 }
 static string Header(int port){
   var b=new StringBuilder();
   b.AppendLine("# YunZhan · Private profile · Never share this file");
   b.AppendLine("mixed-port: "+port+"\nallow-lan: false\nbind-address: 127.0.0.1\nipv6: false\nmode: rule\nlog-level: error\ntun:\n  enable: false");
   return b.AppendLine("proxies:").ToString();
 }
 public static string Payload(Machine m,string op){
   return Script().Replace("__REQUEST_JSON__",Request(m,op));
 }
 static string Request(Machine m,string op){
   Validate(m);Check(new[]{"check","install","repair","remove","start","stop","restart","upgrade","stats","inspect","import-node","supervise","feed","reclaim"}.Contains(op),"未知操作。");
   if(op=="reclaim"){
       Check((m.Kind=="hy2"||m.Kind=="anytls")&&!m.InUse&&m.NextPort==0&&m.External==null,"已有管理记录或不支持此协议。");
       return new JavaScriptSerializer().Serialize(new {act=op,kind=m.Kind});
   }
   if(op=="feed")return m.FeedRequest();
   if(op=="supervise")return m.AdminRequest();
   if(op=="import-node"){
       Check(!String.IsNullOrEmpty(m.ImportSource)&&m.ImportAccount!=null&&m.ImportAccount.Length<=80,"请先选择配置来源。");
       return new JavaScriptSerializer().Serialize(new {act=op,kind=m.Kind,source=m.ImportSource,account=m.ImportAccount});
   }
   if(op=="stats"&&m.Detailed)return new JavaScriptSerializer().Serialize(new {act=op,kind=m.Kind,detail=true});
   if(op=="inspect"||op=="stats")return new JavaScriptSerializer().Serialize(new {act=op,kind=m.Kind});
   string proof;
   using(var hash=SHA256.Create())proof=BitConverter.ToString(hash.ComputeHash(Encoding.ASCII.GetBytes(m.Password))).Replace("-","").ToLowerInvariant();
   string nextProof=proof;
   if(m.NextPassword!="")using(var h=SHA256.Create())nextProof=BitConverter.ToString(h.ComputeHash(Encoding.ASCII.GetBytes(m.NextPassword))).Replace("-","").ToLowerInvariant();
   var data=new {newPort=(op=="repair"||op=="check")?m.NextPort:0,newProof=nextProof,newKey=op=="repair"?m.NextPassword:"",kind=m.Kind,domain=m.Domain,siblings=m.Siblings,act=op,id=m.DeploymentId==""?m.Id:m.DeploymentId,port=m.Port,access=RequestedAccess(m,op)?"dynamic":"fixed",key=op=="install"?m.Password:"",proof=proof,pin=m.Pin??"",pending=m.Pending?1:0,
       expected_public=op=="repair"&&(m.Kind=="wg"||m.Kind=="vless")?(m.PublicKey??""):""};
   return new JavaScriptSerializer().Serialize(data);
 }
 static bool RequestedAccess(Machine m,string op){
    return m.RequestedDynamic??(op=="repair"?m.RepairDynamic:m.DynamicIp);
 }
 public static void AcceptReply(Machine m,string op,string result,string value,int exitCode){
    Check(exitCode==0,"SSH 会话中断或指令执行失败。请重新检查服务器。");
    if(result=="attention"&&op=="check"&&m.NextPort!=0&&m.HasProfile&&m.Pin==value){
        m.State="需检查";m.Eligible=m.Missing=m.Pending=false;return;
    }
    if(result=="attention"&&op=="check"&&m.Pending&&!m.HasProfile&&Regex.IsMatch(value??"",@"\A[a-f0-9]{64}\z")){
        m.Pin=value;m.State="需检查";m.Eligible=m.Missing=m.Pending=false;return;
    }
    if(result=="stopped"&&(op=="stop"||op=="check")&&m.HasProfile&&m.Pin==value){
        m.State="已停止";m.Eligible=m.Missing=m.Pending=false;return;
    }
    if(result=="ready"&&(op=="install"||op=="repair"||op=="check"||op=="start"||op=="restart"||op=="upgrade")&&Regex.IsMatch(value??"",@"\A[a-f0-9]{64}\z")){
        Check(!m.HasProfile||m.Pin==value,"证书指纹已变化，请先核实。已保留原档案。");
        m.Pin=value;m.State="已部署";m.Eligible=m.Missing=m.Pending=false;return;
    }
    if(result=="absent"&&op=="check"&&m.HasProfile){
        m.State="未发现服务";m.Missing=true;m.Eligible=m.Pending=false;return;
    }
    if(result=="notinstalled"&&value=="OK"&&op=="check"&&m.Pending&&!m.HasProfile){
        // The old attempt left no service. A new port still needs a full preflight.
        m.State="待检查";m.Eligible=m.Missing=m.Pending=m.DynamicIp=false;return;
    }
    if(result=="eligible"&&op=="check"){
        Check(!m.HasProfile,"服务器上没有找到已记录的节点。已保留原档案，请核实主机。");
        m.Eligible=true;m.Pending=m.Missing=false;m.State="检查通过";return;
    }
    if(result=="removed"&&op=="remove"){
        m.DeploymentId=m.ClientSni="";m.FinishRevision(false);m.PublicKey="";m.State="已卸载";m.Pin="";m.Eligible=m.Pending=m.Missing=false;m.Password=RandomHex();m.Speed="";return;
    }
    throw new InvalidDataException("没有收到与本次操作匹配的结果，请重新检查。");
 }
 internal static void MarkForCheck(Machine m,string op,Action persist){
    Check(new[]{"install","repair","remove","start","stop","restart","upgrade"}.Contains(op),"操作无效。");
    var prior=m.Copy();
    m.Pending=op=="install";m.State="需检查";m.Eligible=false;
    try{persist();}catch{m.Pending=prior.Pending;m.State=prior.State;m.Eligible=prior.Eligible;throw;}
 }
 internal static string Destination(Machine m){
    Validate(m);
    // The shell expands SSH_CONNECTION into four space-delimited fields before sudo clears it.
    return (m.Lightsail?"admin@":"root@")+m.Host+" \""+
       (m.Lightsail?"sudo -n /usr/bin/python3 -I -X utf8 -u - $SSH_CONNECTION":"python3 -I -X utf8 -u -")+"\"";
 }
 static void Authorize(Machine m,string op){
    Validate(m);
    Check(m.External==null,"导入节点没有远端管理权限。");
    Check(!m.MonitorMode||op=="stats"||op=="inspect"||op=="import-node"||op=="reclaim"||op=="supervise"||op=="feed","仅监控模式不允许管理服务。");
    Check(op!="upgrade"||m.Ready,"请先检查并启动节点。");
    Check(op!="install"||(m.Eligible&&!m.HasProfile&&!m.Pending),"请先检查服务器。");
    Check(op=="check"||op=="install"||op=="stats"||op=="inspect"||op=="import-node"||op=="reclaim"||op=="supervise"||op=="feed"||(m.HasProfile&&!m.Legacy&&!m.Missing),"只能管理已核对身份的专属节点。");
 }
 internal static ProcessStartInfo Connection(Machine m,bool silent,int size,string channel,string sessionPath=null,bool cached=false){
    string ssh=Path.Combine(Environment.SystemDirectory,@"OpenSSH\ssh.exe");
    Check(File.Exists(ssh),"请在 Windows 可选功能中安装 OpenSSH 客户端。");
    Directory.CreateDirectory(Home);
    string identity=sessionPath??m.KeyFile;
    Check(m.InlineKey==""||sessionPath!=null,"未能载入旧版档案中的 SSH 私钥。");
    string key="";
    if(m.LoginMode=="key"){
        Check(!String.IsNullOrEmpty(identity)&&File.Exists(identity),"SSH 私钥缺失，请编辑档案并重新选择私钥文件。");
        key=" -o IdentitiesOnly=yes -o PreferredAuthentications=publickey -i \""+identity+"\"";
    }else if(m.LoginMode=="password"){
        Check(!silent||cached,"请手动刷新并勾选本次运行记住密码。");
        key=" -o PubkeyAuthentication=no -o PreferredAuthentications=password,keyboard-interactive";
    }
    string target=Destination(m);
    if(size>0)target=target.Replace("-u -", "-u -c 'import sys;exec(sys.stdin.buffer.read("+size+"))'");
    string args="-F none -T -o StrictHostKeyChecking="+(silent?"yes":"ask")+" -o UserKnownHostsFile=hosts -o HashKnownHosts=yes -o GlobalKnownHostsFile=none -o UpdateHostKeys=no -o NumberOfPasswordPrompts=1 -o FingerprintHash=sha256 -o ConnectTimeout=14 -o ServerAliveInterval=20 -o ServerAliveCountMax=3"+key+" -p "+m.Ssh+" "+target;
    if(silent&&!cached)args="-o BatchMode=yes "+args;

    var info=new ProcessStartInfo(ssh,args){WorkingDirectory=Home,UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
    var env=info.EnvironmentVariables;
    env["SSH_ASKPASS_REQUIRE"]=silent&&!cached?"never":"force";
    if(!silent||cached){
        // Windows OpenSSH may misdecode non-ASCII SSH_ASKPASS paths. Use
        // the exact executable in its own directory, never a PATH search.
        string exe=Assembly.GetExecutingAssembly().Location;
        info.WorkingDirectory=Path.GetDirectoryName(exe);
        string hosts=Path.GetFullPath(Path.Combine(Home,"hosts")).Replace('\\','/').Replace("%","%%");
        info.Arguments=args.Replace("UserKnownHostsFile=hosts","\"UserKnownHostsFile=\\\""+hosts+"\\\"\"");
        env["SSH_ASKPASS"]=@".\"+Path.GetFileName(exe);
        env["DISPLAY"]=":0";
        env["YUNZHAN_SSH_EVENT"]=channel;
        env["YUNZHAN_SSH_SILENT"]=silent?"1":"0";
        env["YUNZHAN_SSH_TARGET"]=(m.Lightsail?"admin@":"root@")+m.Host+":"+m.Ssh;
    }
    return info;
 }
 // Do not echo arbitrary SSH banners, local paths or server output into the history.
 internal static string SshError(string line,bool privateKey=false){
    var s=(line??"").ToLowerInvariant();
    if(s.Contains("remote host identification has changed"))return "SSH 主机指纹已变化，已阻止连接。请先向服务商核实。";
    if(s.Contains("ssh_askpass:"))return "无法打开 SSH 登录窗口。请检查云栈安装目录和 Windows OpenSSH 客户端。";
    if(s.Contains("host key verification failed"))return "SSH 主机指纹未通过验证，请先核实主机身份。";
    if(s.Contains("incorrect passphrase")||s.Contains("bad passphrase"))return "私钥解锁失败，请核对所选私钥和私钥口令。";
    if(s.Contains("unprotected private key file")||s.Contains("bad permissions"))return "私钥文件权限过宽，OpenSSH 已拒绝使用。请在「编辑档案」中检查并修复权限。";
    if(s.Contains("load key")&&s.Contains("invalid format"))return "私钥格式无效，请选择 OpenSSH 支持的私钥文件。";
    if(s.Contains("permission denied")){
        if(privateKey)return "SSH 登录失败，请在「编辑档案」中核对登录账号和私钥，并检查私钥口令与服务器授权公钥。";
        if(s.Contains("(publickey)"))return "SSH 登录失败，当前账号和端口仅返回公钥认证。请核对账号和端口，选择「SSH 密钥登录」及命令中 -i 后的私钥文件。";
        return "SSH 登录失败，请核对账号和密码，并确认服务器允许密码登录。";
    }
    if(s.Contains("connection refused"))return "SSH 连接被拒绝，请核对 SSH 端口和服务状态。";
    if(s.Contains("timed out"))return "SSH 连接超时，请检查网络、地址、端口和安全组。";
    if(s.Contains("sudo:"))return "请核对 admin 账号和免密 sudo 权限。";
    if(s.Contains("python3")&&s.Contains("not found"))return "服务器未找到 Python 3。";
    return null;
 }
 internal static void Exchange(ProcessStartInfo info,Machine m,string op,Action<string> report,Action beforeChange){
     if(op=="check")m.BeginCheck();
     info.UseShellExecute=false;info.RedirectStandardInput=true;info.RedirectStandardOutput=true;info.StandardOutputEncoding=Encoding.UTF8;
     using(var proc=new Process{StartInfo=info}){
       Check(proc.Start(),"OpenSSH 未能启动。");
       using(var timer=new Timer(delegate{try{if(!proc.HasExited)proc.Kill();}catch{}},null,op=="stats"?24000:600000,Timeout.Infinite)){
         try{
           byte[] bytes;
           try{
             if(op!="check"&&op!="stats"&&op!="inspect"&&op!="import-node"&&op!="reclaim")beforeChange();
             bytes=Encoding.UTF8.GetBytes(Payload(m,op)+"\n");
           }catch{
             try{proc.StandardInput.Close();if(!proc.HasExited)proc.Kill();}catch{}
             throw;
           }
           proc.StandardInput.BaseStream.Write(bytes,0,bytes.Length);proc.StandardInput.Close();
           Reply(m,op,report,Output(proc),()=>proc.ExitCode);
         }catch(IOException){throw new InvalidOperationException("SSH 会话中断。请确认登录信息和主机指纹，再重新检查。");}
       }
     }
 }
 static IEnumerable<string> Output(Process proc){
    string line;
    while((line=proc.StandardOutput.ReadLine())!=null)yield return line;
    proc.WaitForExit();
 }
 static void Reply(Machine m,string op,Action<string> report,IEnumerable<string> lines,Func<int> status,Func<string,bool> confirmRecovery=null){
    if(op=="import-node"||op=="reclaim"||op=="supervise"||op=="feed"){NodeReply(m,report,lines,status);return;}
    bool revised=false;string pub=null;string result=null,value=null,error=null,os=m.OS,capacity=m.Capacity;bool legacy=false;bool? access=null;
    foreach(var line in lines){
      if(!line.StartsWith("YZ1|")||line.Length>320)continue;
      var pieces=line.Split(new[]{'|'},3);if(pieces.Length!=3)continue;
      string kind=pieces[1],v=pieces[2].Replace(m.Password,"***");
      if(kind=="revision"){Check(op=="check"&&m.NextPort!=0&&v=="updated"&&!revised,"修订回执不一致。");revised=true;continue;}
      if(kind=="public"){Check(pub==null&&Machine.KeyOK(m.Kind,v),"节点公钥异常");pub=v;continue;}
      if(op=="stats"&&(kind=="unit"||kind=="space"||kind=="item"||kind=="listing")){
          report(kind+":"+v);continue;
      }
      if(kind=="inventory"||kind=="sample"||kind=="stopped"||kind=="eligible"||kind=="ready"||kind=="removed"||kind=="absent"||kind=="attention"||kind=="notinstalled"){
         if(result!=null)error="收到多条完成信息，请重新检查。";
         result=kind;value=v;continue;
      }
      if(kind=="access"){
         if(access.HasValue||(v!="fixed"&&v!="dynamic"))error="访问模式回执无效，请重新检查。";
         else access=v=="dynamic";
         continue;
      }
      if(kind=="source"&&v=="changed"&&op=="check"){report("source:changed");continue;}
      if(kind=="os")os=v;
      if(kind=="capacity")capacity=v;
      if(kind=="error"){error=v;continue;}
      if(kind=="legacy"){legacy=true;report(v);continue;}
      if(new[]{"os","capacity","fetch","start","check","config","rollback"}.Contains(kind))report(v);
    }
    int code=status();
    Check(error==null&&code==0,error??("登录或远程步骤未完成。请核对 SSH 指纹、端口、Python 3 和"+(m.Lightsail?" admin 免密 sudo 权限。":" root 权限。")));
    if(op=="inspect"){
        Check(result=="inventory"&&new[]{"clear","hy2","present","unknown"}.Contains(value)&&pub==null&&!access.HasValue&&!legacy,"未收到完整的服务检查结果，已停止。");
        m.Inventory=value;m.Eligible=false;m.OS=os;m.Capacity=capacity;
        return;
    }
    bool reportsMode=result=="ready"||result=="attention"||result=="stopped";
    if(reportsMode)Check(access.HasValue,"缺少访问模式回执，请重新检查。");
    bool keyed=m.Kind=="wg"||m.Kind=="vless";
    if(pub!=null){
        Check(keyed&&reportsMode,"收到与本次操作不匹配的公钥。");
        Check(String.IsNullOrEmpty(m.PublicKey)||m.PublicKey==pub,"节点公钥已变化，已保留原档案。");
    }
    if(result=="notinstalled")Check(!access.HasValue&&pub==null&&!legacy,"部署状态回执冲突，请重新检查。");
    if(result=="ready"&&(op=="install"||op=="repair"))
        Check(access==RequestedAccess(m,op),"访问模式与请求不一致，请重新检查。");
    if(op=="stats"){Check(result=="sample","没有收到监控数据");report("sample:"+value);return;}
    bool recover=reportsMode&&op=="check"&&!m.HasProfile&&!m.Pending;
    if(keyed&&(result=="ready"||result=="attention"||recover))Check(pub!=null,"节点公钥缺失。");
    if(revised)Check(!legacy&&m.HasProfile&&reportsMode&&value==m.Pin,"变更回执不完整，已保留待核对信息。");
    if(recover){
        Check(!legacy&&String.IsNullOrEmpty(m.Pin)&&Regex.IsMatch(value??"",@"\A[a-f0-9]{64}\z"),"无法核对节点的身份。");
        Check(confirmRecovery!=null&&confirmRecovery(value),"未确认恢复，已保留原档案。");
        m.Pin=value;m.Eligible=m.Missing=false;
        m.State=result=="stopped"?"已停止":result=="ready"?"已部署":"需检查";
    }else AcceptReply(m,op,result,value,code);
    if((result=="ready"||result=="stopped"||result=="attention")&&(op=="check"||op=="repair"))m.FinishRevision(op=="repair"||revised);
    if(pub!=null)m.PublicKey=pub;
    m.OS=os;m.Capacity=capacity;m.Legacy=legacy;
    if(reportsMode)m.DynamicIp=access.Value;
    if(result=="removed"||result=="eligible")m.DynamicIp=false;
    if(result=="notinstalled"){report("未发现本次部署的服务或残留。可返回管理页更换端口并重新预检。");return;}
    report(result=="stopped"?"服务已停止。":result=="ready"?(m.DynamicIp?"已核对监听端口和动态 IP 模式。":"已核对监听端口和固定 IP 白名单。"):result=="eligible"?"检查通过，可以部署。":result=="absent"?"远端未发现原服务，凭据已保留。":result=="attention"?"已找回节点凭据，请核实状态后再修复。":"已卸载专属节点。");

 }
 // A batch belongs to one UI action. Never reconnect or replay after a broken frame.
 public sealed class Batch : IDisposable {
    readonly bool silent;
    readonly Func<ProcessStartInfo> fixture;
    Process proc;
    bool closed;
    EventWaitHandle dismissed;
    volatile string diagnosis;
    void Stop(Process p){
        // Askpass can inherit a pipe handle. Dismiss it before stopping SSH
        // so that a blocked writer is released even during authentication.
        try{if(dismissed!=null)dismissed.Set();}catch(ObjectDisposedException){}
        try{if(!p.HasExited)p.Kill();}catch{}
    }
    int sequence;
    string host,key,inline,login;
    SessionKey sessionKey;
    LoginMemory memory;
    void ReleaseKey(){
        if(sessionKey==null)return;
        try{sessionKey.Dispose();sessionKey=null;}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    int port;
    bool admin;
    public Batch(bool silent=false){this.silent=silent;}
    internal Batch(Func<ProcessStartInfo> fixture):this(true){this.fixture=fixture;}
    byte[] Open(Machine m){
        host=m.Host;port=m.Ssh;key=m.KeyFile;inline=m.InlineKey;login=m.LoginMode;admin=m.Lightsail;
        byte[] script=Encoding.UTF8.GetBytes(Script().Replace("__REQUEST_JSON__","{}")+"\n");
        var channel=@"Local\YunZhanAsk-"+Guid.NewGuid().ToString("N");
        if(fixture==null)memory=new LoginMemory(m,channel,silent);
        if(!silent||memory!=null&&memory.Cached)dismissed=new EventWaitHandle(false,EventResetMode.ManualReset,channel);
        if(fixture==null&&inline!="")sessionKey=new SessionKey(inline);
        var info=fixture==null?Connection(m,silent,script.Length,channel,sessionKey==null?null:sessionKey.FileName,memory.Cached):fixture();
        info.UseShellExecute=false;info.RedirectStandardInput=true;info.RedirectStandardOutput=true;info.StandardOutputEncoding=Encoding.UTF8;
        proc=new Process{StartInfo=info};
        Check(proc.Start(),"OpenSSH 未能启动。");
        if(info.RedirectStandardError){
            proc.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs e){if(diagnosis==null)diagnosis=SshError(e.Data,inline!=""||!String.IsNullOrEmpty(key));};
            proc.BeginErrorReadLine();
        }
        return script;
    }
    IEnumerable<string> Frame(){
        string line;
        while((line=proc.StandardOutput.ReadLine())!=null){
            if(sessionKey!=null&&line.StartsWith("YZ1|",StringComparison.Ordinal))ReleaseKey();
            if(line.StartsWith("YZ1|end|",StringComparison.Ordinal)){
                Check(line=="YZ1|end|"+sequence,"回执顺序异常，请重新检查。");
                if(memory!=null){memory.Finish(true);memory.Dispose();memory=null;}
                complete=true;
                yield break;
            }
            yield return line;
        }
        throw new IOException();
    }
    bool complete;
    internal Sample ReadHost(Machine m,bool inventory,CancellationToken cancel){
        if(inventory)Run(m,"inspect",x=>{},null,cancel:cancel);
        // Keep the authenticated connection for the first monitoring sample.
        // A missing sample cannot invalidate a successful inventory response.
        var lines=new List<string>();
        try{
            var copy=m.Copy();copy.Detailed=true;
            Run(copy,"stats",lines.Add,null,cancel:cancel);
            return Sample.Parse(lines);
        }catch(Exception ex){
            if(!inventory||!(ex is InvalidOperationException||ex is FormatException||
                                      ex is OverflowException||ex is ArgumentException))throw;
            return null;
        }
    }
    public void Run(Machine m,string op,Action<string> report,Action beforeChange,Func<string,bool> confirmRecovery=null,CancellationToken cancel=default(CancellationToken)){
        if(op=="check")m.BeginCheck();
        Check(!closed,"本次连接已结束，请重新检查。");
        Authorize(m,op);
        complete=false;
        int timedOut=0;
        try{
            cancel.ThrowIfCancellationRequested();
            var script=proc==null?Open(m):null;
            Check(host==m.Host&&port==m.Ssh&&login==m.LoginMode&&key==m.KeyFile&&inline==m.InlineKey&&admin==m.Lightsail,"连接档案已变化，请重新检查。");
            if(proc.HasExited)throw new IOException();
            Check(++sequence<=16,"连接已结束，请重新检查。");
            var current=proc;
            bool readOnly=op=="stats"||op=="check"||op=="inspect"||op=="import-node"||op=="reclaim";
            using(cancel.Register(()=>Stop(current)))
            using(var timer=new Timer(delegate{Interlocked.Exchange(ref timedOut,1);Stop(current);},null,silent?24000:readOnly?120000:600000,Timeout.Infinite)){
                if(script!=null)proc.StandardInput.BaseStream.Write(script,0,script.Length);
                if(!readOnly)beforeChange();
                var bytes=Encoding.UTF8.GetBytes(Request(m,op)+"\n");
                proc.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
                proc.StandardInput.BaseStream.Flush();
                Reply(m,op,report,Frame(),()=>0,confirmRecovery);
            }
        }catch(IOException){
            if(timedOut!=0)throw new InvalidOperationException("SSH 操作超时，连接已关闭。请重新检查。");
            if(cancel.IsCancellationRequested||dismissed!=null&&dismissed.WaitOne(0))throw new OperationCanceledException("已取消 SSH 连接。");
            if(proc!=null&&proc.WaitForExit(500))proc.WaitForExit();
            throw new InvalidOperationException(diagnosis??"SSH 连接中断，未收到完整回执。请检查 SSH 登录、Python 3 和远端权限。");
        }
        finally{if(!complete)Dispose();}
    }
    public void Dispose(){
        if(closed)return;
        closed=true;
        if(proc!=null){
            try{proc.StandardInput.Close();}catch{}
            try{if(!proc.WaitForExit(1500))proc.Kill();}catch{}
            proc.Dispose();
        }
        ReleaseKey();
        if(memory!=null){memory.Dispose();memory=null;}
        if(dismissed!=null){dismissed.Set();dismissed.Dispose();}
    }
 }
 internal static void WaitForPort(Process p,int port,int ms){
   var watch=Stopwatch.StartNew();
   while(watch.ElapsedMilliseconds<ms){
     Check(!p.HasExited,"内核启动失败。请确认使用支持 HY2 的 Mihomo。");
     try{
        using(var client=new TcpClient()){
          var ar=client.BeginConnect(IPAddress.Loopback,port,null,null);
          using(var ev=ar.AsyncWaitHandle){if(ev.WaitOne(150)){client.EndConnect(ar);return;}}
        }
     }catch(SocketException){}
     Thread.Sleep(100);
   }
   throw new TimeoutException("临时内核未在 10 秒内就绪，请检查内核文件。");
 }
 internal static bool SourceChanged(Machine m,Action<string> report){
   if(!m.HasProfile||m.DynamicIp||m.Legacy||(m.InlineKey==""&&!File.Exists(m.KeyFile))||!File.Exists(Path.Combine(Home,"hosts")))return false;
   report("请求未完成，正在只读核对固定 IP 白名单…");
   bool changed=false;
   try{
      using(var batch=new Batch(true))
        batch.Run(m.Copy(),"check",line=>{if(line=="source:changed")changed=true;},()=>{throw new InvalidOperationException();});
   }catch(InvalidOperationException){return changed;}
   catch(System.ComponentModel.Win32Exception){}
   catch(IOException){}
   catch(UnauthorizedAccessException){}
   return false;
 }
 public static Score Probe(Machine m,string exe,Action<string> report,int level){
   string temp=Path.Combine(Home,"probe-"+Guid.NewGuid().ToString("N"));
   int port;
   var l=new TcpListener(IPAddress.Loopback,0);l.Start();port=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();
   Check(level>=0&&level<=2,"测速模式无效");
   string config=Bundle(new[]{m},true,port);
   Check(File.Exists(exe)&&Regex.IsMatch(Path.GetFileName(exe),@"^(verge-)?mihomo[-\w.]*\.exe$",RegexOptions.IgnoreCase),"请选择可信的 Mihomo 内核程序。");
   Directory.CreateDirectory(temp);
   var p=new Process{StartInfo=new ProcessStartInfo(exe,"-d \""+temp+"\" -f \""+Path.Combine(temp,"config.yaml")+"\""){WorkingDirectory=temp,UseShellExecute=false,CreateNoWindow=true}};
   bool started=false;
   try{
     File.WriteAllText(Path.Combine(temp,"config.yaml"),config,new UTF8Encoding(false));
     started=p.Start();Check(started,"无法启动临时内核。");WaitForPort(p,port,10000);
     File.Delete(Path.Combine(temp,"config.yaml"));
     // The legacy Framework host rejects protocol value 0 during an HTTPS proxy handshake.
     ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
     var proxy=new WebProxy("127.0.0.1",port);
     return Score.Measure(m,proxy,report,level);
   }finally{
     try{if(started&&!p.HasExited){try{p.Kill();p.WaitForExit(4000);}catch(InvalidOperationException){}}}
     finally{
       p.Dispose();
       try{
         string path=Path.Combine(temp,"config.yaml");if(File.Exists(path))File.Delete(path);
         foreach(string f in Directory.GetFiles(temp))File.Delete(f);
         if(Directory.GetFileSystemEntries(temp).Length==0)Directory.Delete(temp);
       }catch(IOException){report("临时目录仍被占用，请检查 "+temp);}
       catch(UnauthorizedAccessException){report("请检查临时目录的访问权限："+temp);}
     }
   }
 }
}
}
