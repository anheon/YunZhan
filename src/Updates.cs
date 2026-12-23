using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace YunZhan {
internal sealed class AppUpdate {
    const string Api="https://api.github.com/repos/anheon/YunZhan/releases/latest";
    internal const string Releases="https://github.com/anheon/YunZhan/releases";
    const int MaxZip=32*1024*1024;
    internal static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;
    internal static readonly string DirectoryPath=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
    internal static readonly string[] Files={"LICENSE","NOTICE.txt","SOURCE.zip","GUIDE.md","SECURITY.md","THIRD_PARTY.md","YunZhan.exe"};
    internal Version Target;
    internal string Tag {get{return "v"+Target.ToString(3);}}
    string Name {get{return "YunZhan-"+Tag+"-win-x64.zip";}}
    string Url {get{return Releases+"/download/"+Tag+"/"+Name;}}
    int size;
    string digest;
    byte[] package;

    internal static AppUpdate Parse(string json,Version current){
        var response=new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string,object>;
        object tag,draft,pre;
        Engine.Check(response!=null&&response.TryGetValue("draft",out draft)&&false.Equals(draft)
            &&response.TryGetValue("prerelease",out pre)&&false.Equals(pre),"仅支持正式发布的版本。");
        Engine.Check(response.TryGetValue("tag_name",out tag)&&Regex.IsMatch(tag as string??"",@"\Av(?:0|[1-9]\d{0,4})(?:\.(?:0|[1-9]\d{0,4})){2}\z"),"版本号格式无效。");
        var target=new Version(((string)tag).Substring(1)+".0");
        Engine.Check(Math.Max(target.Major,Math.Max(target.Minor,target.Build))<65535,"版本号超出范围。");
        if(target<=current)return null;
        var result=new AppUpdate{Target=target};
        object data;
        Engine.Check(response.TryGetValue("assets",out data)&&data is object[],"未找到发布附件。");
        var matches=((object[])data).OfType<Dictionary<string,object>>().Where(a=>a.ContainsKey("name")&&result.Name.Equals(a["name"])).ToList();
        Engine.Check(matches.Count==1,"未找到唯一的 Windows x64 更新包。");
        var asset=matches[0];
        object url,hash,length,state;
        Engine.Check(asset.TryGetValue("browser_download_url",out url)&&result.Url.Equals(url)
            &&asset.TryGetValue("state",out state)&&"uploaded".Equals(state),"更新包来源或状态无效。");
        Engine.Check(asset.TryGetValue("size",out length)&&length is int&&(int)length>0&&(int)length<=MaxZip,"更新包大小无效。");
        Engine.Check(asset.TryGetValue("digest",out hash)&&Regex.IsMatch(hash as string??"",@"\Asha256:[0-9a-f]{64}\z"),"缺少有效的 GitHub SHA-256 摘要。");
        result.size=(int)length;result.digest=((string)hash).Substring(7);
        return result;
    }
    internal static bool TrustedRedirect(Uri uri){
        return uri.IsAbsoluteUri&&uri.Scheme=="https"&&uri.IsDefaultPort&&uri.UserInfo==""
            &&(uri.Host=="release-assets.githubusercontent.com"||uri.Host=="objects.githubusercontent.com");
    }
    static byte[] Fetch(string url,int limit,CancellationToken token,Action<int> progress){
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var uri=new Uri(url);
        for(int hop=0;hop<4;hop++){
            token.ThrowIfCancellationRequested();
            var request=(HttpWebRequest)WebRequest.Create(uri);
            request.AllowAutoRedirect=false;request.Timeout=15000;request.ReadWriteTimeout=15000;
            request.UserAgent="YunZhan/"+Current.ToString(3);request.UseDefaultCredentials=false;
            using(token.Register(request.Abort))
            using(var response=(HttpWebResponse)request.GetResponse()){
                int status=(int)response.StatusCode;
                if(status==301||status==302||status==303||status==307||status==308){
                    Uri next=null;
                    Engine.Check(url!=Api&&Uri.TryCreate(response.Headers["Location"],UriKind.Absolute,out next)&&TrustedRedirect(next),"已拒绝非官方更新地址。");
                    uri=next;continue;
                }
                Engine.Check(status==200&&response.ContentLength<=limit,"更新响应异常或超过大小限制。");
                using(var input=response.GetResponseStream())
                using(var output=new MemoryStream()){
                    byte[] buffer=new byte[32768];int n,last=-1;
                    while((n=input.Read(buffer,0,buffer.Length))!=0){
                        token.ThrowIfCancellationRequested();
                        Engine.Check(output.Length+n<=limit,"更新响应超过大小限制。");
                        output.Write(buffer,0,n);
                        int percent=(int)(output.Length*100/limit);
                        if(progress!=null&&last!=percent){last=percent;progress(percent);}
                    }
                    return output.ToArray();
                }
            }
        }
        throw new InvalidDataException("更新重定向次数过多。");
    }
    internal static AppUpdate CheckLatest(CancellationToken token){
        return Parse(Encoding.UTF8.GetString(Fetch(Api,1024*1024,token,null)),Current);
    }
    internal static string Hash(byte[] bytes){
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
    }
    internal void Download(CancellationToken token,Action<int> progress){
        Verify(Fetch(Url,size,token,progress));
    }
    internal void Verify(byte[] bytes){
        Engine.Check(bytes.Length==size&&Hash(bytes)==digest,"更新包 SHA-256 或大小不符，已拒绝更新。");
        using(var archive=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read)){
            Engine.Check(archive.Entries.Count==Files.Length&&Files.All(name=>archive.Entries.Count(e=>e.FullName==name)==1)
                &&archive.Entries.All(e=>e.Length>0&&e.Length<=MaxZip)&&archive.Entries.Sum(e=>e.Length)<=MaxZip*2L,
                "更新包文件清单不兼容，请改用正式安装程序。");
        }
        package=bytes;
    }

    const string Registration=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\YunZhan";
    internal void Apply(){
        Engine.Check(Target>Current&&Path.GetFileName(Assembly.GetExecutingAssembly().Location)=="YunZhan.exe","当前程序不支持就地更新。");
        using(var key=Registry.CurrentUser.OpenSubKey(Registration)){
            var path=key==null?null:key.GetValue("InstallLocation") as string;
            if(!String.Equals(path,DirectoryPath,StringComparison.OrdinalIgnoreCase)){
                Engine.Check(!File.Exists(Path.Combine(DirectoryPath,"Uninstall.exe")),"安装记录不匹配，请改用正式安装程序。");
                ReplaceFiles(DirectoryPath,null);
                return;
            }
            Engine.Check((string)key.GetValue("DisplayVersion")==Current.ToString(3)
                &&(string)key.GetValue("UninstallString")=="\""+Path.Combine(path,"Uninstall.exe")+"\"",
                "安装记录与当前版本不一致，请改用正式安装程序。");
            using(var writable=Registry.CurrentUser.OpenSubKey(Registration,true)){
                Engine.Check(writable!=null,"无法更新本机安装记录。");
                ReplaceFiles(DirectoryPath,v=>writable.SetValue("DisplayVersion",v.ToString(3)));
            }
        }
    }

    static bool Regular(string path){
        return File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
    }
    // Windows may keep the old, mapped executable open until process exit.
    // Remove only a previous image whose bytes match its exact backup name.
    internal static void Cleanup(string root){
        try{
            foreach(string path in Directory.GetFiles(root,".yunzhan-*.previous")){
                string name=Path.GetFileName(path);
                if(Regex.IsMatch(name,@"\A\.yunzhan-[a-f0-9]{64}\.previous\z")&&Regular(path)
                   &&new FileInfo(path).Length<=MaxZip&&name==".yunzhan-"+Hash(File.ReadAllBytes(path))+".previous")
                    File.Delete(path);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal void ReplaceFiles(string root,Action<Version> register){
        Engine.Check(package!=null&&Hash(package)==digest,"尚未验证更新包。");
        Engine.Check(Files.All(name=>Regular(Path.Combine(root,name)))&&
            File.ReadLines(Path.Combine(root,"NOTICE.txt")).FirstOrDefault()=="YunZhan "+Current.ToString(3),
            "当前目录不是完整的云栈发行包，请下载官方完整版本。");
        string exe=Path.Combine(root,"YunZhan.exe");
        string backup=Path.Combine(root,".yunzhan-"+Hash(File.ReadAllBytes(exe))+".previous");
        Engine.Check(!File.Exists(backup),"上一次更新文件仍被占用，请重新启动后再试。");
        string staging=Path.Combine(root,".yz-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        bool registered=false,restoreFailed=false;
        var saved=new Stack<string>();
        try{
            using(var zip=new ZipArchive(new MemoryStream(package),ZipArchiveMode.Read)){
                foreach(string name in Files){
                    var entry=zip.GetEntry(name);
                    using(var input=entry.Open())
                    using(var output=new FileStream(Path.Combine(staging,name),FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        var buffer=new byte[32768];int n;
                        while((n=input.Read(buffer,0,buffer.Length))!=0){
                            Engine.Check(output.Length+n<=entry.Length,"更新包解压长度异常。");
                            output.Write(buffer,0,n);
                        }
                        Engine.Check(output.Length==entry.Length,"更新包内容不完整。");
                    }
                }
            }
            string next=Path.Combine(staging,"YunZhan.exe");
            var identity=AssemblyName.GetAssemblyName(next);
            Engine.Check(identity.Name=="YunZhan"&&identity.Version==Target&&
                File.ReadLines(Path.Combine(staging,"NOTICE.txt")).FirstOrDefault()=="YunZhan "+Target.ToString(3),
                "程序版本与发布标签不一致，已取消更新。");
            // Replace the executable last, after every other fallible step.
            foreach(string name in Files.Where(n=>n!="YunZhan.exe")){
                File.Replace(Path.Combine(staging,name),Path.Combine(root,name),Path.Combine(staging,name+".bak"));
                saved.Push(name);
            }
            if(register!=null){register(Target);registered=true;}
            File.Replace(next,exe,backup);
        }catch{
            if(registered)try{register(Current);}catch{restoreFailed=true;}
            foreach(var name in saved){
                try{File.Replace(Path.Combine(staging,name+".bak"),Path.Combine(root,name),null);}
                catch{restoreFailed=true;}
            }
            if(restoreFailed)throw new IOException("部分文件无法还原，请用正式安装程序修复。备份位于 "+staging);
            throw;
        }finally{
            if(!restoreFailed){
                try{
                    foreach(string name in Files){
                        File.Delete(Path.Combine(staging,name));
                        File.Delete(Path.Combine(staging,name+".bak"));
                    }
                    Directory.Delete(staging);
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}

public partial class Shell {
    Action updateView;
    CancellationTokenSource updateJob;
    AppUpdate availableUpdate,pendingUpdate;
    bool restartForUpdate,updateClosed;
    string updateStatus="仅检查 GitHub 上的正式版本。";
    DateTime nextUpdateCheck;
    void InitUpdates(){
        AppUpdate.Cleanup(AppUpdate.DirectoryPath);
        Loaded+=delegate{AutoCheck();};
        clock.Tick+=delegate{AutoCheck();};
        Closed+=delegate{
            updateClosed=true;
            if(updateJob!=null)updateJob.Cancel();
        };
    }
    void AutoCheck(){
        if(!IsLoaded||!prefs.AutoUpdate||updateClosed||busy||demoPage||pendingUpdate!=null||updateJob!=null
            ||DateTime.UtcNow<nextUpdateCheck)return;
        nextUpdateCheck=DateTime.UtcNow.AddHours(24);
        CheckForUpdates(true);
    }
    void ShowUpdate(string status){
        updateStatus=status;
        if(updateView!=null)updateView();
    }
    bool cancelledUpdate;
    void CancelUpdate(){
        cancelledUpdate=true;
        if(updateJob!=null)updateJob.Cancel();
        pendingUpdate=null;availableUpdate=null;
        ShowUpdate("已取消本次更新。");
    }
    void UpdatePanel(){
        var automatic=Option("自动更新",prefs.AutoUpdate);
        var status=T(updateStatus,13,Muted);
        var actions=Actions();
        automatic.Click+=delegate{
            var copy=prefs.Copy();
            copy.AutoUpdate=automatic.IsChecked==true;
            try{ApplyPreferences(copy);}
            catch(Exception ex){automatic.IsChecked=prefs.AutoUpdate;Error(ex);return;}
            if(!prefs.AutoUpdate){
                if(updateJob!=null||pendingUpdate!=null)CancelUpdate();
                ShowUpdate("自动更新已关闭，可随时手动检查。");
            }else{nextUpdateCheck=DateTime.MinValue;AutoCheck();}
        };
        bool transferring=false;
        updateView=delegate{
            status.Text=updateStatus;
            if(transferring&&updateJob!=null)return;
            transferring=updateJob!=null;
            actions.Children.Clear();
            if(updateJob!=null)actions.Children.Add(Lite("取消",CancelUpdate));
            else if(pendingUpdate!=null){
                actions.Children.Add(Btn("立即重启更新",()=>{
                    if(!Ask("重启更新","退出云栈并更新至 "+pendingUpdate.Tag+"，然后重新打开？"))return;
                    restartForUpdate=true;Close();
                }));
                actions.Children.Add(Pad(Lite("取消本次更新",CancelUpdate),8));
            }else{
                if(availableUpdate!=null)actions.Children.Add(Pad(Btn("下载并更新到 "+availableUpdate.Tag,()=>CheckForUpdates(false,true)),0,0,8));
                actions.Children.Add(Btn("检查更新",()=>CheckForUpdates(false)));
            }
            actions.Children.Add(Pad(Lite("查看发布说明",()=>Process.Start(AppUpdate.Releases)),8));
        };
        updateView();
        Add(Card(V(Split(T("软件更新    v"+AppUpdate.Current.ToString(3),16,Ink,true),automatic),
            Pad(T("开启后在启动时及每 24 小时检查一次。新版本下载并校验后，在正常退出时安装。开关立即生效。",13,Muted),0,8),
            Pad(status,0,8),Pad(actions,0,12))));
    }
    async void CheckForUpdates(bool automatic,bool download=false){
        if(updateClosed||updateJob!=null||pendingUpdate!=null)return;
        var job=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        updateJob=job;cancelledUpdate=false;
        try{
            if(!download){
                availableUpdate=null;
                ShowUpdate("正在检查最新正式版…");
                var found=await Task.Run(()=>AppUpdate.CheckLatest(job.Token));
                job.Token.ThrowIfCancellationRequested();
                availableUpdate=found;
                if(found==null){ShowUpdate("当前已是最新正式版。");return;}
                if(!automatic){ShowUpdate("发现新版本 "+found.Tag+"，下载并校验后将在退出时安装。");return;}
            }
            var update=availableUpdate;
            ShowUpdate("正在下载 "+update.Tag+"…");
            IProgress<int> progress=new Progress<int>(percent=>{
                if(updateJob==job&&!job.IsCancellationRequested)ShowUpdate("正在下载 "+update.Tag+"   "+percent+"%");
            });
            await Task.Run(()=>update.Download(job.Token,progress.Report));
            job.Token.ThrowIfCancellationRequested();
            if(automatic&&!prefs.AutoUpdate)return;
            pendingUpdate=update;
            ShowUpdate(update.Tag+" 已通过 SHA-256 校验，将在正常退出时安装。");
        }catch(Exception ex){
            if(!updateClosed&&job.IsCancellationRequested){
                if(!cancelledUpdate)ShowUpdate("更新请求超时，请稍后重试。");
            }else if(!updateClosed){
                ShowUpdate(ex is InvalidOperationException?ex.Message:"无法获取更新，请检查网络或稍后重试。");
            }
        }finally{
            updateJob=null;job.Dispose();
            if(!updateClosed&&updateView!=null)updateView();
        }
    }
    internal bool ApplyPendingUpdate(){
        if(pendingUpdate==null)return false;
        try{
            pendingUpdate.Apply();
            return restartForUpdate;
        }catch(Exception ex){
            MessageBox.Show("更新未完成。请检查程序目录写入权限或下载官方完整版本。\n"+ex.Message,
                "云栈 · 软件更新",MessageBoxButton.OK,MessageBoxImage.Warning);
            return false;
        }
    }
}
}
