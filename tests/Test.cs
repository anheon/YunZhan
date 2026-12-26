using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Linq;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Web.Script.Serialization;
using System.Text;
using System.Diagnostics;

namespace YunZhan {
public class Test {
 static Shell window;
 static FrameworkElement ui;
 static string root;
 static void Req(bool ok){if(!ok)throw new Exception("Test failed");}
 static void MustFail(Action act){
    bool failed=false;try{act();}catch(Exception){failed=true;}Req(failed);
 }
 static void TestData(Machine m){
    string file=Path.Combine(Engine.Home,"copy.yzbak");
    var table=new List<Machine>{m};
    string exportPath=Path.Combine(Engine.Home,Guid.NewGuid().ToString("N")+".yzbak");
    Engine.ExportBackup(exportPath,table);
    MustFail(()=>Engine.ExportBackup(exportPath,table));
    MustFail(()=>Engine.ExportBackup(exportPath+".exe",table));
    Req(Engine.Read(exportPath)[0].Id==m.Id);
    File.Delete(exportPath);
    Engine.Save(file,table);
    var invalid=File.ReadAllBytes(file);
    invalid[invalid.Length-1]^=0x17;
    File.WriteAllBytes(file,invalid);
    MustFail(()=>Engine.Read(file));
    string tmp=Engine.Home;
    Engine.Home=Path.Combine(root,"damaged");
    Directory.CreateDirectory(Engine.Home);
    File.WriteAllBytes(Engine.StorePath,invalid);
    string retained=Engine.Recover(table);
    Req(File.ReadAllBytes(retained).SequenceEqual(invalid));
    Req(Engine.Read(Engine.StorePath)[0].Password==m.Password);
    Engine.Home=tmp;
    var dup=m.Copy();dup.Host="9.9.9.9";
    MustFail(()=>Engine.Save(file,new List<Machine>{m,dup}));
    dup.Id=Guid.NewGuid().ToString("N");
    Req(Engine.Merge(table,new List<Machine>{dup}).Count==1);
    dup.Name="另一个节点";dup.State="已部署";
    var joined=Engine.Merge(table,new List<Machine>{dup});
    Req(joined.Count==2&&joined[1].HasProfile&&!joined[1].Ready&&dup.Ready);
    dup.Eligible=true;dup.State="检查通过";dup.Pin="";
    Engine.Save(file,new List<Machine>{dup});
    var reopened=Engine.Read(file)[0];
    Req(!reopened.Eligible&&reopened.State=="待检查");
    var forged=m.Copy();forged.Pin+="\n";MustFail(()=>Engine.Validate(forged));
    forged=m.Copy();forged.Password+="\n";MustFail(()=>Engine.Validate(forged));
    var k=m.Password;var pin=m.Pin;
    var old=new[]{new{m.Name,m.Host,m.Id,m.Pin,m.Password,m.Port,m.Ssh,State="已部署"}};
    var bytes=Encoding.UTF8.GetBytes("YZ1\n"+new JavaScriptSerializer().Serialize(old));
    File.WriteAllBytes(file,ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
    var migrated=Engine.Read(file).Single();
    Req(!migrated.Lightsail&&Engine.Destination(migrated).StartsWith("root@"));
    Req(!migrated.DynamicIp);
    var mobile=m.Copy();mobile.DynamicIp=true;mobile.RequestedDynamic=false;
    Engine.Save(file,new List<Machine>{mobile});
    var roundTrip=Engine.Read(file).Single();
    Req(roundTrip.DynamicIp&&!roundTrip.RequestedDynamic.HasValue);
    Req(Engine.Payload(roundTrip,"repair").Contains("\"access\":\"dynamic\""));
    Req(Engine.Payload(mobile,"repair").Contains("\"access\":\"fixed\""));
    Engine.Exchange(Fake("mobile"),roundTrip,"check",x=>{},()=>{});
    Req(roundTrip.Ready&&roundTrip.DynamicIp);
    MustFail(()=>Engine.Exchange(Fake("missingAccess"),roundTrip,"repair",x=>{},()=>{}));
    MustFail(()=>Engine.Exchange(Fake("badAccess"),roundTrip,"check",x=>{},()=>{}));
    MustFail(()=>Engine.Exchange(Fake("missingAccess"),roundTrip,"check",x=>{},()=>{}));
    Req(!roundTrip.AccessKnown&&!roundTrip.RepairDynamic);
    roundTrip.RequestedDynamic=true;
    MustFail(()=>Engine.Exchange(Fake("fixed"),roundTrip,"repair",x=>{},()=>{}));
    var aws=m.Copy();aws.Lightsail=true;
    Engine.Save(file,new List<Machine>{aws});
    var restoredAws=Engine.Read(file).Single();
    Req(Engine.Destination(restoredAws).StartsWith("admin@")&&Engine.Destination(restoredAws).Contains("sudo -n")&&Engine.Destination(restoredAws).Contains("$SSH_CONNECTION"));
    Engine.AcceptReply(restoredAws,"check","absent","",0);
    Req(Engine.ForgetMissing(restoredAws).Lightsail);
    Req(migrated.Ready&&!migrated.Pending&&!migrated.Missing&&migrated.Password==k);
    var unbound=m.Copy();unbound.Pin="";unbound.Speed="old";unbound.Eligible=true;
    var changed=unbound.Copy();changed.Host="8.8.8.8";
    var start=new List<Machine>{unbound};
    var updated=Engine.Upsert(start,unbound,changed).Single();
    Req(updated.Host==changed.Host&&updated.Id!=unbound.Id&&updated.Password!=k&&!updated.Eligible&&updated.Speed=="");
    Req(start.Single().Id==m.Id);
    unbound.Pending=true;
    MustFail(()=>Engine.Upsert(start,unbound,changed));
    Engine.Save(file,start);var pending=Engine.Read(file).Single();
    Req(pending.Pending&&!pending.Eligible&&pending.State=="需检查");
    MustFail(()=>Engine.AcceptReply(pending,"install","ready",pin,255));
    Req(pending.Pending&&!pending.HasProfile);
    var recovered=pending.Copy();
    var retry=pending.Copy();
    MustFail(()=>Engine.Exchange(Fake("notInstalled"),retry,"install",x=>{},()=>{}));
    MustFail(()=>Engine.Exchange(Fake("conflictingAbsence"),retry,"check",x=>{},()=>{}));
    MustFail(()=>Engine.AcceptReply(retry,"check","notinstalled","OK",255));
    MustFail(()=>Engine.AcceptReply(retry,"check","notinstalled","",0));
    MustFail(()=>Engine.AcceptReply(m,"check","notinstalled","OK",0));
    Req(retry.Pending&&retry.InUse);
    Engine.Exchange(Fake("notInstalled"),retry,"check",x=>{},()=>{});
    Req(!retry.InUse&&!retry.Eligible&&!retry.Missing&&retry.Password==k);
    MustFail(()=>Engine.AcceptReply(retry,"check","notinstalled","OK",0));
    var edited=retry.Copy();edited.Port++;
    Req(Engine.Upsert(new List<Machine>{retry},retry,edited).Single().Port==edited.Port);
    var stopped=m.Copy();stopped.DynamicIp=false;stopped.Missing=true;
    Engine.Exchange(Fake("stoppedDynamic"),stopped,"check",x=>{},()=>{});
    Req(stopped.State=="已停止"&&stopped.DynamicIp&&!stopped.Missing);
    MustFail(()=>Engine.Exchange(Fake("stoppedWrongPin"),stopped,"check",x=>{},()=>{}));
    MustFail(()=>Engine.Exchange(Fake("stoppedNoMode"),stopped,"check",x=>{},()=>{}));
    Req(stopped.DynamicIp);
    Engine.Exchange(Fake("stoppedFixed"),stopped,"stop",x=>{},()=>{});
    Req(!stopped.DynamicIp&&!stopped.Ready);
    Engine.AcceptReply(recovered,"check","attention",pin,0);
    Req(!recovered.Ready&&recovered.HasProfile&&!recovered.Pending);
    Engine.AcceptReply(recovered,"repair","ready",pin,0);Req(recovered.Ready);
    Engine.AcceptReply(pending,"check","eligible","",0);
    Req(pending.Eligible&&!pending.Pending);
    var gone=m.Copy();MustFail(()=>Engine.ForgetMissing(gone));
    MustFail(()=>Engine.AcceptReply(gone,"check","attention",pin,0));
    Engine.AcceptReply(gone,"check","absent","",0);
    Req(gone.HasProfile&&gone.Missing&&!gone.Ready);
    MustFail(()=>Engine.Profile(gone,false,7890));
    Engine.Save(file,new List<Machine>{gone});
    var again=Engine.Read(file).Single();Req(!again.Missing&&again.HasProfile&&again.State=="需检查");
    MustFail(()=>Engine.ForgetMissing(again));
    var reset=Engine.ForgetMissing(gone);
    Req(reset.Host==gone.Host&&reset.Port==gone.Port&&reset.Id!=gone.Id&&reset.Password!=k&&!reset.HasProfile&&gone.Password==k);
    Console.WriteLine("Previous backup schema, editing, pending install and lost receipt recovery OK");
    MustFail(()=>Engine.AcceptReply(m,"remove","removed","",255));
    MustFail(()=>Engine.AcceptReply(m,"check","ready",new string('a',64),0));
    MustFail(()=>Engine.AcceptReply(m,"repair","removed","",0));
    MustFail(()=>Engine.AcceptReply(m,"check","eligible","",0));
    Req(m.Password==k&&m.Pin==pin);
    var active=m.Copy();active.Pin="";
    Engine.AcceptReply(active,"check","eligible","",0);Req(active.Eligible);
    Engine.AcceptReply(active,"install","ready",pin,0);Req(active.Ready&&!active.Eligible);
    Engine.AcceptReply(active,"remove","removed","",0);Req(!active.HasProfile&&active.Password!=k);
    foreach(string op in new[]{"check","repair","remove","install"}){
       var request=m.Copy();if(op=="check"||op=="install")request.Pin="";
       request.Eligible=op=="install";
       var output=new List<string>();
       bool saved=false;
       Engine.Exchange(Fake(op),request,op,output.Add,()=>Engine.MarkForCheck(request,op,()=>{
          Engine.Save(file,new List<Machine>{request});saved=true;
       }));
       Req(output.Contains("模拟通信成功")&&saved==(op!="check"));
       if(saved){
          var durable=Engine.Read(file).Single();
          Req(!durable.Ready&&durable.Pending==(op=="install")&&durable.State=="需检查");
       }
       Req(op=="check"?request.Eligible:op=="remove"?!request.HasProfile:request.Ready);
       request=m.Copy();if(op=="check"||op=="install")request.Pin="";
       request.Pending=op=="install";
       var script=Engine.Payload(request,op);
       Req(script.Contains(m.Password)==(op=="install"));
       Req(File.ReadAllText(Path.Combine(root,"dummy-"+op+".py"),new UTF8Encoding(false,true))==script+"\n");
    }
    foreach(string mode in new[]{"duplicate","nonzero","truncated","error"}){
       var trial=m.Copy();trial.Pin="";trial.State="待检查";
       MustFail(()=>Engine.Exchange(Fake(mode),trial,"install",s=>{},()=>trial.Pending=true));
       Req(trial.Pending&&!trial.HasProfile);
    }
    bool sent=false;
    MustFail(()=>Engine.Exchange(new ProcessStartInfo(Path.Combine(root,"does-not-exist.exe")),m,"install",s=>{},()=>sent=true));
    Req(!sent);
    var protect=m.Copy();
    MustFail(()=>Engine.MarkForCheck(protect,"remove",()=>{throw new IOException();}));
    Req(protect.Ready&&!protect.Pending&&protect.Password==k);
    Console.WriteLine("Local stdin/stdout exchange, UTF-8, duplicate response, failure and interrupted output OK");
    MustFail(()=>Engine.Payload(m,"unknown"));
    MustFail(()=>Engine.Payload(new Machine(),"install"));
    int opens=0;
    using(var batch=new Engine.Batch(()=>{opens++;return Fake("batch");})){
        var item=m.Copy();item.Pin="";item.Eligible=false;
        MustFail(()=>batch.Run(item,"check",x=>{},()=>{throw new Exception();}));
        Req(!item.Eligible);
        batch.Run(item,"check",x=>{},()=>{throw new Exception();});
        Req(item.Eligible&&opens==1);
        bool marked=false;
        batch.Run(item,"install",x=>{},()=>marked=true);
        Req(marked&&item.Ready&&opens==1);
        item.Host="8.8.8.8";
        MustFail(()=>batch.Run(item,"check",x=>{},()=>{}));
    }
    foreach(string mode in new[]{"batchWrong","batchEOF"}){
        var item=m.Copy();item.Pin="";item.Eligible=false;
        using(var batch=new Engine.Batch(()=>Fake(mode))){
            MustFail(()=>batch.Run(item,"check",x=>{},()=>{}));
            Req(!item.Eligible);
            MustFail(()=>batch.Run(item,"check",x=>{},()=>{}));
        }
    }
    var updating=m.Copy();
    var trusted=updating.Pin;
    Engine.MarkForCheck(updating,"upgrade",()=>{});
    Req(!updating.Ready&&!updating.Pending);
    Req(!Engine.Payload(updating,"upgrade").Contains(updating.Password));
    MustFail(()=>Engine.AcceptReply(updating,"upgrade","ready",new string('0',64),0));
    Engine.AcceptReply(updating,"upgrade","ready",trusted,0);
    Req(updating.Ready);
    Console.WriteLine("Backup recovery, merging, state transitions, credential scope OK");
 }
 static void TestDailyTrend(){
    var east=TimeZoneInfo.CreateCustomTimeZone("UTC+8",TimeSpan.FromHours(8),"East","East");
    var start=new DateTimeOffset(2026,12,15,0,0,0,TimeSpan.FromHours(8)).ToUnixTimeSeconds();
    Req(History.DayStart(start+7*3600,east)==start);
    Req(History.DayStart(start+9*3600,east)==start);
    Req(History.DayStart(start-1,east)==start-86400);
    var west=TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
    var spring=new DateTimeOffset(2026,3,8,0,0,0,TimeSpan.FromHours(-8)).ToUnixTimeSeconds();
    Req(History.DayStart(spring+22*3600,west)==spring);
    Req(History.DayStart(spring+23*3600,west)==spring+23*3600);
    using(var db=new History(true)){
        var midnight=new DateTimeOffset(new DateTime(2026,12,15,0,0,0,DateTimeKind.Local)).ToUnixTimeSeconds();
        foreach(int h in new[]{-1,0,7,9,23,24})
            db.Record("daily",new Sample{At=midnight+h*3600,Cpu=h+1,Boot="demo"});
        var daily=db.Series("daily",86400,10);
        Req(daily.Count==3&&long.Parse(daily[1][0])==midnight&&daily[1][1]=="10");
        Req(db.Csv().Contains("daily,"+History.Local(midnight)+",86400,10,"));
    }
 }
 static void TestRecheckAndRecovery(){
    var host=Machine.New();host.Host="1.2.3.4";host.Name="Test";
    var wg=host.Instances()[1];wg.Pin=new string('f',64);
    Engine.AcceptReply(wg,"check","absent","",0);
    Req(wg.CanReset);
    var edit=host.DeepCopy();edit.Ssh=2222;
    var changed=Engine.Upsert(new List<Machine>{host},host,edit).Single().Instances()[1];
    Req(!changed.Missing&&!changed.CanReset&&wg.CanReset);
    MustFail(()=>Engine.Exchange(Fake("sourceChanged"),wg,"check",x=>{},()=>{}));
    Req(!wg.Missing&&!wg.CanReset&&wg.HasProfile);
    MustFail(()=>Engine.ForgetMissing(wg));
    Engine.AcceptReply(wg,"check","absent","",0);
    using(var closed=new Engine.Batch(()=>Fake("batch"))){
        closed.Dispose();
        MustFail(()=>closed.Run(wg,"check",x=>{},()=>{}));
        Req(!wg.Missing&&!wg.CanReset);
    }
    var snapshot=Machine.New();snapshot.Host=host.Host;snapshot.Name=host.Name;
    var child=snapshot.Instances()[1];
    int prompts=0;
    Func<string,bool> accept=pin=>{prompts++;return pin==new string('f',64);};
    using(var batch=new Engine.Batch(()=>Fake("batchRecover"))){
        MustFail(()=>batch.Run(child,"check",x=>{},()=>{},accept)); // missing public key
        Req(prompts==0&&!child.InUse);
        MustFail(()=>batch.Run(child,"check",x=>{},()=>{},pin=>false));
        Req(!child.InUse&&child.PublicKey=="");
        batch.Run(child,"check",x=>{},()=>{},accept);
        Req(prompts==1&&child.HasProfile&&!child.Ready&&child.State=="已停止"&&!child.Eligible);
        Req(child.DynamicIp&&child.PublicKey==new string('A',43)+"=");
        child.Pin=new string('e',64);
        MustFail(()=>batch.Run(child,"check",x=>{},()=>{},accept));
        Req(prompts==1&&child.Pin==new string('e',64));
    }
    foreach(var state in new[]{"attention","ready"}){
        var item=Machine.New();item.Host=host.Host;item.Name=host.Name;
        using(var batch=new Engine.Batch(()=>Fake("batchSnapshot"+state))){
            MustFail(()=>batch.Run(item,"check",x=>{},()=>{},pin=>false));
            Req(!item.InUse&&!item.Ready&&!item.Eligible);
            batch.Run(item,"check",x=>{},()=>{},accept);
            Req(item.HasProfile&&item.InUse&&!item.Eligible&&item.Ready==(state=="ready"));
            if(state=="attention")Req(item.State=="需检查"&&!item.AccessKnown&&!item.RepairDynamic);
        }
    }
    Req(prompts==3);
    foreach(var item in host.Instances().Where(x=>x.Kind=="wg"||x.Kind=="vless")){
        item.Pin=new string('f',64);
        string known=new string('A',43)+(item.Kind=="wg"?"=":"");
        item.PublicKey=known;
        Req(Engine.Payload(item,"repair").Contains("\"expected_public\":\""+known+"\""));
        using(var batch=new Engine.Batch(()=>Fake("batchChanged"+item.Kind))){
            MustFail(()=>batch.Run(item,"check",x=>{},()=>{},accept));
            Req(item.PublicKey==known&&!item.AccessKnown&&item.State=="需检查");
            batch.Run(item,"check",x=>{},()=>{},accept);
            Req(item.State=="已停止"&&item.PublicKey==known);
        }
    }
    Req(prompts==3);
    Console.WriteLine("Recheck, snapshot confirmation and stopped key validation OK");
 }
 static byte[] UpdateBundle(string extra=null){
    using(var data=new MemoryStream()){
        using(var zip=new ZipArchive(data,ZipArchiveMode.Create,true)){
            foreach(string name in AppUpdate.Files){
                byte[] bytes=name=="YunZhan.exe"?File.ReadAllBytes(Path.Combine(root,"..",name)):
                    Encoding.UTF8.GetBytes(name=="NOTICE.txt"?"YunZhan "+AppUpdate.Current.ToString(3):"new "+name);
                using(var stream=zip.CreateEntry(name).Open())stream.Write(bytes,0,bytes.Length);
            }
            if(extra!=null)using(var stream=zip.CreateEntry(extra).Open())stream.WriteByte(42);
        }
        return data.ToArray();
    }
 }
 static string ReleaseJson(string tag,byte[] zip){
    string name="YunZhan-"+tag+"-win-x64.zip";
    return new JavaScriptSerializer().Serialize(new {tag_name=tag,draft=false,prerelease=false,
        assets=new[]{new {name=name,browser_download_url=AppUpdate.Releases+"/download/"+tag+"/"+name,
            state="uploaded",size=zip.Length,digest="sha256:"+AppUpdate.Hash(zip)}}});
 }
 static void TestUpdates(){
    Req(!new JavaScriptSerializer().Deserialize<Preferences>("{\"Auto\":true}").AutoUpdate);
    var current=AppUpdate.Current;
    var prior=new Version(1,0,0,0);
    string tag="v"+current.ToString(3);
    var bytes=UpdateBundle();
    var latest=ReleaseJson(tag,bytes);
    Req(AppUpdate.Parse(latest,current)==null&&AppUpdate.Parse(latest,new Version(20,0,0,0))==null);
    Req(AppUpdate.Parse(ReleaseJson("v2.10.0",bytes),new Version(2,9,9,0)).Target==new Version(2,10,0,0));
    foreach(string bad in new[]{latest.Replace("false","true"),latest.Replace(tag,"v1.3"),latest.Replace(tag,tag+"-rc"),
            latest.Replace("sha256:","sha1:"),latest.Replace("github.com","example.com"),latest.Replace("uploaded","pending")}){
        MustFail(()=>AppUpdate.Parse(bad,prior));
    }
    Req(AppUpdate.TrustedRedirect(new Uri("https://release-assets.githubusercontent.com/a")));
    foreach(string uri in new[]{"http://release-assets.githubusercontent.com/a","https://objects.githubusercontent.com.example.org/",
        "https://other@objects.githubusercontent.com/","https://objects.githubusercontent.com:8443/"}){
        Req(!AppUpdate.TrustedRedirect(new Uri(uri)));
    }
    foreach(var extra in new[]{"YunZhan.exe","../outside","plugin.dll"}){
        var malformed=UpdateBundle(extra);
        MustFail(()=>AppUpdate.Parse(ReleaseJson(tag,malformed),prior).Verify(malformed));
    }
    var item=AppUpdate.Parse(latest,prior);
    var corrupt=(byte[])bytes.Clone();corrupt[0]^=1;
    MustFail(()=>item.Verify(corrupt));MustFail(()=>item.Verify(new byte[1]));
    var folder=Directory.CreateDirectory(Path.Combine(root,"更新 测试 "+Guid.NewGuid().ToString("N"))).FullName;
    foreach(string name in AppUpdate.Files)File.WriteAllText(Path.Combine(folder,name),name=="NOTICE.txt"?"YunZhan "+current.ToString(3):"old");
    File.WriteAllText(Path.Combine(folder,"personal.txt"),"keep");
    var original=AppUpdate.Files.ToDictionary(n=>n,n=>File.ReadAllBytes(Path.Combine(folder,n)));
    Action unchanged=()=>Req(original.All(k=>File.ReadAllBytes(Path.Combine(folder,k.Key)).SequenceEqual(k.Value)));
    MustFail(()=>item.ReplaceFiles(folder,null));unchanged();
    var wrong=AppUpdate.Parse(ReleaseJson("v20.0.0",bytes),prior);
    wrong.Verify(bytes);MustFail(()=>wrong.ReplaceFiles(folder,null));unchanged();
    item.Verify(bytes);
    MustFail(()=>item.ReplaceFiles(folder,v=>{throw new IOException();}));unchanged();
    using(var locked=File.Open(Path.Combine(folder,"GUIDE.md"),FileMode.Open,FileAccess.Read,FileShare.Read)){
        MustFail(()=>item.ReplaceFiles(folder,null));
    }
    unchanged();
    Version registered=null;
    item.ReplaceFiles(folder,v=>registered=v);
    Req(registered==current&&File.ReadAllText(Path.Combine(folder,"GUIDE.md"))=="new GUIDE.md");
    Req(File.ReadAllText(Path.Combine(folder,"personal.txt"))=="keep");
    AppUpdate.Cleanup(folder);
    Req(Directory.GetFiles(folder).Length==AppUpdate.Files.Length+1&&Directory.GetDirectories(folder).Length==0);
    Console.WriteLine("Update metadata, package integrity, file allowlist, replacement and rollback OK");
 }
 static void TestIdentity(){
    var old=Engine.Home;
    try{
        Engine.Home=Directory.CreateDirectory(Path.Combine(root,"identity-"+Guid.NewGuid().ToString("N"))).FullName;
        var m=Machine.New();m.Name="测试";m.Host="1.1.1.1";m.KeyFile=Path.Combine(Engine.Home,"example.pem");
        // Format-only samples, not usable credentials.
        string body=Convert.ToBase64String(Encoding.ASCII.GetBytes("openssh-key-v1\0"+new string('x',80)));
        string key="-----BEGIN OPENSSH PRIVATE KEY-----\n"+body+"\n-----END OPENSSH PRIVATE KEY-----\n";
        string pem="-----BEGIN RSA PRIVATE KEY-----\n"+Convert.ToBase64String(Encoding.ASCII.GetBytes("0"+new string('a',60)))+"\n-----END RSA PRIVATE KEY-----\n";
        Req(Engine.NormalizeKey(pem)==pem);
        string encrypted="-----BEGIN RSA PRIVATE KEY-----\nProc-Type: 4,ENCRYPTED\nDEK-Info: AES-256-CBC,0123456789ABCDEF0123456789ABCDEF\n\n"
            +Convert.ToBase64String(new byte[64])+"\n-----END RSA PRIVATE KEY-----\n";
        Req(Engine.NormalizeKey(encrypted)==encrypted);
        MustFail(()=>Engine.NormalizeKey(encrypted.Replace("DEK-Info","bad header")));
        foreach(string bad in new[]{"","ssh-ed25519 example","password",m.KeyFile,key+key,key.Replace("END","FAIL"),
            key.Replace(body,"!"),key.Replace(body,"YWJj"),new string('A',Engine.MaxKeyLength+1)})MustFail(()=>Engine.NormalizeKey(bad));
        var blank=Machine.New();blank.Name="密钥登录";blank.Host="1.1.1.1";
        var start=new Shell.IdentityEditor(blank);
        Req(start.ByKey.IsChecked==true&&start.FilePath.IsReadOnly&&!start.FilePath.AllowDrop);
        MustFail(()=>start.Apply(blank));
        var legacy=new Shell.IdentityEditor(blank,true);
        Req(legacy.Legacy.IsChecked==true);
        legacy.Apply(blank);Req(blank.LoginMode=="");
        var ui=new Shell.IdentityEditor(m);
        Req(ui.ByKey.IsChecked==true&&ui.FilePath.Text==m.KeyFile);
        string keyPath=Path.Combine(Engine.Home,"测试 id_ed25519");
        File.WriteAllText(keyPath,"test");File.WriteAllText(keyPath+".pub","public");
        ui.SelectFile(keyPath);
        MustFail(()=>ui.Apply(m));
        MustFail(()=>ui.SelectFile(""));
        MustFail(()=>ui.SelectFile(keyPath+".pub"));
        Req(ui.FilePath.Text==keyPath);
        File.WriteAllText(keyPath,key);
        var wide=File.GetAccessControl(keyPath);
        wide.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid,null),
            FileSystemRights.Read,AccessControlType.Allow));
        File.SetAccessControl(keyPath,wide);
        Req(!Engine.CheckKeyFile(keyPath));
        var resaveMachine=blank.Copy();resaveMachine.KeyFile=keyPath;
        var resave=new Shell.IdentityEditor(resaveMachine,true,f=>true);
        Req(!resave.FileUpdated&&resave.ByKey.IsChecked==true);
        bool accepted=false;int prompts=0;
        var fileEditor=new Shell.IdentityEditor(blank,false,f=>{Req(f==keyPath);prompts++;return accepted;});
        fileEditor.SelectFile(keyPath);
        Req(prompts==0&&fileEditor.FileStatus.Text.Contains("权限过宽"));
        MustFail(()=>fileEditor.Apply(blank));
        Req(prompts==1&&!Engine.CheckKeyFile(keyPath)&&blank.KeyFile=="");
        accepted=true;fileEditor.Apply(blank);
        Req(fileEditor.FileUpdated&&prompts==2&&Engine.CheckKeyFile(keyPath)&&File.ReadAllText(keyPath)==key);
        var fixedAcl=File.GetAccessControl(keyPath);
        Req(fixedAcl.AreAccessRulesProtected&&fixedAcl.GetAccessRules(true,true,typeof(SecurityIdentifier)).Count==1);
        Req(blank.Instances().All(x=>x.LoginMode=="key"&&x.KeyFile==keyPath));
        fileEditor.Apply(blank);Req(prompts==2);
        var again=File.GetAccessControl(keyPath);
        again.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid,null),
            FileSystemRights.Read,AccessControlType.Allow));
        File.SetAccessControl(keyPath,again);
        resave.CheckFile(true);Req(resave.FileUpdated&&Engine.CheckKeyFile(keyPath));
        Console.WriteLine("SSH file: validation, broad ACL, cancel, repair, recheck and protocol reuse OK");
        // Simulate a v2.2.1 profile. There is no new inline-key entry path.
        m.SshAuth="key";m.KeyFile="";
        m.ProtectedKey=Convert.ToBase64String(ProtectedData.Protect(Encoding.ASCII.GetBytes(key),
            Encoding.ASCII.GetBytes("YunZhan/SSH/PrivateKey/v1"),DataProtectionScope.CurrentUser));
        string sealedKey=m.InlineKey;
        var existing=new Shell.IdentityEditor(m,true);
        Req(existing.ByKey.IsChecked==true&&existing.FilePath.Text==""&&existing.FileStatus.Text.Contains("旧版"));
        var switched=m.DeepCopy();
        existing.ByPassword.IsChecked=true;existing.Apply(switched);
        Req(!switched.HasIdentity&&switched.LoginMode=="password");
        existing.ByKey.IsChecked=true;
        existing.Apply(m);Req(m.InlineKey==sealedKey);
        foreach(var n in m.Instances()){
            Req(n.InlineKey==sealedKey);
            var request=Engine.Payload(n,"check");
            Req(!request.Contains(sealedKey)&&!request.Contains(body));
        }
        var rows=new List<Machine>{m};
        Engine.Save(Engine.StorePath,rows);
        var loaded=Engine.Read(Engine.StorePath).Single();
        Req(loaded.Instances().All(n=>n.InlineKey==sealedKey));
        var moved=m.DeepCopy();moved.Host="8.8.8.8";
        Req(Engine.Upsert(rows,m,moved).Single().Instances().All(n=>n.InlineKey==sealedKey));
        string path;
        using(var temp=new Engine.SessionKey(loaded.InlineKey)){
            path=temp.FileName;
            Req(File.ReadAllText(path)==key);
            var security=File.GetAccessControl(path);
            Req(security.AreAccessRulesProtected);
            var rules=security.GetAccessRules(true,true,typeof(System.Security.Principal.SecurityIdentifier));
            Req(rules.Count==1&&rules[0].IdentityReference.Equals(System.Security.Principal.WindowsIdentity.GetCurrent().User));
        }
        Req(!File.Exists(path));
        string backup=Path.Combine(Engine.Home,"test.yzbak");
        Engine.ExportBackup(backup,rows);
        Req(Engine.Read(backup).Single().Instances().All(n=>n.InlineKey==""));
        Engine.Snapshot(rows);
        Req(Engine.Read(Directory.GetFiles(Engine.Snapshots).Single()).Single().InlineKey=="");
        string portable=Path.Combine(Engine.Home,"test.yzport");
        Engine.Portable(portable,rows,"local test only");
        var transfer=typeof(Engine).GetMethod("Transfer",BindingFlags.NonPublic|BindingFlags.Static);
        string exported=Encoding.UTF8.GetString((byte[])transfer.Invoke(null,new object[]{File.ReadAllBytes(portable),"local test only",false}));
        Req(!exported.Contains(sealedKey)&&!exported.Contains(body)&&m.InlineKey==sealedKey);
        var restored=Engine.Read(backup).Single();
        Req(restored.LoginMode=="key"&&!restored.HasIdentity);
        Req(Engine.ImportPortable(portable,"local test only").Single().LoginMode=="key");
        existing.SelectFile(keyPath);existing.Apply(m);
        Req(m.KeyFile==keyPath&&m.InlineKey=="");
        existing=new Shell.IdentityEditor(m,true);existing.FilePath.Clear();MustFail(()=>existing.Apply(m));
        existing.ByPassword.IsChecked=true;existing.Apply(m);
        Req(m.Instances().All(x=>x.LoginMode=="password"&&!x.HasIdentity));
        var pwd=new Shell.IdentityEditor(m,true);Req(pwd.ByPassword.IsChecked==true);
        Engine.Save(Engine.StorePath,rows);
        Req(Engine.Read(Engine.StorePath).Single().Instances().All(x=>x.LoginMode=="password"&&!x.HasIdentity));
        if(File.Exists(Path.Combine(Environment.SystemDirectory,@"OpenSSH\ssh.exe"))){
            var args=Engine.Connection(m,false,0,"test").Arguments;
            Req(args.Contains("PubkeyAuthentication=no")&&!args.Contains(" -i "));
            MustFail(()=>Engine.Connection(m,true,0,"test"));
            MustFail(()=>Engine.Connection(restored,false,0,"test"));
            blank.Ssh=22022;
            var keyArgs=Engine.Connection(blank,false,0,"test").Arguments;
            Req(keyArgs.Contains("PreferredAuthentications=publickey")&&keyArgs.Contains(" -i \""+keyPath+"\"")&&
                keyArgs.Contains(" -p 22022 root@"+blank.Host));
        }
        File.WriteAllText(path,"stale test file");Engine.SessionKey.Cleanup();
        Req(!File.Exists(path)&&File.Exists(Engine.StorePath));
        Console.WriteLine("SSH file-only input, custom SSH port, legacy DPAPI, ACL, cleanup and backup exclusion OK");
    }finally{Engine.Home=old;}
 }
 static void TestLoginMemory(){
    LoginMemory.Forget();
    var m=Machine.New();m.SshAuth="password";m.Name="mock";m.Host="1.1.1.1";
    var other=m.Copy();other.Ssh++;
    string name=@"Local\YunZhanAsk-"+Guid.NewGuid().ToString("N");
    bool silent;
    var bytes=Encoding.UTF8.GetBytes("only a fixture\n");
    using(var exchange=new LoginMemory(m,name,false)){
        Req(LoginMemory.Take(name,false,out silent)==null&&!silent);
        LoginMemory.Offer(name,false,bytes);
        Req(!LoginMemory.Has(m));exchange.Finish(false);
    }
    Req(!LoginMemory.Has(m));
    using(var exchange=new LoginMemory(m,name,false)){
        LoginMemory.Offer(name,false,bytes);
        exchange.Finish(true);
    }
    using(var exchange=new LoginMemory(other,name,false)){
        LoginMemory.Offer(name,false,bytes);
        Req(LoginMemory.Take(name,false,out silent)==null);
        exchange.Finish(true);
        Req(!LoginMemory.Has(other));
    }
    Req(LoginMemory.Has(m)&&!LoginMemory.Has(other)&&m.Instances().All(LoginMemory.Has));
    Req(!new JavaScriptSerializer().Serialize(m).Contains("only a fixture"));
    using(var exchange=new LoginMemory(m,name,true)){
        Req(LoginMemory.Take(name,true,out silent)==null&&silent);
        Req(LoginMemory.Take(name,false,out silent).SequenceEqual(bytes)&&silent);
        Req(LoginMemory.Take(name,false,out silent)==null);
        exchange.Finish(false);
    }
    Req(!LoginMemory.Has(m));
    using(var exchange=new LoginMemory(m,name,false)){
        LoginMemory.Offer(name,true,bytes);
        LoginMemory.Forget();exchange.Finish(true);
    }
    Req(!LoginMemory.Has(m));
    Console.WriteLine("Login memory: opt-in, isolation, failure, lock and replay prevention OK");
 }
 static void TestServices(){
    var m=Machine.New();m.Name="测试";m.Host="1.1.1.1";
    var s=Sample.Parse(new[]{"unit:hy2,inactive,-1,-1,","unit:wg,inactive,-1,-1,","unit:vless,inactive,-1,-1,","unit:anytls,inactive,-1,-1,",
        "space:1000000000,4000000000,1200000000","sample:7,30,70,12,34,60,2,A",
        "item:unit|ssh.service|active|enabled","item:unit|cups.service|inactive|disabled",
        "item:docker|web|running|","item:port|*:443|tcp|nginx","item:process|nginx|900|23",
        "item:unit|invalid|failed|","listing:ok"});
    Req(s.DiskFree==1200000000&&s.MemoryTotal==1000000000&&s.Listing.Complete&&s.Listing.Rows.Count==5);
    Req(s.Listing.Rows[0].Label.Contains("远程登录")&&s.Listing.Rows[1].Status=="未启用");
    Req(!s.Listing.Summary(m).Contains("运行失败"));
    m.Watched.Add(s.Listing.Rows[0].Id);
    Req(s.Listing.Summary(m).Contains("均在运行"));
    m.Watched.Add("docker|old");
    Req(s.Listing.Followed(m).Last().Status=="未检测到"&&s.Listing.Summary(m).Contains("部分未找到"));
    m.Watched.Remove("docker|old");
    var file=Path.Combine(Engine.Home,"watch-test.v2");
    Engine.Save(file,new List<Machine>{m});
    Req(Engine.Read(file)[0].Watched.Single()=="unit|ssh.service");
    Req(!new JavaScriptSerializer().Serialize(s).Contains("nginx"));
    Req(!Engine.Payload(m,"stats").Contains("unit|ssh.service"));
    Console.WriteLine("Service summary, stopped units, optional details, favorites and space counters OK");
 }
 static void TestSshSecret(){
    foreach(bool key in new[]{false,true}){
        var accept=new Button();
        var entry=new Shell.SshSecret(key,accept);Req(entry.Remember.IsChecked==false);
        string label=key?"口令":"密码";
        Action toggle=()=>entry.Toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Req(!accept.IsEnabled&&entry.Status.Text.Contains("尚未输入")&&entry.Visible.Visibility==Visibility.Collapsed);
        Req((string)entry.Toggle.Content=="显示"+label&&!entry.Visible.IsUndoEnabled);
        const string sample="  Example 口令!  ";
        entry.Hidden.Password=sample;
        Req(accept.IsEnabled&&entry.Visible.Text==""&&entry.Status.Text.Contains("已输入"));
        toggle();
        Req(entry.Visible.Text==sample&&entry.Hidden.Password==""&&entry.Visible.Visibility==Visibility.Visible);
        Req((string)entry.Toggle.Content=="隐藏"+label&&accept.IsEnabled);
        entry.Visible.Text=sample+"edited";
        Req(entry.Value()==sample+"edited");
        toggle();
        Req(entry.Value()==sample+"edited"&&entry.Visible.Text==""&&entry.Status.Text.Contains("已隐藏"));
        entry.Hidden.Clear();Req(!accept.IsEnabled);
        toggle();Req(entry.Visible.Text==""&&!accept.IsEnabled);
        entry.Visible.Text="test";entry.Visible.Clear();Req(!accept.IsEnabled);
        entry.Visible.Text=sample;
        entry.Mask();entry.Mask();
        Req(accept.IsEnabled&&entry.Hidden.Password==sample&&entry.Visible.Text=="");
        entry.Clear();Req(entry.Value()==""&&!accept.IsEnabled);
        toggle();entry.Visible.Text=sample;
        entry.Clear();Req(entry.Visible.Text==""&&entry.Hidden.Password==""&&!accept.IsEnabled);
    }
    Req(Engine.SshError("Permission denied (password)").Contains("密码"));
    Req(Engine.SshError("Permission denied (publickey)",true).Contains("私钥口令"));
    Req(Engine.SshError("Load key example: incorrect passphrase supplied to decrypt private key").Contains("解锁失败"));
    Req(Engine.SshError("Load key example: invalid format").Contains("格式"));
    Req(Engine.SshError("WARNING: UNPROTECTED PRIVATE KEY FILE!").Contains("权限"));
    Console.WriteLine("SSH password and key passphrase: visibility, editing, masking, clearing and errors OK");
 }
 static void TestInspect(){
    var m=Machine.New();m.Host="1.1.1.1";m.Name="检查";
    var payload=Engine.Payload(m,"inspect");
    Req(payload.Contains("\"act\":\"inspect\"")&&!payload.Contains(m.Password)&&!payload.Contains(m.Id));
    bool changed=false;
    using(var b=new Engine.Batch(()=>Fake("batchInspect"))){
        b.Run(m,"inspect",x=>{},()=>changed=true);
        MustFail(()=>b.Run(m,"install",x=>{},()=>changed=true));
    }
    Req(m.Inventory=="clear");
    foreach(string category in new[]{"hy2","present","unknown","clear"}){
        var entry=Machine.New();entry.Name="监控测试";entry.Host="1.1.1.1";
        var next=Engine.Upsert(new List<Machine>(),null,entry);
        using(var b=new Engine.Batch(()=>Fake("batchHost"+category))){
            var reading=b.ReadHost(next[0],true,default(System.Threading.CancellationToken));
            Req(reading!=null&&reading.Cpu==19&&reading.Units.Count==4);
            Req(next[0].Inventory==category&&!next[0].Eligible&&!next[0].InUse);
            MustFail(()=>b.Run(next[0],"install",x=>{},()=>changed=true));
        }
        var file=Path.Combine(Engine.Home,"monitor-only.v2");
        Engine.Save(file,next);
        var saved=Engine.Read(file).Single();
        Req(saved.Inventory==category&&saved.Instances().All(x=>!x.InUse&&!x.Eligible));
    }
    using(var b=new Engine.Batch(()=>Fake("batchHostNoSample"))){
        Req(b.ReadHost(m,true,default(System.Threading.CancellationToken))==null&&m.Inventory=="hy2");
    }
    foreach(var op in new[]{"batchDouble","batchConflict","batchEOF","batchSnapshotready","batchHostinvalid"}){
        using(var b=new Engine.Batch(()=>Fake(op)))MustFail(()=>b.Run(m,"inspect",x=>{},()=>changed=true));
    }
    using(var c=new System.Threading.CancellationTokenSource(400))
    using(var b=new Engine.Batch(()=>Fake("batchWait"))){
        bool stopped=false;
        try{b.Run(m,"inspect",x=>{},null,cancel:c.Token);}
        catch(OperationCanceledException){stopped=true;}
        Req(stopped);
    }
    Req(!changed&&!m.Eligible&&!m.InUse);
    string fp="SHA256:"+new string('A',43);
    var prompt="The authenticity of host 'host' can't be established.\r\nED25519 key fingerprint is "+fp+".\r\nAre you sure you want to continue connecting (yes/no/[fingerprint])?";
    Req(Shell.HostFingerprint(prompt)==fp&&Shell.HostFingerprint(prompt.Replace(fp,"invalid"))=="");
    Req(Shell.HostFingerprint("root@host's password: ")=="");
    Req(Engine.SshError("REMOTE HOST IDENTIFICATION HAS CHANGED!").Contains("指纹"));
    Req(Engine.SshError("Permission denied (publickey)").Contains("登录失败"));
    Req(Engine.SshError("banner "+m.Password)==null);
    Console.WriteLine("SSH prompt, failure diagnostics, read-only inspection, cancellation and conflicting replies OK");
 }
 static void TestClockCorrection(){
    var t=new DateTimeOffset(DateTime.Today.AddHours(12)).ToUnixTimeSeconds();
    using(var db=new History(true)){
        string id="clock";
        long future=t+40*86400;
        db.Record(id,new Sample{At=future,Boot="one",Rx=100});
        db.Record(id,new Sample{At=future+10,Boot="one",Rx=600});
        var reset=new Sample{At=t,Boot="one",Cpu=42,Rx=700};
        db.Record(id,reset);
        Req(db.Last(id).Cpu==42&&!reset.RateKnown&&reset.Delta==-1);
        Req(db.Total(id)==-1&&db.Total(id,true)==-1);
        Req(db.Series(id,1,10,t).Single()[1]=="42");
        db.Record(id,new Sample{At=t,Boot="one",Rx=900});
        db.Record(id,new Sample{At=t+5,Boot="one",Rx=750});
        Req(db.Last(id).Down==10&&db.Last(id).RateKnown&&db.Total(id)==50&&db.Total(id,true)==50);
        id="repeat";
        db.Record(id,new Sample{At=t,Boot="one",Cpu=90,Rx=1000});
        db.Record(id,new Sample{At=t+5,Boot="one",Cpu=90,Rx=1050});
        db.Record(id,new Sample{At=t+10,Boot="one",Cpu=90,Rx=1100});
        db.Record(id,new Sample{At=t+5,Boot="one",Cpu=10,Rx=1120});
        var resetRow=db.Series(id,1,10,t+5).Last();
        Req(!db.Last(id).RateKnown&&resetRow[1]=="10"&&resetRow[4]==null);
        db.Record(id,new Sample{At=t+10,Boot="one",Cpu=10,Rx=1620});
        var next=db.Series(id,1,10,t+10).Last();
        Req(db.Last(id).Down==100&&next[1]=="10"&&next[4]=="100");
        var minute=db.Series(id,60,10,t+10).Single();
        Req(minute[1]=="58"&&minute[4]=="40");
    }
    var prior=Engine.Home;
    try{
        Engine.Home=Directory.CreateDirectory(Path.Combine(root,Guid.NewGuid().ToString("N"))).FullName;
        Directory.CreateDirectory(Engine.Snapshots);
        var n=Machine.New();n.Host="1.2.3.4";n.Name="old";
        var rows=new List<Machine>{n};
        for(int i=0;i<25;i++){
            var filename=DateTime.Now.AddDays(2).AddSeconds(i).ToString("yyyyMMdd-HHmmss-fffffff",System.Globalization.CultureInfo.InvariantCulture);
            Engine.ExportBackup(Path.Combine(Engine.Snapshots,filename+".yzbak"),rows);
        }
        var manual=Path.Combine(Engine.Snapshots,"manual.yzbak");
        Engine.ExportBackup(manual,rows);
        for(int i=1;i<=28;i++){
            n.Name="new"+i;Engine.Snapshot(rows);
            var saved=Directory.GetFiles(Engine.Snapshots,"*.yzbak").Where(p=>p!=manual).ToArray();
            Req(saved.Length==25&&File.Exists(manual));
            if(i==3||i==28){
                var names=saved.Select(p=>Engine.Read(p).Single().Name).ToList();
                Req(names.Count(v=>v=="old")==Math.Max(0,25-i));
                for(int j=Math.Max(1,i-24);j<=i;j++)Req(names.Contains("new"+j));
            }
        }
    }finally{Engine.Home=prior;}
    Console.WriteLine("Snapshot retention, clock reset and future usage exclusion OK");
 }
 static void Sql(History db,string sql){
    typeof(History).GetMethod("Query",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(db,new object[]{sql});
 }
 static void TestHistoryTransactions(){
    string prior=Engine.Home;
    try{
        Engine.Home=Path.Combine(root,Guid.NewGuid().ToString("N"));
        using(var db=new History())using(var reader=new History()){
            Sql(db,"PRAGMA busy_timeout=50");
            db.Log("id","before");
            db.SavePreferences(new Preferences{Theme=1,AutoUpdate=true});
            Sql(reader,"BEGIN;SELECT * FROM events");
            try{MustFail(db.Clear);}finally{Sql(reader,"COMMIT");}
            Req(db.Recent<string>("log").Single().EndsWith("before"));
            db.Record("id",new Sample{At=History.Now,Boot="one"});
            db.Log("id","after");
            Req(reader.Recent<string>("log").First().EndsWith("after"));
            Sql(db,"CREATE TRIGGER refuse BEFORE DELETE ON events WHEN OLD.k='prefs' BEGIN SELECT RAISE(ABORT,'trim failed'); END");
            MustFail(()=>db.SavePreferences(new Preferences{Theme=2}));
            Req(db.Recent<Preferences>("prefs").Single().Theme==1&&db.Recent<Preferences>("prefs").Single().AutoUpdate);
        }
        using(var db=new History()){
            Req(db.Last("id")!=null&&db.Recent<string>("log").Count==2);
            db.Clear();
            Req(db.Last("id")==null&&db.Recent<string>("log").Count==0&&db.Recent<Preferences>("prefs").Single().Theme==1&&db.Recent<Preferences>("prefs").Single().AutoUpdate);
        }
        using(var db=new History(true)){
            for(int i=0;i<15;i++)db.Add("test","n",new Score{Node="n",Cold=i});
            db.Log("n","first");
            Sql(db,"UPDATE events SET t=t+3600");
            db.Add("test","n",new Score{Node="n",Cold=15});
            db.Log("n","latest");
            Req(db.RecentTests(new[]{"n"}).Select(v=>v.Cold).SequenceEqual(Enumerable.Range(1,15).Reverse()));
            Req(db.Recent<string>("log").First().EndsWith("latest"));
            // Cover multiple full batches and a final partial one.
            Sql(db,"WITH RECURSIVE c(i) AS (VALUES(1) UNION ALL SELECT i+1 FROM c WHERE i<1009) INSERT INTO events SELECT t,k,id,data FROM events,c WHERE rowid=1");
            Req(db.Csv().Split('\n').Count(s=>s.StartsWith("n,"))==1025);
        }
        window.TestFailedWrites();
    }finally{Engine.Home=prior;}
    Console.WriteLine("Clear rollback, settings, profile writes, clock correction and CSV pagination OK");
 }
 static void TestDownload(){
    var score=new Score{Node="sample",Level=1,Success=100,Cold=7,Repeat=4,Jitter=1};
    score.FinishDownload(()=>{throw new System.Net.WebException("503");});
    Req(score.DownloadFailed&&score.Rate()=="下载未完成"&&score.Summary().Contains("成功 100%"));
    using(var db=new History(true)){
        db.Add("test",score.Node,score);
        var saved=db.Recent<Score>("test",score.Node,1).Single();
        Req(saved.DownloadFailed&&saved.Cold==7&&saved.Repeat==4&&saved.Jitter==1&&saved.Success==100);
        Req(db.Csv().TrimEnd().EndsWith(",1,7,4,1,100,"));
        for(int i=0;i<250;i++)db.Add("test","other",new Score{Node="other"});
        Req(db.RecentTests(new[]{score.Node}).Single().DownloadFailed);
        Req(db.RecentTests(new string[0]).Count==0);
        var ids=new[]{score.Node,"second"};
        for(int i=0;i<16;i++){
            var id=ids[i%2];db.Add("test",id,new Score{Node=id,Cold=i});
        }
        var recent=db.RecentTests(ids);
        Req(recent.Count==15&&recent.Select(s=>s.Cold).SequenceEqual(Enumerable.Range(1,15).Reverse()));
    }
    score.FinishDownload(()=>12.5);
    Req(!score.DownloadFailed&&score.Speed==12.5);
    score.FinishDownload(()=>{throw new IOException();});
    Req(score.DownloadFailed&&score.Success==100&&score.Speed==0);
    score.FinishDownload(()=>{throw new InvalidOperationException();});
    Req(score.DownloadFailed&&score.Success==100);
    Console.WriteLine("Partial downloads, per-node history filtering and CSV OK");
 }
 static void TestReviewFixes(){
    var machine=Machine.New();machine.Host="1.2.3.4";machine.Name="Test";
    var list=machine.Instances();var wg=list[1];
    wg.Pin=new string('f',64);wg.State="已部署";wg.DynamicIp=true;
    var restored=Engine.Merge(new List<Machine>(),new List<Machine>{machine.DeepCopy()}).Single().Instances()[1];
    Req(restored.DynamicIp&&!restored.AccessKnown&&!restored.RepairDynamic);
    Req(restored.AccessLabel=="访问模式未确认");
    MustFail(()=>Engine.Exchange(Fake("sourceChanged"),restored,"check",x=>{},()=>{}));
    Req(!restored.AccessKnown&&!restored.RepairDynamic&&Engine.Payload(restored,"repair").Contains("\"access\":\"fixed\""));
    restored.RequestedDynamic=true;
    Req(Engine.Payload(restored,"repair").Contains("\"access\":\"dynamic\""));
    restored.RequestedDynamic=null;
    Engine.Exchange(Fake("stoppedDynamic"),restored,"check",x=>{},()=>{});
    Req(restored.AccessKnown&&restored.RepairDynamic);
    MustFail(()=>Engine.Exchange(Fake("sourceChanged"),restored,"check",x=>{},()=>{}));
    Req(!restored.AccessKnown&&!restored.RepairDynamic);
    Engine.Exchange(Fake("stoppedFixed"),restored,"check",x=>{},()=>{});
    Req(restored.AccessKnown&&!restored.RepairDynamic);

    var rows=new List<Machine>{machine};
    var edit=machine.DeepCopy();edit.Host="8.8.8.8";
    MustFail(()=>Engine.Upsert(rows,machine,edit));
    Engine.AcceptReply(wg,"remove","removed","OK",0);
    wg.Last="old";wg.Note="old";list[2].Domain="old.example.org";
    edit=machine.DeepCopy();edit.Ssh=2222;edit.Group="new";
    var same=Engine.Upsert(rows,machine,edit).Single().Instances();
    Req(same.Select(n=>n.Id).SequenceEqual(list.Select(n=>n.Id)));
    edit.Host="8.8.8.8";
    var next=Engine.Upsert(rows,machine,edit).Single().Instances();
    Req(next.Count==4&&next[0].Group=="new"&&list[1].Last=="old");
    foreach(var n in next){
        Req(n.Owner==next[0].Id&&n.Host==edit.Host&&n.Ssh==2222);
        Req(!list.Any(old=>n.Id==old.Id||n.Password==old.Password));
        Req(n.Last==""&&n.Note==""&&n.Domain==""&&!n.DynamicIp&&!n.InUse);
    }
    string dir=Directory.CreateDirectory(Path.Combine(root,Guid.NewGuid().ToString("N"))).FullName;
    var paths=new[]{Path.Combine(dir,"1.yaml"),Path.Combine(dir,"2.yaml")};
    var data=new[]{"first","second"};
    File.WriteAllText(paths[1],"existing");
    MustFail(()=>Shell.WriteProfiles(paths,data));
    Req(!File.Exists(paths[0])&&File.ReadAllText(paths[1])=="existing");
    paths[1]=Path.Combine(dir,"3.yaml");
    // Fail encoding the second file after the first has been flushed.
    MustFail(()=>Shell.WriteProfiles(paths,new[]{"first","\ud800"}));
    Req(!paths.Any(File.Exists));
    MustFail(()=>Shell.WriteProfiles(new[]{paths[0],paths[0]},data));
    Req(!File.Exists(paths[0]));
    Shell.WriteProfiles(paths,data);
    Req(paths.Select(p=>File.ReadAllText(p)).SequenceEqual(data));
    Console.WriteLine("Restore mode, host replacement and multi-file export rollback OK");
 }
 static void TestV2(){
    TestDailyTrend();
    var machine=Machine.New();machine.Host="1.2.3.4";machine.Name="Test Host";
    var list=machine.Instances();var rows=new List<Machine>{machine};
    foreach(var n in list){
        n.Pin=new string('a',64);n.State="已部署";
        if(n.Kind=="vless"){n.PublicKey=new string('A',43);n.Domain="example.org";}
        if(n.Kind=="wg")n.PublicKey=new string('B',43)+"=";
        File.WriteAllText(Path.Combine(root,"probe-"+n.Kind+".yaml"),Engine.Bundle(new[]{n},true));
    }
    foreach(var n in list){
        machine.Prepare(n);
        Req(n.Siblings.Count==3&&!n.Siblings.ContainsKey(n.Kind));
        var payload=Engine.Payload(n,"check");Req(!list.Any(x=>payload.Contains(x.Password)));
    }
    var all=Engine.Bundle(list);
    Req(all.Contains("type: hysteria2")&&all.Contains("type: wireguard")&&all.Contains("type: vless")&&all.Contains("type: anytls"));
    File.WriteAllText(Path.Combine(root,"all.yaml"),all);
    var vless=list[2];vless.Domain="invalid\n";MustFail(()=>Engine.Bundle(list));vless.Domain="example.org";
    Engine.AcceptReply(list[1],"stop","stopped",list[1].Pin,0);Req(!list[1].Ready);
    MustFail(()=>Engine.Bundle(list));Engine.AcceptReply(list[1],"start","ready",list[1].Pin,0);
    var original=Engine.Home;
    Engine.Home=Directory.CreateDirectory(Path.Combine(root,Guid.NewGuid().ToString("N"))).FullName;
    string old=Path.Combine(Engine.Home,"nodes.v1");
    var legacy=machine.DeepCopy();legacy.Extra.Clear();
    var bytes=Encoding.UTF8.GetBytes("YZ1\n"+new JavaScriptSerializer().Serialize(new[]{legacy}));
    File.WriteAllBytes(old,ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
    var migrated=Engine.Migrate();
    Req(migrated[0].Pin==machine.Pin&&migrated[0].Extra.Count==3&&!migrated[0].Ready&&File.Exists(old));
    Engine.Save(Engine.StorePath,rows);
    Req(Engine.Read(Engine.StorePath)[0].Extra[1].PublicKey==vless.PublicKey);
    Engine.Snapshot(rows);Req(Directory.GetFiles(Engine.Snapshots).Length==1);
    var file=Path.Combine(Engine.Home,"backup.yzport");
    Engine.Portable(file,rows,"a test password !");
    Req(Engine.ImportPortable(file,"a test password !")[0].Extra[0].Password==list[1].Password);
    var raw=File.ReadAllBytes(file);raw[60]^=1;File.WriteAllBytes(file,raw);
    MustFail(()=>Engine.ImportPortable(file,"a test password !"));
    using(var db=new History()){
        var t=new DateTimeOffset(DateTime.Today.AddHours(12)).ToUnixTimeSeconds();var k=machine.Id;
        var a=Sample.Parse(new[]{"unit:hy2,active,20,10,a","unit:wg,inactive,-1,-1,","unit:vless,inactive,-1,-1,","unit:anytls,inactive,-1,-1,","sample:10,30,40,100,200,40,2,A"});
        a.At=t;db.Record(k,a);a.At+=5;a.Rx+=50;a.Tx+=25;a.Bytes["hy2"]+=12;db.Record(k,a);
        Req(a.Delta==75&&a.Down==10&&a.Sent==5&&db.Total(k)==75&&db.Total(k+"-hy2")==12);
        a.At+=5;a.Boot="B";a.Rx=0;a.Tx=0;a.Delta=-1;db.Record(k,a);
        Req(db.Series(k,1,20).Count==3&&db.Last(k).Boot=="B");
        var first=db.Series(k,1,20);
        Req(first[0][4]==null&&first[1][4]=="10"&&first[2][4]==null);
        Req(db.Series(k,60,20).Single()[4]=="10");
        a.At+=5;db.Record(k,a);
        Req(db.Series(k,60,20).Single()[4]=="5");
        a.At+=610;a.Rx+=6000;db.Record(k,a);
        Req(!a.RateKnown&&db.Series(k,60,1).Single()[4]==null);
        var empty=Sample.Parse(new[]{"unit:hy2,active,-1,-1,a,9850000,0","unit:wg,inactive,-1,-1,,-1,-1","unit:vless,inactive,-1,-1,","unit:anytls,inactive,-1,-1,","sample:10,30,40,100,200,40,2,C"});
        Req(empty.Memory["hy2"]==9850000&&!empty.Bytes.ContainsKey("hy2")&&empty.Restarts["hy2"]==0&&!empty.Memory.ContainsKey("wg"));
        MustFail(()=>Sample.Parse(new[]{"unit:hy2,active,10,5,a","unit:wg,inactive,-1,-1,","unit:vless,inactive,-1,-1,","unit:anytls,inactive,-1,-1,","sample:110,30,40,100,200,40,2,A"}));
        Req(db.Csv().Contains(",,"));
        db.Log(k,"测试");Req(db.Recent<string>("log")[0].Contains("测试"));
        db.Trim(new Preferences());db.Clear();Req(db.Last(k)==null);
    }
    Engine.Home=original;
    Console.WriteLine("4 protocols, SQLite, v1 migration, authenticated portable backup and tamper rejection OK");
 }
 static void Snap(string s,int width=1110,int height=740){
    ui.Measure(new Size(width,height));ui.Arrange(new Rect(0,0,width,height));ui.UpdateLayout();
    var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
    image.Render(ui);
    var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(image));
    using(var f=File.Create(Path.Combine(root,s+".png")))enc.Save(f);
 }
 static void Test351(){
    var server=Machine.New();server.Host="1.1.1.1";server.Name="Offline";
    var tls=server.Instances().Single(x=>x.Kind=="anytls");
    tls.Pin=new string('f',64);tls.State="已部署";
    server.Pin=new string('a',64);server.State="已停止";server.DeploymentId=new string('b',32);
    var v=server.ImportTarget("vless");v.ImportSource="sing";v.ImportAccount="";
    Req(v.DeploymentId==""&&!v.InUse&&v.Owner==server.Id&&Engine.Payload(v,"import-node").Contains("\"kind\":\"vless\""));
    Engine.CheckRefresh(server);Engine.CheckRefresh(server,true);
    Req(Engine.SubscriptionNodes(server).Single()==tls&&Engine.Unavailable(server).Single()==server);
    server.MonitorMode=true;server.State="已部署";Engine.CheckRefresh(server,true);
    server.MonitorMode=false;server.State="需检查";MustFail(()=>Engine.CheckRefresh(server,true));
    server.ExcludedClients.Add(server.Id);Engine.CheckRefresh(server,true);server.ExcludedClients.Clear();
    server.NextPort=44550;server.NextPassword=new string('e',64);
    var handler=typeof(Engine).GetMethod("Reply",BindingFlags.Static|BindingFlags.NonPublic);
    Action<string> reconcile=pin=>handler.Invoke(null,new object[]{server,"check",new Action<string>(s=>{}),
        new[]{"YZ1|revision|updated","YZ1|access|fixed","YZ1|source|changed","YZ1|attention|"+pin},new Func<int>(()=>0),null});
    MustFail(()=>reconcile(new string('f',64)));Req(server.NextPort==44550);
    reconcile(server.Pin);Req(server.Port==44550&&server.NextPort==0&&server.Password==new string('e',64)&&!server.Ready);
    var n=new ClientNode{Kind="ss",Port=23456,Secret=Convert.ToBase64String(new byte[16])};
    server.Bindings.Add(new BindingRecord{Node=n,Source="jp-ss-download",Running=true,Seal=new string('e',64)});
    var restored=Engine.Merge(new List<Machine>(),new List<Machine>{server}).Single();
    Req(restored.Bindings[0].Unverified&&!restored.Bindings[0].Running&&!restored.Clients().Any()&&server.Bindings[0].Running);
    MustFail(()=>server.CheckBoundPort("jp-ss-download",tls.Port));
    server.Imports.Add(new ClientNode{Kind="ss",Port=23457,Secret=n.Secret});
    MustFail(()=>server.CheckBoundPort("jp-ss-download",23457));
    server.CheckBoundPort("jp-ss-download",23456);
    server.AdminSource="jp-ss-download";server.AdminOperation="restore";
    var request=server.AdminRequest();
    Req(request.Contains("\"reservedPorts\":[")&&request.Contains("23457")&&request.Contains(tls.Port.ToString())&&!request.Contains("23456"));
    var original=Machine.New();original.Host=server.Host;original.Name=server.Name;
    var manual=new ClientNode{Kind="hy2",Port=39184,Secret=server.Password,Pin=server.Pin,Sni="custom.example.org"};
    original.Imports.Add(manual);
    string text=Engine.LocalProfile(original,null);
    var other=new ClientNode{Kind="hy2",Port=2048,Secret=server.Password,Pin=server.Pin,Sni="other.example.org"};
    original.Imports.Add(other);
    var both=Engine.LocalProfile(original,text);
    Req(both.Contains("name: YZ-HY2\n    server: 1.1.1.1\n    port: 39184\n")&&both.Contains("name: YZ-HY2-2048\n"));
    Req(Engine.LocalProfile(original,both)==both);
    var legacy=System.Text.RegularExpressions.Regex.Replace(text,@"(?m)^    # yz-id [0-9a-f]{32}\n","");
    int start=legacy.IndexOf("  - name: YZ-HY2\n"),stop=legacy.IndexOf("proxy-groups:\n");
    string compact=legacy.Substring(0,start)+System.Text.RegularExpressions.Regex.Replace(legacy.Substring(start,stop-start),@"(?m)^  ","")+legacy.Substring(stop);
    Req(Engine.LocalProfile(original,compact)==both);
    manual.Port=49184;
    Req(Engine.LocalProfile(original,both).Contains("name: YZ-HY2\n    server: 1.1.1.1\n    port: 49184\n"));
    manual.Port=39184;
    original.Imports.Remove(manual);
    Req(Engine.LocalProfile(original,both).Contains("proxies: [YZ-HY2-2048]"));
    MustFail(()=>Engine.LocalProfile(original,both.Replace("proxy-groups:\n","  - name: my-local\n    type: direct\nproxy-groups:\n")));
    File.WriteAllText(Path.Combine(root,"stable-alias.yaml"),both);
    foreach(string cidr in new[]{"10/8","010.0.0.1/8","10.0.0.0/08","10.0.0.0/-0"})
        MustFail(()=>Engine.ReadRules("rules:\n  - IP-CIDR,"+cidr+",DIRECT\n  - MATCH,main"));
    var receipt=new FeedReceipt{Revision=new string('9',32),Domain="feed.example.org",Port=10443,Count=12};
    Req(original.UnexpectedRevision(receipt)&&receipt.RemoteConfig().Devices.Count==0);
    receipt.Count=17;MustFail(()=>receipt.RemoteConfig());
    using(var db=new History(true)){
        long day=new DateTimeOffset(new DateTime(2024,5,15)).ToUnixTimeSeconds();
        db.Record("m",new Sample{Boot="same",At=day-1,Rx=12});
        db.Record("m",new Sample{Boot="same",At=day+1,Rx=1000000012});
        Req(db.Last("m").Delta==1000000000&&db.Csv().Contains("m,2024-05-15,1000000000"));
        long month=new DateTimeOffset(new DateTime(2024,6,1)).ToUnixTimeSeconds();
        db.Record("m",new Sample{Boot="same",At=month+1,Rx=1200000012});
        Req(db.Last("m").Delta==-1);
        db.Record("now",new Sample{Boot="new",At=History.Now,Rx=20});
        Req(db.HasGap("now"));db.Clear();Req(!db.HasGap("now"));
    }
    Console.WriteLine("3.5.1 recovery, exclusions, port reservations, stable aliases, CIDRs and traffic OK");
 }
 static void TestReclaim(){
    Test351();
    var host=Machine.New();host.Host="1.1.1.1";host.Name="演示服务器";
    var a=host.Instances().Single(x=>x.Kind=="anytls");a.Pin=new string('e',64);a.State="已部署";
    string dep=new string('3',32),secret=new string('2',64),pin=new string('b',64);
    Func<string,string> receipt=state=>Convert.ToBase64String(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(
         new {Kind="hy2",Deployment=dep,Secret=secret,Port=39184,Pin=pin,Status=state,Access="fixed"})));
    string blob=receipt("ready");
    var copy=Engine.PreviewReclaim(host,"hy2",blob);
    Req(!host.InUse&&copy.Id==host.Id&&copy.DeploymentId==dep&&copy.Ready&&copy.Password==secret);
    Req(copy.Extra.Single(x=>x.Kind=="anytls").Password==a.Password&&Engine.SubscriptionNodes(copy).Count==2);
    Req(Engine.Payload(copy,"check").Contains("\"id\":\""+dep+"\"")&&!Engine.Payload(copy,"check").Contains(secret));
    Req(Engine.Payload(host,"reclaim").Contains("{\"act\":\"reclaim\",\"kind\":\"hy2\"}"));
    var path=Path.Combine(root,"reclaim.db");
    Engine.Save(path,new List<Machine>{copy});
    var saved=Engine.Read(path).Single();
    Req(saved.DeploymentId==dep&&saved.Id==host.Id&&Engine.SubscriptionNodes(saved).Count==2);
    Engine.AcceptReply(saved,"remove","removed","ok",0);
    Req(saved.DeploymentId==""&&!saved.InUse&&saved.Extra.Single(x=>x.Kind=="anytls").Ready);
    MustFail(()=>Engine.PreviewReclaim(copy,"hy2",blob));
    MustFail(()=>Engine.PreviewReclaim(host,"wg",blob));
    MustFail(()=>Engine.PreviewReclaim(host,"anytls",blob));
    MustFail(()=>Engine.PreviewReclaim(host,"hy2",receipt("unknown")));
    MustFail(()=>Engine.PreviewReclaim(host,"hy2","!"));
    foreach(var state in new[]{"source","stopped","attention"}){
        var pending=Engine.PreviewReclaim(host,"hy2",receipt(state));
        Req(pending.InUse&&!pending.Ready&&Engine.SubscriptionNodes(pending).Count==1);
    }
    var manual=new ClientNode{Kind="hy2",Port=39184,Secret=secret,Pin=pin,Sni="yunzhan.invalid"};
    host.Imports.Add(manual);host.ExcludedClients.Add(manual.Id);
    var merged=Engine.PreviewReclaim(host,"hy2",blob);
    Req(merged.Imports.Count==0&&host.Imports.Count==1&&!merged.Included(merged));
    manual.Sni="custom.example.org";
    var pinned=Engine.PreviewReclaim(host,"hy2",blob);
    Req(ClientNode.FromMachine(pinned).Sni==manual.Sni&&Engine.Bundle(new[]{pinned}).Contains("sni: custom.example.org"));
    manual.Secret="different";
    MustFail(()=>Engine.PreviewReclaim(host,"hy2",blob));
    Req(!host.InUse&&host.Imports.Count==1&&a.Ready);
    Console.WriteLine("Native reclaim, stable profile IDs, import conflicts, backup and subscription OK");
 }
 static void TestModes(){
    TestReclaim();
    Req(Shell.DiscoveredKind("jp-hy2.service")=="HY2"&&Shell.DiscoveredKind("wg-quick@wg0.service")=="WireGuard");
    Req(Shell.DiscoveredKind("yunzhan-anytls.service")=="AnyTLS"&&Shell.DiscoveredKind("ssh.service")=="");
    var host=Machine.New();host.Host="1.1.1.1";host.Name="演示服务器";
    var a=host.Instances().Single(x=>x.Kind=="anytls");a.State="已部署";a.Pin=new string('a',64);
    a.MonitorMode=true;
    Req(!a.Ready&&!host.Clients().Any());
    using(var batch=new Engine.Batch(()=>{throw new Exception("should not connect");})){
        try{batch.Run(a,"restart",x=>{},()=>{});Req(false);}catch(InvalidOperationException ex){Req(ex.Message.Contains("仅监控"));}
    }
    a.MonitorMode=false;
    var node=new ClientNode{Kind="hy2",Port=39184,Secret="test",Pin=new string('a',64),Sni="test.invalid"};
    host.Imports.Add(node);
    var reply=new BindingRecord{Source="jp-hy2",Seal=new string('b',64),Backup="/root/yz-jp-hy2-abcdefgh",BackupSeal=new string('b',64),Node=node,Running=true};
    var blob=Convert.ToBase64String(Encoding.UTF8.GetBytes(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(reply)));
    host.AdminOperation="restart";host.AdminSource="jp-hy2";
    MustFail(()=>host.AdminRequest());
    host.AdminOperation="adopt";Req(host.AdminRequest().Contains("adopt"));
    var next=host.DeepCopy();next.ApplyBinding(blob);
    Req(next.Imports.Count==0&&host.Imports.Count==1&&next.Clients().Count()==2);
    window.TestServicePage(host,"hub");Snap("discovery",1090,810);
    window.TestServicePage(next,"hub");Snap("supervised",1090,810);
    window.TestServicePage(next,"manage");Snap("bound",1090,810);
    window.TestServicePage(next,"advanced");Snap("advanced",925,620);
    var file=Path.Combine(root,"modes.db");
    Engine.Save(file,new List<Machine>{next});next=Engine.Read(file).Single();
    Req(next.Bindings.Count==1&&Engine.LocalProfile(next,null).Contains("YZ-HY2, YZ-AnyTLS"));
    next.Bindings.Clear();Req(next.Clients().Count()==1);
    var ss=new ClientNode{Kind="ss",Port=38443,Secret=Convert.ToBase64String(new byte[16])};
    Req(Engine.Bundle(new[]{ss.AsClient(host)}).Contains("type: ss"));
    a.NextPort=9999;a.NextPassword=new string('c',64);a.FinishRevision(true);Req(a.Port==9999&&a.Password==new string('c',64)&&a.NextPort==0);
    Console.WriteLine("Service discovery, monitor-only authorization, adoption and release OK");
 }
 static void TestDirectFirst(Machine m,string mobile,string original){
    var cl=new JavaScriptSerializer().Deserialize<Machine>("{\"RouteMode\":0,\"SelectionMode\":1}");
    Req(!cl.DisableDns&&!cl.DisableHf&&cl.DirectSites==""&&cl.ProxySites=="");
    Req(mobile.Contains("proxies: [DIRECT, 海外]")&&mobile.Contains("hf-mirror.com,DIRECT")&&
        mobile.Contains("hf.co,HF模型下载")&&mobile.EndsWith("MATCH,其他网站\n")&&mobile.Contains("GEOSITE,gfw,海外"));
    Req(mobile.IndexOf("pypi.org,DIRECT")<mobile.IndexOf("GEOSITE,gfw,海外")&&mobile.Contains("steamcontent.com,DIRECT")&&
        mobile.Contains("store.steampowered.com,海外")&&mobile.Contains("copilot.microsoft.com,海外")&&
        mobile.IndexOf("copilot.microsoft.com,海外")<mobile.IndexOf("SUFFIX,microsoft.com,DIRECT"));
    Req(mobile.Contains("  - name: 其他网站\n    type: select\n    proxies: [DIRECT, 海外]\n")&&
        mobile.Contains("  - name: HF模型下载\n    type: select\n    proxies: [DIRECT, 海外]\n"));
    foreach(var site in new[]{"amazon.com","amazon.co.jp","aws.amazon.com","cloud.oracle.com","dash.cloudflare.com"}){
        int index=mobile.IndexOf("DOMAIN-SUFFIX,"+site+",海外");
        Req(index>=0&&index<mobile.IndexOf("GEOSITE,CN,DIRECT")&&mobile.Contains("'+."+site+"': ['https://1.1.1.1/dns-query#海外'"));
    }
    Req(mobile.Contains("amazon.cn,DIRECT")&&mobile.Contains("amazonaws.cn,DIRECT")&&
        !mobile.Contains("DOMAIN-SUFFIX,amazonaws.com,")&&!mobile.Contains("DOMAIN-SUFFIX,cloudflare.com,")&&
        !mobile.Contains("DOMAIN-SUFFIX,oraclecloud.com,"));
    var imported=m.DeepCopy();
    imported.RouteMode=2;imported.RuleTemplate=Engine.ReadRules(mobile);
    var again=Engine.ClientProfile(Engine.SubscriptionNodes(imported),imported,true);
    Req(again.EndsWith("MATCH,其他网站\n")&&again.Contains("name: 其他网站")&&again.Contains("name: HF模型下载"));
    MustFail(()=>Engine.ReadRules("rules:\n  - DOMAIN,example.org,其他网站\n  - MATCH,海外"));
    var exception=m.DeepCopy();exception.DirectSites="amazon.com";
    var manual=Engine.ClientProfile(Engine.SubscriptionNodes(exception),exception,true);
    Req(manual.IndexOf("amazon.com,DIRECT")<manual.IndexOf("amazon.com,海外")&&
        manual.Contains("'+.amazon.com': ['https://223.5.5.5/dns-query#DIRECT'"));
    Req(manual.Contains("'+.aws.amazon.com': ['https://223.5.5.5/dns-query#DIRECT'"));
    var desktop=Engine.ClientProfile(Engine.SubscriptionNodes(m),m,false);
    Req(desktop.Substring(desktop.IndexOf("proxy-groups:"))==mobile.Substring(mobile.IndexOf("proxy-groups:")));
    var edit=m.DeepCopy();
    edit.ProxySites="example.org\nEXAMPLE.ORG";edit.DirectSites="cdn.example.org";
    var profile=Engine.ClientProfile(Engine.SubscriptionNodes(edit),edit,true);
    Req(profile.IndexOf("SUFFIX,cdn.example.org,DIRECT")<profile.IndexOf("SUFFIX,example.org,海外")&&
        profile.IndexOf("SUFFIX,example.org,海外")==profile.LastIndexOf("SUFFIX,example.org,海外"));
    File.WriteAllText(Path.Combine(root,"exceptions.yaml"),profile);
    foreach(string invalid in new[]{"example.org","hf.co","sub.hf-mirror.com","https://example.org","a.org,REJECT","1.2.3.4","-.example.org","test-.org","x.org\nrules:"}){
        edit.DirectSites=invalid;MustFail(()=>edit.CheckPolicy());
    }
    edit.DirectSites="cdn.example.org";edit.DisableDns=edit.DisableHf=true;
    var path=Path.Combine(root,"policy.db");
    Engine.Save(path,new List<Machine>{edit});edit=Engine.Read(path).Single();
    Req(edit.DirectSites=="cdn.example.org"&&edit.DisableDns&&edit.DisableHf);
    var stripped=Engine.ClientProfile(Engine.SubscriptionNodes(edit),edit,true);
    Req(!stripped.Contains("dns:")&&!stripped.Contains("HF模型下载")&&stripped.Contains("hf.co,DIRECT"));
    File.WriteAllText(Path.Combine(root,"nofeatures.yaml"),stripped);
    const string otherBlock="  - name: 其他网站\n    type: select\n    proxies: [DIRECT, 海外]\n";
    var old=Engine.LocalProfile(edit,null).Replace(otherBlock,"").Replace("MATCH,其他网站","MATCH,DIRECT");
    Req(!old.Contains("其他网站")&&Engine.LocalProfile(m,old)==old);
    var legacy=old.Replace("MATCH,DIRECT","MATCH,海外").Replace("海外","示例出口");
    var preserved=Engine.LocalProfile(m,legacy);
    Req(preserved==legacy&&!preserved.Contains("HF模型下载"));
    var full=Engine.LocalProfile(m,legacy,true);
    Req(full.Contains("proxies: [DIRECT, 示例出口]")&&full.Contains("dns-query#示例出口")&&full.EndsWith("MATCH,其他网站\n")&&
        Engine.LocalProfile(m,full)==full&&Engine.LocalProfile(m,full,true)==full);
    Req(!Engine.LocalProfile(m,full).Contains("DIRECT, 海外"));
    MustFail(()=>Engine.LocalProfile(m,original.Replace(otherBlock,"")));
    MustFail(()=>Engine.LocalProfile(m,original.Replace(otherBlock,otherBlock+otherBlock)));
    File.WriteAllText(Path.Combine(root,"local.yaml"),full);
    File.WriteAllText(Path.Combine(root,"roundtrip.yaml"),again);
    MustFail(()=>Engine.LocalProfile(m,original.Replace("    proxies: [DIRECT, 海外]","    proxies: [DIRECT, 海外]\n  - name: HF模型下载")));
    MustFail(()=>Engine.LocalProfile(m,original.Replace("MATCH,其他网站","bad")));
    var folder=Path.Combine(root,"verge-"+Guid.NewGuid().ToString("N"));
    var file=Path.Combine(folder,"profiles","Ldemo.yaml");
    Directory.CreateDirectory(Path.GetDirectoryName(file));
    File.WriteAllText(Path.Combine(folder,"profiles.yaml"),"items:\n- uid: Ldemo\n  option:\n    rules: Rtest\n    groups: Gtest\n- uid: Lother\n");
    File.WriteAllText(Path.Combine(folder,"profiles","Gtest.yaml"),"append:\n- name: HF模型下载\n  type: select\n  proxies:\n  - DIRECT\n  - 示例出口\n");
    MustFail(()=>Engine.LocalProfile(m,legacy,true,file));
    File.WriteAllText(Path.Combine(folder,"profiles","Rtest.yaml"),"prepend:\n- DOMAIN-SUFFIX,hf-mirror.com,DIRECT\n- DOMAIN-SUFFIX,hf.co,HF模型下载\n");
    var external=Engine.LocalProfile(m,legacy,true,file);
    Req(!external.Contains("HF模型下载")&&external.Contains("hf.co,DIRECT")&&external.Contains("name: 示例出口"));
    Req(Engine.LocalProfile(m,external,false,file)==external);
    MustFail(()=>Engine.LocalProfile(edit,legacy,true,file));
    Req(external.Contains("name: 其他网站")&&external.Contains("proxies: [DIRECT, 示例出口]"));
    File.WriteAllText(Path.Combine(root,"external.yaml"),external);
    File.AppendAllText(Path.Combine(folder,"profiles","Gtest.yaml"),"- name: 其他网站\n");
    MustFail(()=>Engine.LocalProfile(m,legacy,true,file));
    Console.WriteLine("Direct-first, exception ordering, migration, DNS, HF switch and Verge extensions OK");
 }
 static void TestSubscription(){
    TestModes();
    var m=Machine.New();m.Name="Test";m.Host="1.1.1.1";
    MustFail(()=>Engine.LocalProfile(m,null));
    var h=new ClientNode{Kind="hy2",Port=39184,Sni="yunzhan.invalid",Secret="test-only",Pin=new string('a',64)};
    m.Imports.Add(h);
    var original=Engine.LocalProfile(m,null);
    Req(original.Contains("YZ-HY2")&&!original.Contains("YZ-AnyTLS"));
    var a=m.Instances().Single(n=>n.Kind=="anytls");a.State="已部署";a.Pin=new string('b',64);
    var mobile=Engine.ClientProfile(Engine.SubscriptionNodes(m),m,true);
    Req(!mobile.Contains("mixed-port")&&!mobile.Contains("tun:")&&mobile.Contains("github.com,海外")&&mobile.Contains("huggingface.co,海外"));
    TestDirectFirst(m,mobile,original);
    Req(Engine.ReadRules(mobile).Contains("GEOIP,CN,DIRECT,no-resolve"));
    var policy=m.DeepCopy();
    policy.SelectionMode=1;
    Req(Engine.LocalProfile(policy,original).Contains("type: select"));
    policy.RouteMode=1;
    var global=Engine.ClientProfile(Engine.SubscriptionNodes(policy),policy,true);
    Req(global.Contains("type: fallback")&&global.Contains("MATCH,海外")&&!global.Contains("其他网站")&&!global.Contains("GEOSITE,CN"));
    policy.RouteMode=2;policy.SelectionMode=2;
    policy.RuleTemplate=Engine.ReadRules("proxies:\n  - password: ignored\nrules:\n  - DOMAIN,example.org,出口\n  - MATCH,DIRECT");
    var custom=Engine.ClientProfile(Engine.SubscriptionNodes(policy),policy,true);
    Req(custom.Contains("type: url-test")&&custom.Contains("example.org,海外")&&!custom.Contains("其他网站")&&!custom.Contains("ignored"));
    MustFail(()=>Engine.ReadRules("rules:\n  - MATCH,one\n  - MATCH,two"));
    MustFail(()=>Engine.ReadRules("rules:\n  - DOMAIN,x,one\n  - MATCH,two"));
    MustFail(()=>Engine.ReadRules("rules:\n  - IP-CIDR,1.1.1.1/90,DIRECT\n  - MATCH,one"));
    MustFail(()=>Engine.ReadRules("rules:\n  - RULE-SET,x,DIRECT\n  - MATCH,one"));
    policy.ExcludedClients.Add(h.Id);
    Req(Engine.SubscriptionNodes(policy).Count==1&&Engine.SubscriptionNodes(m).Count==2);
    policy.Extra.Single(n=>n.Kind=="anytls").State="需检查";
    MustFail(()=>Engine.CheckRefresh(policy));
    File.WriteAllText(Path.Combine(root,"mobile.yaml"),mobile);
    File.WriteAllText(Path.Combine(root,"fallback.yaml"),global);
    File.WriteAllText(Path.Combine(root,"custom.yaml"),custom);
    var prior=original.Replace("sni: 'yunzhan.invalid'","sni: 'old.example'").Replace("rules:\n","rules:\n  - DOMAIN,test.example,DIRECT\n");
    var next=Engine.LocalProfile(m,prior);
    Req(next.Contains("proxies: [YZ-HY2, YZ-AnyTLS]")&&next.Contains("sni: 'old.example'")&&
        next.Contains("test.example,DIRECT")&&!next.Contains("wireguard")&&Engine.LocalProfile(m,next)==next);
    MustFail(()=>Engine.LocalProfile(m,prior.Replace(m.Id,Guid.NewGuid().ToString("N"))));
    MustFail(()=>Engine.LocalProfile(m,prior.Replace("# YunZhan nodes end","")));
    MustFail(()=>Engine.LocalProfile(m,prior.Replace("proxy-groups:","rules:\nproxy-groups:")));
    a.Pending=true;Req(!Engine.LocalProfile(m,next).Contains("YZ-AnyTLS"));a.Pending=false;
    a.Missing=true;Req(!Engine.LocalProfile(m,next).Contains("YZ-AnyTLS"));a.Missing=false;
    var folder=Path.Combine(root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
    var old=Engine.Home;
    try{
        Engine.Home=folder;
        var source=Engine.LocalTarget(m,folder);
        Engine.SaveLocal(source,null,prior);
        var local=Path.Combine(folder,"Lexample.yaml");File.Copy(source,local);
        File.Copy(source,Path.Combine(folder,"Rremote.yaml"));
        Req(Engine.LocalTarget(m,folder)==local);
        var before=File.ReadAllBytes(local);
        Engine.SaveLocal(local,before,next);
        Req(Engine.PreviousProfile(m,local).SequenceEqual(before));
        Req(File.ReadAllText(local)==next&&File.ReadAllText(source)==prior);
        var backup=File.ReadAllBytes(Path.Combine(folder,"subscriptions","Lexample.yaml.previous.dpapi"));
        Req(System.Security.Cryptography.ProtectedData.Unprotect(backup,null,System.Security.Cryptography.DataProtectionScope.CurrentUser).SequenceEqual(before));
        MustFail(()=>Engine.SaveLocal(local,before,prior));
        File.Copy(local,Path.Combine(folder,"Lsecond.yaml"));
        MustFail(()=>Engine.LocalTarget(m,folder));
    }finally{Engine.Home=old;}
    Console.WriteLine("Per-server profile, import, local update, encrypted backup and conflicts OK");
 }
 static void TestImports(){
    TestSubscription();
    var host=Machine.New();host.Host="1.1.1.1";host.Name="测试服务器";
    host.ImportAccount="one";host.ImportSource="sing";string result=null;
    using(var b=new Engine.Batch(()=>Fake("batchNode")))b.Run(host,"import-node",x=>result=x,null);
    var node=Engine.DecodeNode(result,"hy2","example.org");
    Req(node.Port==443&&node.Secret=="mock-only");
    MustFail(()=>Engine.DecodeNode(result,"anytls","example.org"));
    MustFail(()=>Engine.DecodeNode(result,"hy2",""));
    using(var b=new Engine.Batch(()=>Fake("batchNodeTwice")))MustFail(()=>b.Run(host,"import-node",x=>{},null));
    foreach(string kind in new[]{"hy2","anytls","vless"}){
        var p=new ClientNode{Port=kind=="hy2"?443:kind=="anytls"?9443:8443,Kind=kind,Sni="example.org",
            Secret="test @:/?#&%'密碼",Pin=new string('b',64)};
        if(kind=="vless"){p.Secret=Guid.Empty.ToString();p.PublicKey=new string('A',43);p.ShortId="aabb";p.Pin="";}
        if(kind=="hy2")p.Obfs="a%&'b";
        var m=p.AsClient(host);var uri=ClientNode.Link(m);
        var parsed=ClientNode.ParseLink(uri,host.Host);
        Req(parsed.Yaml()==p.Yaml()&&uri.IndexOf("insecure")<0);
        if(kind!="vless")Req(uri.Contains(kind=="hy2"?"pinSHA256=":"hpkp=")&&!uri.Contains(" @"));
        MustFail(()=>ClientNode.ParseLink(uri,"8.8.8.8"));
        MustFail(()=>ClientNode.ParseLink(uri.Replace("?sni","?insecure=1&sni"),host.Host));
        MustFail(()=>ClientNode.ParseLink(uri.Replace("?sni","?sni=wrong&sni"),host.Host));
        MustFail(()=>ClientNode.ParseLink(uri.Replace("?sni","?unsupported=1&sni"),host.Host));
        host.Imports.Add(parsed);
    }
    var rows=new List<Machine>{host};
    var path=Path.Combine(root,"imported.db");
    Engine.Save(path,rows);
    Req(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("test @"));
    var copy=Engine.Read(path).Single();
    Req(copy.Imports.Count==3&&copy.Instances().All(m=>!m.InUse)&&copy.Clients().Count()==3);
    var yaml=Engine.Bundle(copy.Clients());
    Req(yaml.Contains("type: anytls")&&yaml.Contains("type: vless")&&yaml.Contains("type: hysteria2")&&yaml.Contains("%''密碼"));
    var client=copy.Clients().First();
    using(var b=new Engine.Batch(()=>{throw new Exception("Unexpected connection");})){
        try{b.Run(client,"check",x=>{},null);Req(false);}catch(InvalidOperationException e){Req(e.Message.Contains("没有远端管理权限"));}
    }
    var edit=host.DeepCopy();edit.Host="8.8.8.8";MustFail(()=>Engine.Upsert(rows,host,edit));
    var dest=Path.Combine(root,Guid.NewGuid().ToString("N")+".yzbak");
    Engine.ExportBackup(dest,rows);Req(Engine.Read(dest).Single().Imports.Count==3);File.Delete(dest);
    host.Imports.Add(host.Imports[0]);MustFail(()=>Engine.Save(path,rows));
    var normal=Machine.New();normal.Name="fixture";normal.Host=host.Host;normal.State="已部署";normal.Pin=new string('c',64);
    Req(ClientNode.Link(normal).Contains("pinSHA256="+normal.Pin));
    normal.Kind="anytls";Req(ClientNode.Link(normal).Contains("hpkp="+normal.Pin));
    normal.Kind="wg";MustFail(()=>ClientNode.Link(normal));
    var oldHome=Engine.Home;
    try{
        Engine.Home=Path.Combine(root,"import-ui");
        var clean=Machine.New();clean.Name="测试服务器";clean.Host=host.Host;
        window.ImportFlowTest(clean,ClientNode.Link(host.Imports.First().AsClient(host)),name=>Snap(name));
        Req(Engine.Read(Engine.StorePath).Single().Imports.Single().Kind=="hy2");
    }finally{Engine.Home=oldHome;}
    TestOnline(copy.DeepCopy());
    window.ImportPage(copy);Snap("imports");Snap("imports-small",925,610);
    window.Profiles(copy);Snap("share");Snap("share-small",925,610);
    window.PolicyFlowTest(name=>Snap(name));
    Console.WriteLine("Import SSH frames, DPAPI persistence, export, URI round trips and isolation OK");
 }
 static void TestOnline(Machine m){
    window.Online(m);Snap("online-setup",925,650);
    var phone=new FeedDevice{Name="我的手机",Secret=Engine.RandomHex()};
    var feed=new FeedConfig{Domain="feed.example.org",Revision=Guid.NewGuid().ToString("N")};
    feed.Devices.Add(phone);
    var url=feed.Link(phone);
    Req(url.StartsWith("https://feed.example.org:10443/s/")&&url.EndsWith(".yaml"));
    var other=feed.Copy();other.Devices.Add(phone);MustFail(()=>other.Validate());
    other=feed.Copy();other.Domain="localhost/evil";MustFail(()=>other.Validate());
    m.NextFeed=feed;m.FeedOperation="publish";
    string body=m.FeedRequest();
    Req(body.StartsWith("{\"act\":\"feed\",")&&!body.Contains(phone.Secret)&&body.Contains(phone.Digest)&&!body.Contains(m.Password));
    var data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(body);
    var yaml=Encoding.UTF8.GetString(Convert.FromBase64String((string)data["profile"]));
    Req(yaml.Contains("type: anytls")&&yaml.Contains("type: hysteria2")&&!yaml.Contains("type: wireguard")&&!yaml.Contains("mixed-port:"));
    Req(yaml==Engine.ClientProfile(Engine.SubscriptionNodes(m),m,true));
    File.WriteAllText(Path.Combine(root,"online.yaml"),yaml);
    var path=Path.Combine(root,"feed.db");
    Engine.Save(path,new List<Machine>{m});
    Req(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(phone.Secret));
    m=Engine.Read(path).Single();
    Req(m.FeedPending&&m.NextFeed.Devices[0].Secret==phone.Secret);
    var response=new FeedReceipt{Revision=feed.Revision,Active=true,Times=new Dictionary<string,long>()};
    m.ResolveFeed(response);Req(m.Feed!=null&&!m.FeedPending);
    m.NextFeed=m.Feed.Copy();m.NextFeed.Devices.Clear();m.NextFeed.Revision=Guid.NewGuid().ToString("N");
    m.FeedOperation="devices";
    Req(!m.FeedRequest().Contains(phone.Digest)&&m.FeedRequest().Contains("\"profile\":\"\""));
    MustFail(()=>m.ResolveFeed(new FeedReceipt{Revision="foreign",Times=response.Times}));
    Req(m.FeedPending);m.ResolveFeed(response);
    Req(!m.FeedPending&&m.Feed.Devices.Count==1);
    window.Online(m,response);Snap("online-devices");Snap("online-small",925,610);
    m.RemovingFeed=true;m.FeedOperation="remove";Req(!m.FeedRequest().Contains(phone.Digest));
    m.ResolveFeed(new FeedReceipt{Revision="",Times=response.Times});
    Req(m.Feed==null&&!m.FeedPending);
    Console.WriteLine("HTTPS profile, device links, lost replies, encrypted state and revoke OK");
 }
 static void TestGuide(){
    var original=ui;
    try{
        var guide=new Shell.GuideView();ui=guide.Root;
        Req(guide.Selected=="快速上手"&&guide.Matches==18&&guide.Titles.Contains("管理模式")&&guide.Titles.Contains("重新接管云栈节点"));
        Snap("guide",920,720);Snap("guide-small",665,470);
        foreach(var name in guide.Titles){guide.Select(name);Req(guide.Selected==name);}
        guide.Search.Text="passPHRASE";Req(guide.Matches>=2);
        guide.Search.Text="权限过宽";Req(guide.Matches>=2);
        Snap("guide-search",900,640);
        guide.Search.Clear();Req(guide.Selected=="添加服务器"&&guide.Matches==18);
        guide.Search.Text="yz_no_such_topic";Req(guide.Selected==null&&guide.Matches==0);
        guide.Select("添加服务器");Req(guide.Matches==18&&guide.Selected=="添加服务器"&&guide.Search.Text=="");
        Console.WriteLine("Embedded guide: chapters, search, no results and reset OK");
    }finally{ui=original;}
 }
 static void Pump(){
    var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1860)};
    timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);
 }
 static ProcessStartInfo Fake(string op){
    return new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--fixture "+op){WorkingDirectory=root,CreateNoWindow=true};
 }
 static int Fixture(string op){
    if(op.StartsWith("batch")){
       using(var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8))
       using(var w=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false))){
           var script=Engine.Script().Replace("__REQUEST_JSON__","{}")+"\n";
           var buf=new char[script.Length];
           if(input.ReadBlock(buf,0,buf.Length)!=buf.Length||new string(buf)!=script)return 3;
           w.AutoFlush=true;
           int i=0;string line;
           while((line=input.ReadLine())!=null){
               i++;
               if(op.StartsWith("batchNode")){
                   var req=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(line);
                   if(req.Count!=4||req["act"]!="import-node"||req["source"]!="sing"||req["kind"]!="hy2"||req["account"]!="one")return 8;
                   string payload=Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"Kind\":\"hy2\",\"Port\":443,\"Secret\":\"mock-only\"}"));
                   w.WriteLine("YZ1|node|"+payload);
                   if(op=="batchNodeTwice")w.WriteLine("YZ1|node|"+payload);
               }
               else if(op.StartsWith("batchHost")){
                   var request=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(line);
                   if(i>2||request.Count!=(i==1?2:3)||request["act"]!=(i==1?"inspect":"stats")||request["kind"]!="hy2")return 6;
                   if(i==1)w.WriteLine("YZ1|inventory|"+(op=="batchHostNoSample"?"hy2":op.Substring(9)));
                   else if(op=="batchHostNoSample")w.WriteLine("YZ1|error|unavailable");
                   else{
                       foreach(var k in Machine.Kinds)w.WriteLine("YZ1|unit|"+k+",inactive,-1,-1,,-1,-1");
                       w.WriteLine("YZ1|sample|19,20,30,100,200,40,2,A");
                   }
               }
               else if(op=="batchInspect")w.WriteLine("YZ1|inventory|clear");
               else if(op=="batchConflict")w.WriteLine("YZ1|error|conflict");
               else if(op=="batchDouble"){w.WriteLine("YZ1|inventory|clear");w.WriteLine("YZ1|eligible|OK");}
               else if(op=="batchWait")System.Threading.Thread.Sleep(30000);
               else if(op=="batchRecover"){
                   if(i>1)w.WriteLine("YZ1|public|"+new string('A',43)+"=");
                   w.WriteLine("YZ1|access|dynamic");
                   w.WriteLine("YZ1|stopped|"+new string('f',64));
               }
               else if(op.StartsWith("batchSnapshot")){
                   w.WriteLine("YZ1|access|fixed");
                   w.WriteLine("YZ1|"+op.Substring("batchSnapshot".Length)+"|"+new string('f',64));
               }
               else if(op.StartsWith("batchChanged")){
                   w.WriteLine("YZ1|public|"+new string(i==1?'B':'A',42)+"A"+(op.EndsWith("wg")?"=":""));
                   w.WriteLine("YZ1|access|fixed");
                   w.WriteLine("YZ1|stopped|"+new string('f',64));
               }
               else if(op=="batch"&&i==1)w.WriteLine("YZ1|error|first");
               else if(i==3){w.WriteLine("YZ1|access|fixed");w.WriteLine("YZ1|ready|"+new string('f',64));}
               else w.WriteLine("YZ1|eligible|OK");
               if(op=="batchEOF")return 0;
               w.WriteLine("YZ1|end|"+(op=="batchWrong"?9:i));
           }
       }
       return 0;
    }
    using(var b=new MemoryStream()){
       Console.OpenStandardInput().CopyTo(b);
       if(b.Length==0)return 2;
       if(new[]{"check","install","repair","remove"}.Contains(op))
          File.WriteAllBytes(Path.Combine(root,"dummy-"+op+".py"),b.ToArray());
    }
    using(var w=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false))){
       w.WriteLine("Test banner");w.WriteLine("YZ1|check|模拟通信成功");
       if(op=="sourceChanged"){
           w.WriteLine("YZ1|access|fixed");w.WriteLine("YZ1|source|changed");
           w.WriteLine("YZ1|error|出口地址有变化");return 0;
       }
       string done=op=="check"?"YZ1|eligible|OK":op=="remove"?"YZ1|removed|OK":"YZ1|ready|"+new string('f',64);
       if(op=="notInstalled")done="YZ1|notinstalled|OK";
       else if(op=="conflictingAbsence"){w.WriteLine("YZ1|access|fixed");done="YZ1|notinstalled|OK";}
       else if(op.StartsWith("stopped")){
           done="YZ1|stopped|"+new string(op=="stoppedWrongPin"?'e':'f',64);
           if(op!="stoppedNoMode")w.WriteLine(op=="stoppedDynamic"?"YZ1|access|dynamic":"YZ1|access|fixed");
       }
       else if(op=="mobile")w.WriteLine("YZ1|access|dynamic");
       else if(op=="badAccess")w.WriteLine("YZ1|access|unknown");
       else if(op!="missingAccess"&&op!="check"&&op!="remove")w.WriteLine("YZ1|access|fixed");
       if(op=="duplicate")w.WriteLine(done);
       if(op=="error")w.WriteLine("YZ1|error|中断");
       w.WriteLine(op=="truncated"?"YZ1|ready|0123":done);
    }
    return op=="nonzero"?255:0;
 }
 [STAThread] public static int Main(string[] args){
  try{
   root=AppDomain.CurrentDomain.BaseDirectory;
   if(args.Length==2&&args[0]=="--fixture")return Fixture(args[1]);
   Engine.Home=Path.Combine(root,"sandbox");
   var m=Machine.New();m.Name="隔离验证";m.Pin=new string('f',64);m.Host="1.1.1.1";m.State="已部署";
   string home=Engine.StorePath;
   Engine.Save(home,new List<Machine>{m});
   Req(!File.ReadAllText(home).Contains(m.Password));var l=Engine.Read(home);Req(l.Count==1&&l[0].Password==m.Password);
   Engine.Save(home,l);Req(Engine.Read(home).Count==1);
   File.WriteAllText(Path.Combine(root,"dummy.yaml"),Engine.Profile(m,false,7890));
   var full=Engine.Profile(m,false,7890);
   Req(full.Contains("https://223.5.5.5/dns-query#DIRECT")&&full.Contains("'system'")&&full.Contains("GEOSITE,CN,DIRECT")&&full.Contains("MATCH,其他网站"));
   File.WriteAllText(Path.Combine(root,"dummy-run.py"),Engine.Payload(m,"check"));
   File.WriteAllText(Path.Combine(root,"dummy-test.yaml"),Engine.Profile(m,true,42989));
   TestData(m);
   foreach(string host in new[]{"127.0.0.1","10.1.2.3",";echo","192.0.2.1"," 1.2.3.4","-oProxyCommand=abc","0.0.0.0","300.1.2.3"}){
     m.Host=host;bool failed=false;try{Engine.Validate(m);}catch{failed=true;}Req(failed);
   }
   Console.WriteLine("DPAPI, template, input validation OK");
   var app=new Application();System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
   window=new Shell(true);Req(window.Title.Contains(AppUpdate.Current.ToString(3)));ui=(FrameworkElement)window.Content;window.Content=null;
   Snap("home");Snap("small",925,615);
    window.ServersTest();Snap("servers");
    window.EditTest();Snap("new");Snap("new-small",925,610);window.PasswordModeTest();Snap("password-mode");TestGuide();
    window.Backup();Snap("backup");window.SpeedPage();Snap("speed");
    window.Settings();Snap("settings");
    var demo=Machine.New();demo.Name="测试服务器";demo.Host="192.0.2.10";var all=demo.Instances();
    var server=window.MonitorOnlyTest();Snap("monitor-only");Snap("monitor-small",925,610);
    window.Services(server);Snap("services");Snap("services-small",925,610);
    window.Deploy(demo);Snap("choose",925,635);Req(window.UnselectedTest());
    window.testGroup=true;
    window.RunGroup(demo,all,"install",true);Pump();
    Req(all.Count==4&&all.All(n=>n.Ready&&n.DynamicIp));
    window.Hub(demo);Snap("multi");Snap("multi-small",925,620);
    window.Manage(demo,all[1]);Snap("maintain");
    window.RunGroup(demo,new List<Machine>{all[1]},"stop");Pump();
    Req(!all[1].Ready&&all[1].InUse&&all.Count(x=>x.Ready)==3);
    window.RunGroup(demo,new List<Machine>{all[1]},"repair",false);Pump();
    Req(all.All(n=>n.Ready)&&!all[1].DynamicIp&&demo.DynamicIp);
    window.Monitor(demo);Snap("monitor");
    window.Bench(demo);Snap("bench");
    window.MeasureBatch(all,1,new StackPanel(),()=>{});Pump();
    Req(all.All(x=>x.Speed.Contains("MB/s")));
    window.Hub(demo);Snap("overview");
    window.Profiles(demo);Snap("export");
    window.RunGroup(demo,new List<Machine>{demo},"remove");Pump();
    Req(!demo.InUse&&all.Skip(1).All(n=>n.Ready));
    window.testGroup=false;TestImports();Req(window.PollingTest(server));TestRecheckAndRecovery();TestUpdates();TestIdentity();TestLoginMemory();TestServices();TestSshSecret();TestInspect();TestClockCorrection();TestHistoryTransactions();TestDownload();TestReviewFixes();TestV2();
   Req(Engine.Read(home).Count==1);
   Console.WriteLine("Render + simulated check/install/repair/remove OK");
   return 0;
  }catch(Exception e){for(Exception ex=e;ex!=null;ex=ex.InnerException){Console.WriteLine(ex.GetType().FullName);try{Console.WriteLine(ex.Message);}catch{}try{Console.WriteLine(ex.StackTrace);}catch{}}return 1;}
 }
}
public partial class Shell {
 static IEnumerable<T> Descendants<T>(DependencyObject parent) where T:DependencyObject {
    for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
        var child=VisualTreeHelper.GetChild(parent,i);
        if(child is T)yield return (T)child;
        foreach(var item in Descendants<T>(child))yield return item;
    }
 }
 internal void PolicyFlowTest(Action<string> snap){
    var mode=Descendants<ComboBox>(panel).First();
    Engine.Check((string)mode.SelectedItem=="智能省流","默认模式错误");
    var hf=Descendants<CheckBox>(panel).Single(c=>Equals(c.Content,"HF 模型下载组"));
    mode.SelectedIndex=1;Engine.Check(hf.Visibility==Visibility.Collapsed,"全局模式不应显示下载组选项");
    mode.SelectedIndex=2;snap("profile-custom");
    mode.SelectedIndex=0;
    Descendants<Expander>(panel).Single().IsExpanded=true;snap("profile-sites");
    var fields=Descendants<TextBox>(panel).Where(v=>v.AcceptsReturn).ToList();
    Engine.Check(fields.Count==2&&hf.Visibility==Visibility.Visible,"网站例外编辑器显示错误");
    fields[0].Text="cdn.example.org";fields[1].Text="example.org";snap("profile-sites");
 }
 internal void ImportFlowTest(Machine m,string link,Action<string> snap){
    var previous=nodes;nodes=new List<Machine>{m};
    try{
        ImportPage(m);snap("import-start");
        var source=Descendants<ComboBox>(panel).First();
        source.SelectedIndex=4;snap("import-ssh");
        source.SelectedIndex=0;snap("import-start");
        var field=Descendants<PasswordBox>(panel).Single();
        field.Password=link;
        Action<string> click=label=>{
            var btn=Descendants<Button>(panel).First(b=>b.Content is TextBlock&&((TextBlock)b.Content).Text==label);
            btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        click("读取并预览");snap("import-preview");
        Engine.Check(field.Password==""&&m.Imports.Count==0,"预览不可自动导入");
        Engine.Check(!Descendants<TextBlock>(panel).Any(t=>t.Text.Contains("密碼")),"预览出现明文");
        click("加密保存");snap("import-complete");
        Engine.Check(m.Imports.Count==1&&!m.InUse,"导入结果异常");
    }finally{nodes=previous;}
 }
 internal Machine MonitorOnlyTest(){
    var m=Machine.New();m.Name="东京 · 示例服务器";m.Host="192.0.2.10";m.Inventory="hy2";m.OS="Debian 13 · x86_64";
    m.Watched.Add("unit|ssh.service");m.Watched.Add("unit|hysteria-server.service");
    StoreReading(m,new Sample{At=History.Now-5,Boot="sample",Up=2246400,Tx=1,Rx=1});
    StoreReading(m,new Sample{At=History.Now,Boot="sample",Cpu=8,Mem=34,Disk=40,Up=2246405,Connections=12,Tx=1900001,Rx=6000001,
        MemoryTotal=2000000000,DiskTotal=20000000000,DiskFree=12000000000,Listing=FixtureServices()});
    banner="已添加服务器，当前仅监控。未改动服务器上的服务。";
    Hub(m);return m;
 }
 internal bool UnselectedTest(){
    var queue=new Queue<DependencyObject>();queue.Enqueue(panel);int boxes=0;
    while(queue.Count>0){
        var item=queue.Dequeue();
        var c=item as CheckBox;
        if(c!=null){if(c.IsChecked==true)return false;boxes++;}
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++)queue.Enqueue(VisualTreeHelper.GetChild(item,i));
    }
    return boxes>=4;
 }
 internal void PasswordModeTest(){identityEditor.ByPassword.IsChecked=true;}
 internal void TestFailedWrites(){
    var oldNodes=nodes;var oldPrefs=prefs;
    try{
        var method=typeof(History).GetMethod("Query",BindingFlags.NonPublic|BindingFlags.Instance);
        method.Invoke(history,new object[]{"PRAGMA query_only=ON"});
        try{
            bool rejected=false;
            try{ApplyPreferences(new Preferences{Auto=!oldPrefs.Auto});}catch(InvalidOperationException){rejected=true;}
            Engine.Check(rejected&&prefs==oldPrefs,"设置写入失败后改变了当前设置");
        }finally{method.Invoke(history,new object[]{"PRAGMA query_only=OFF"});}
        foreach(var index in new[]{0,1}){
            var m=Machine.New();m.Host="1.2.3.4";m.Name="fixture";
            nodes=new List<Machine>{m};
            var n=m.Instances()[index];n.Pin=new string('a',64);
            Engine.AcceptReply(n,"check","absent","",0);
            var original=n.Password;Persist();
            bool rejected=false;
            using(var block=File.Open(Engine.StorePath,FileMode.Open,FileAccess.Read,FileShare.Read)){
                try{ResetProfile(m,n);}catch(IOException){rejected=true;}catch(UnauthorizedAccessException){rejected=true;}
            }
            Persist();
            Engine.Check(rejected&&nodes.Single()==m&&n.CanReset&&n.Password==original&&
                Engine.Read(Engine.StorePath).Single().Instances()[index].Password==original,"重置失败后原凭据被更改");
            var updated=ResetProfile(m,n);
            var saved=Engine.Read(Engine.StorePath).Single().Instances()[index];
            Engine.Check(nodes.Single()==updated&&!saved.InUse&&saved.Password!=original&&
                saved.Password==updated.Instances()[index].Password,"重置后未保存新档案");
        }
    }finally{prefs=oldPrefs;nodes=oldNodes;}
 }
    static ServiceList FixtureServices(){
        var list=new ServiceList();
        foreach(var item in new[]{"unit|ssh.service|active|enabled","unit|cron.service|active|enabled",
            "unit|systemd-journald.service|active|static","unit|systemd-timesyncd.service|active|enabled",
            "unit|cups.service|inactive|disabled","unit|hysteria-server.service|active|enabled",
            "docker|web|running|","port|0.0.0.0:22|tcp|sshd · PID 340","process|nginx|810|25"})
            list.Append("item:"+item);
        list.Append("listing:ok");
        return list;
    }
    static void Simulate(Machine n,string op,bool wide){
        if(op=="check"){n.Eligible=!n.InUse;if(n.Eligible)n.State="检查通过";return;}
        if(op=="remove"){n.Pin="";n.State="已卸载";n.DynamicIp=false;n.Speed="";}
        else {
            if(op=="repair"||op=="install")n.DynamicIp=wide;
            n.Pin=new string('f',64);n.State=op=="stop"?"已停止":"已部署";
        }
        n.Eligible=false;
    }
 internal bool testGroup;
 static Score TestScore(Machine n,int level){
    return new Score{Node=n.Id,Title=n.Name+" / "+n.Label,Level=level,Cold=152,Repeat=70,Jitter=4,Success=100,Speed=12.5};
 }
 internal bool PollingTest(Machine server){
    prefs.Auto=false;
    try{
        Monitor(server);nextPoll=pollClock.ElapsedMilliseconds+300000;
        WindowState=WindowState.Minimized;Tick();
        if(nextPoll-pollClock.ElapsedMilliseconds<290000)return false;
        WindowState=WindowState.Normal;Tick();
        if(nextPoll-pollClock.ElapsedMilliseconds>5000)return false;
        var due=nextPoll;Tick();
        if(nextPoll!=due)return false;
        Servers();prefs.Auto=false;
        nextPoll=pollClock.ElapsedMilliseconds+300000;Tick();
        return cursor==0&&nextPoll-pollClock.ElapsedMilliseconds<=30000;
    }finally{WindowState=WindowState.Normal;prefs.Auto=false;nodes.Clear();}
 }
}
static class Util {
 public static void ServersTest(this Shell w){typeof(Shell).GetMethod("Servers",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(w,null);}
 public static void EditTest(this Shell w){typeof(Shell).GetMethod("Edit",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(w,new object[]{null});}
}
}
