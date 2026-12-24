using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace YunZhan {
public partial class Machine {
    // Only the server row serializes this DPAPI blob. Protocol rows use the
    // parent identity at runtime, without duplicating it in the profile.
    // Empty denotes pre-2.2.1 profiles that used the OpenSSH defaults.
    public string SshAuth="";
    public string ProtectedKey="";
    internal bool HasIdentity {get{return !String.IsNullOrEmpty(KeyFile)||InlineKey!="";}}
    internal string LoginMode {get{return HasIdentity?"key":SshAuth;}}
    internal string ParentKey;
    internal string InlineKey {get{return (Kind=="hy2"?ProtectedKey:ParentKey)??"";}}
    internal void CopyIdentity(Machine source){
        SshAuth=source.LoginMode;
        KeyFile=source.KeyFile;
        ProtectedKey=source.InlineKey;
    }
}

public static partial class Engine {
    internal const int MaxKeyLength=65536;
    static readonly byte[] KeyContext=Encoding.ASCII.GetBytes("YunZhan/SSH/PrivateKey/v1");
    internal static string NormalizeKey(string text){
        Check(!String.IsNullOrWhiteSpace(text),"请选择完整的 SSH 私钥文件。");
        Check(text.Length<=MaxKeyLength,"私钥不能超过 64 KB。");
        string value=text.Trim().TrimStart('\uFEFF').Replace("\r\n","\n").Replace('\r','\n');
        var lines=value.Split('\n');
        var header=Regex.Match(lines[0],@"\A-----BEGIN ((?:(?:OPENSSH|RSA|EC|DSA|ENCRYPTED) )?PRIVATE KEY)-----\z");
        Check(header.Success&&lines.Length>=3&&lines.Last()=="-----END "+header.Groups[1].Value+"-----",
            "请选择完整的 OpenSSH 或 PEM 私钥文件，不能使用 .pub 公钥。");
        int start=1;
        if(lines[1]=="Proc-Type: 4,ENCRYPTED"){
            Check(lines.Length>5&&Regex.IsMatch(lines[2],@"\ADEK-Info: [A-Za-z0-9-]+,[0-9a-fA-F]+\z")&&lines[3]=="",
                "加密 PEM 的头部不完整。");
            start=4;
        }
        var body=lines.Skip(start).Take(lines.Length-start-1).ToArray();
        Check(body.All(x=>Regex.IsMatch(x,@"\A[A-Za-z0-9+/]+=*\z")),"私钥正文含有无效字符或多个密钥。");
        byte[] decoded;
        try{decoded=Convert.FromBase64String(String.Concat(body));}
        catch(FormatException){throw new InvalidDataException("私钥正文不完整，请检查私钥文件。");}
        try{
            // Traditional encrypted PEM wraps ciphertext rather than a DER sequence.
            Check(decoded.Length>32&&(header.Groups[1].Value=="OPENSSH PRIVATE KEY"?
                Encoding.ASCII.GetString(decoded,0,15)=="openssh-key-v1\0":start==4||decoded[0]==0x30),
                "私钥格式与头部不匹配，请检查私钥文件。");
        }finally{Array.Clear(decoded,0,decoded.Length);}
        return value+"\n";
    }
    internal static List<Machine> BackupRows(List<Machine> rows){
        return rows.Select(row=>{
            var copy=row.DeepCopy();
            copy.SshAuth=row.LoginMode;
            foreach(var part in copy.Instances(false))part.ProtectedKey=part.ParentKey="";
            return copy;
        }).ToList();
    }
    // Windows OpenSSH expects a closed file for -i. Create it with a private
    // ACL before writing any data and remove it as soon as login completes.
    internal sealed class SessionKey:IDisposable {
        internal readonly string FileName;
        internal SessionKey(string blob){
            byte[] raw;
            try{raw=ProtectedData.Unprotect(Convert.FromBase64String(blob),KeyContext,DataProtectionScope.CurrentUser);}
            catch(CryptographicException){throw new InvalidDataException("无法解密本机 SSH 私钥，请编辑档案并选择私钥文件。");}
            catch(FormatException){throw new InvalidDataException("本机 SSH 私钥记录损坏，请选择私钥文件。");}
            bool created=false;
            try{
                Directory.CreateDirectory(Home);
                FileName=Path.Combine(Home,"ssh-session-"+Guid.NewGuid().ToString("N")+".key");
                var acl=new FileSecurity();
                using(var user=WindowsIdentity.GetCurrent()){
                    acl.SetOwner(user.User);acl.SetAccessRuleProtection(true,false);
                    acl.AddAccessRule(new FileSystemAccessRule(user.User,FileSystemRights.FullControl,AccessControlType.Allow));
                }
                using(var f=new FileStream(FileName,FileMode.CreateNew,FileSystemRights.Read|FileSystemRights.Write,
                    FileShare.None,4096,FileOptions.None,acl)){
                    created=true;
                    f.Write(raw,0,raw.Length);
                }
            }catch{
                if(created)Dispose();
                throw;
            }finally{Array.Clear(raw,0,raw.Length);}
        }
        public void Dispose(){File.Delete(FileName);}
        internal static void Cleanup(){
            if(!Directory.Exists(Home))return;
            string[] paths;
            try{paths=Directory.GetFiles(Home,"ssh-session-*.key");}
            catch(IOException){return;}catch(UnauthorizedAccessException){return;}
            foreach(string path in paths){
                if(!Regex.IsMatch(Path.GetFileName(path),@"\Assh-session-[a-f0-9]{32}\.key\z"))continue;
                try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}

public partial class Shell {
    internal sealed class IdentityEditor {
        internal readonly RadioButton ByKey,ByPassword,Legacy;
        internal readonly TextBlock FileStatus;
        internal readonly Button Permissions;
        internal bool FileUpdated {get;private set;}
        readonly Func<string,bool> confirmRepair;
        internal readonly TextBox FilePath;
        internal readonly FrameworkElement View;
        readonly string saved;
        static RadioButton Mode(string title){
            return new RadioButton{Content=title,FontSize=14,Foreground=B(Ink),VerticalAlignment=VerticalAlignment.Center};
        }
        internal IdentityEditor(Machine machine,bool existing=false,Func<string,bool> confirm=null){
            confirmRepair=confirm;
            ByKey=Mode("SSH 密钥登录（推荐）");ByPassword=Mode("账号密码登录");
            Legacy=Mode("沿用系统默认");
            bool legacy=existing&&machine.LoginMode=="";
            var modes=H(T("登录方式",14,Ink,true),Pad(ByKey,24),Pad(ByPassword,20),legacy?Pad(Legacy,20):null);
            var hint=T("",13,Muted);
            saved=machine.InlineKey;
            var header=T("SSH 私钥文件 *",14,Ink,true);
            FilePath=Field(machine.KeyFile,1024);FilePath.IsReadOnly=true;
            var browse=Lite("选择文件",()=>{
                var d=new OpenFileDialog{Title="选择 OpenSSH 私钥（不要选 .pub）",Filter="密钥文件|*.*",RestoreDirectory=true};
                var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".ssh");
                if(Directory.Exists(folder))d.InitialDirectory=folder;
                if(d.ShowDialog()==true)SelectFile(d.FileName);
            });
            FilePath.AllowDrop=false;
            FileStatus=T("",12,Muted);
            Permissions=Lite("检查权限",()=>{try{CheckFile(true);}catch(OperationCanceledException){}});
            FilePath.TextChanged+=delegate{RefreshFile();};
            RefreshFile();
            var fileBox=V(Split(Pad(FilePath,0,0,10),H(browse,Pad(Permissions,8),Btn("清空",()=>FilePath.Clear(),White,Muted))),
                Pad(FileStatus,0,6));
            var keyBox=V(header,Pad(fileBox,0,9));
            View=V(modes,Pad(keyBox,0,16),Pad(hint,0,9));
            Action refresh=delegate{
                bool key=ByKey.IsChecked==true;
                keyBox.Visibility=key?Visibility.Visible:Visibility.Collapsed;
                hint.Visibility=key?Visibility.Collapsed:Visibility.Visible;
                hint.Text=ByPassword.IsChecked==true?"仅适用于服务器账号密码。若命令含 -i，请选密钥登录，连接时再输入私钥口令。需要自动刷新时，请在登录时勾选本次运行记住密码。":
                    "旧档案继续使用系统默认密钥或密码。选择其他方式并保存后将停用此选项。";
            };
            ByKey.Checked+=delegate{refresh();};ByPassword.Checked+=delegate{refresh();};Legacy.Checked+=delegate{refresh();};
            if(legacy)Legacy.IsChecked=true;
            else if(machine.LoginMode=="password")ByPassword.IsChecked=true;
            else ByKey.IsChecked=true;
        }
        void RefreshFile(){
            Permissions.IsEnabled=FilePath.Text!="";
            if(Permissions.IsEnabled){
                try{CheckFile(false);}catch(Exception){ /* Inline feedback is set by CheckFile. */ }
            }else{
                FileStatus.Foreground=B(Muted);
                FileStatus.Text=saved!=""?"已保留旧版加密私钥。留空继续使用，选择文件并保存后替换。":
                    "请选择 SSH 命令中 -i 后的私钥文件，勿选 .pub 公钥。加密私钥会在连接时提示输入口令。";
                ((TextBlock)Permissions.Content).Text="检查权限";
            }
        }
        internal void CheckFile(bool repair){
            FileStatus.Foreground=B("#CF5329");
            ((TextBlock)Permissions.Content).Text="检查权限";
            try{
                if(!Engine.CheckKeyFile(FilePath.Text)){
                    FileStatus.Text="文件权限过宽。请点击「修复权限」，确认后只允许当前 Windows 账号访问。";
                    ((TextBlock)Permissions.Content).Text="修复权限";
                    if(!repair)return;
                    if(confirmRepair==null||!Engine.CheckKeyFile(FilePath.Text,confirmRepair))
                        throw new OperationCanceledException("未修复私钥权限。");
                    FileUpdated=true;
                    ((TextBlock)Permissions.Content).Text="检查权限";
                }
                FileStatus.Foreground=B(Green);
                FileStatus.Text="私钥格式和文件权限检查通过。登录时将验证私钥是否匹配服务器。";
            }catch(OperationCanceledException){throw;}
             catch(Exception ex){FileStatus.Text=ex.Message;throw;}
        }
        internal void SelectFile(string path){
            Engine.Check(Regex.IsMatch(path??"",@"\A[A-Za-z]:\\")&&File.Exists(path),"请选择本机私钥文件。");
            Engine.Check(!path.EndsWith(".pub",StringComparison.OrdinalIgnoreCase),"这是公钥文件，请选择对应的私钥。");
            FileUpdated=true;
            if(FilePath.Text==path)RefreshFile();else FilePath.Text=path;
        }
        internal void Apply(Machine m){
            if(ByKey.IsChecked!=true){
                m.SshAuth=ByPassword.IsChecked==true?"password":"";
                m.KeyFile=m.ProtectedKey="";
                return;
            }
            // Keep an encrypted key from an earlier version until the user
            // successfully switches to a file or another sign-in method.
            if(saved!=""&&FilePath.Text==""){
                m.ProtectedKey=saved;
                m.KeyFile="";
            }else{
                CheckFile(true);
                m.ProtectedKey="";
                m.KeyFile=FilePath.Text;
            }
            m.SshAuth="key";
        }
    }
}
}
