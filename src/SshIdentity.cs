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
using System.Windows.Input;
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
        Check(!String.IsNullOrWhiteSpace(text),"请输入完整的 SSH 私钥。");
        Check(text.Length<=MaxKeyLength,"私钥不能超过 64 KB。");
        string value=text.Trim().TrimStart('\uFEFF').Replace("\r\n","\n").Replace('\r','\n');
        var lines=value.Split('\n');
        var header=Regex.Match(lines[0],@"\A-----BEGIN ((?:(?:OPENSSH|RSA|EC|DSA|ENCRYPTED) )?PRIVATE KEY)-----\z");
        Check(header.Success&&lines.Length>=3&&lines.Last()=="-----END "+header.Groups[1].Value+"-----",
            "请粘贴完整的 OpenSSH 或 PEM 私钥，包含 BEGIN 和 END 两行。不能使用公钥、登录密码或文件路径。");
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
        catch(FormatException){throw new InvalidDataException("私钥正文不完整，请重新复制。");}
        try{
            // Traditional encrypted PEM wraps ciphertext rather than a DER sequence.
            Check(decoded.Length>32&&(header.Groups[1].Value=="OPENSSH PRIVATE KEY"?
                Encoding.ASCII.GetString(decoded,0,15)=="openssh-key-v1\0":start==4||decoded[0]==0x30),
                "私钥格式与头部不匹配，请重新复制。");
        }finally{Array.Clear(decoded,0,decoded.Length);}
        return value+"\n";
    }
    internal static string ProtectKey(string text){
        var bytes=Encoding.ASCII.GetBytes(NormalizeKey(text));
        try{return Convert.ToBase64String(ProtectedData.Protect(bytes,KeyContext,DataProtectionScope.CurrentUser));}
        finally{Array.Clear(bytes,0,bytes.Length);}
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
            catch(CryptographicException){throw new InvalidDataException("无法解密本机 SSH 私钥，请编辑档案并重新输入。");}
            catch(FormatException){throw new InvalidDataException("本机 SSH 私钥记录损坏，请重新输入。");}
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
        internal readonly RadioButton FromFile,Manual,ByKey,ByPassword,Legacy;
        internal readonly TextBlock FileStatus;
        internal readonly Button Permissions;
        internal bool FileUpdated {get;private set;}
        readonly Func<string,bool> confirmRepair;
        internal readonly TextBox FilePath,Plain;
        internal readonly PasswordBox Masked;
        internal readonly TextBlock Status;
        internal readonly Button Toggle;
        internal readonly FrameworkElement View;
        readonly string saved;
        bool Revealed {get{return Plain.Visibility==Visibility.Visible;}}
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
            FromFile=Mode("私钥文件");Manual=Mode("手动输入");
            var header=H(T("SSH 私钥 *",14,Ink,true),Pad(FromFile,24),Pad(Manual,24));
            FilePath=Field(machine.KeyFile,1024);FilePath.IsReadOnly=true;
            var browse=Lite("选择文件",()=>{
                var d=new OpenFileDialog{Title="选择 OpenSSH 私钥（不要选 .pub）",Filter="密钥文件|*.*",RestoreDirectory=true};
                if(d.ShowDialog()==true)SelectFile(new[]{d.FileName});
            });
            FilePath.AllowDrop=true;
            FilePath.PreviewDragOver+=delegate(object sender,DragEventArgs e){
                e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
                e.Handled=true;
            };
            FilePath.PreviewDrop+=delegate(object sender,DragEventArgs e){
                e.Handled=true;e.Effects=DragDropEffects.None;
                try{
                    SelectFile(e.Data.GetData(DataFormats.FileDrop) as string[]);
                    e.Effects=DragDropEffects.Copy;
                }catch(Exception ex){Error(ex);}
            };
            FileStatus=T("",12,Muted);
            Permissions=Lite("检查权限",()=>{try{CheckFile(true);}catch(OperationCanceledException){}});
            FilePath.TextChanged+=delegate{RefreshFile();};
            RefreshFile();
            var fileBox=V(Split(Pad(FilePath,0,0,10),H(browse,Pad(Permissions,8),Btn("清空",()=>FilePath.Clear(),White,Muted))),
                Pad(FileStatus,0,6));
            Masked=new PasswordBox{Height=40,MaxLength=Engine.MaxKeyLength,Padding=M(12,0,8),FontSize=14,
                VerticalContentAlignment=VerticalAlignment.Center,BorderBrush=B("#D7E1F1"),Background=B("#F8FAFE"),Foreground=B(Ink),AllowDrop=false};
            Plain=Field("",Engine.MaxKeyLength);Plain.IsUndoEnabled=false;Plain.AcceptsReturn=true;
            Plain.VerticalContentAlignment=VerticalAlignment.Top;Plain.Height=112;Plain.Padding=M(9,6,9,6);
            Plain.FontFamily=new System.Windows.Media.FontFamily("Consolas");Plain.FontSize=13;
            Plain.VerticalScrollBarVisibility=Plain.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
            Plain.Visibility=Visibility.Collapsed;Plain.AllowDrop=false;
            System.Windows.Automation.AutomationProperties.SetName(Masked,"SSH 私钥文本（隐藏）");
            System.Windows.Automation.AutomationProperties.SetName(Plain,"SSH 私钥文本");
            // The standard password paste command can truncate at the first newline.
            DataObject.AddPastingHandler(Masked,delegate(object sender,DataObjectPastingEventArgs e){
                e.CancelCommand();
                try{Paste(e.DataObject.GetData(DataFormats.UnicodeText) as string);}catch(Exception ex){Error(ex);}
            });
            Masked.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key!=Key.Enter)return;
                e.Handled=true;
                using(var pass=Masked.SecurePassword)if(pass.Length<Engine.MaxKeyLength)Masked.Password+="\n";
                System.Windows.Documents.EditingCommands.MoveToDocumentEnd.Execute(null,Masked);
            };
            Toggle=Lite("显示私钥",()=>{if(Revealed){Mask();Masked.Focus();}else ShowText();});
            var paste=Lite("粘贴私钥",()=>Paste(Clipboard.GetText()));
            var clear=Btn(saved!=""?"撤销输入":"清空",Clear,White,Muted);
            var inputs=Split(Pad(V(Masked,Plain),0,0,10),H(paste,Pad(Toggle,8),clear));
            Status=T("",12,Muted);
            var manualBox=V(inputs,Pad(Status,0,6));
            var keyBox=V(header,Pad(fileBox,0,9),Pad(manualBox,0,9));
            View=V(modes,Pad(keyBox,0,16),Pad(hint,0,9));
            Action refresh=delegate{
                bool manual=Manual.IsChecked==true;
                bool key=ByKey.IsChecked==true;
                if(!key||!manual)Mask();
                keyBox.Visibility=key?Visibility.Visible:Visibility.Collapsed;
                hint.Visibility=key?Visibility.Collapsed:Visibility.Visible;
                hint.Text=ByPassword.IsChecked==true?"连接时输入 SSH 登录密码，云栈不保存密码。仅支持手动刷新监控。":
                    "旧档案继续使用系统默认密钥或密码。选择其他方式并保存后将停用此选项。";
                fileBox.Visibility=manual?Visibility.Collapsed:Visibility.Visible;
                manualBox.Visibility=manual?Visibility.Visible:Visibility.Collapsed;
                Refresh();
            };
            ByKey.Checked+=delegate{refresh();};ByPassword.Checked+=delegate{refresh();};Legacy.Checked+=delegate{refresh();};
            if(legacy)Legacy.IsChecked=true;
            else if(machine.LoginMode=="password")ByPassword.IsChecked=true;
            else ByKey.IsChecked=true;
            Manual.Checked+=delegate{refresh();};FromFile.Checked+=delegate{refresh();};
            Masked.PasswordChanged+=delegate{Refresh();};Plain.TextChanged+=delegate{Refresh();};
            if(saved!="")Manual.IsChecked=true;else FromFile.IsChecked=true;
        }
        void RefreshFile(){
            Permissions.IsEnabled=FilePath.Text!="";
            if(Permissions.IsEnabled){
                try{CheckFile(false);}catch(Exception){ /* Inline feedback is set by CheckFile. */ }
            }else{
                FileStatus.Foreground=B(Muted);
                FileStatus.Text="请选择或拖入一个 OpenSSH 或 PEM 私钥文件。云栈仅记录文件路径。";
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
        internal void SelectFile(string[] paths){
            Engine.Check(paths!=null&&paths.Length==1&&Regex.IsMatch(paths[0]??"",@"\A[A-Za-z]:\\")&&File.Exists(paths[0]),
                "请选择或拖入一个本机私钥文件。");
            Engine.Check(!paths[0].EndsWith(".pub",StringComparison.OrdinalIgnoreCase),"这是公钥文件，请选择对应的私钥。");
            FileUpdated=true;
            if(FilePath.Text==paths[0])RefreshFile();else FilePath.Text=paths[0];
        }
        bool Filled(){
            if(Revealed)return Plain.Text.Length>0;
            using(var value=Masked.SecurePassword)return value.Length>0;
        }
        void Refresh(){
            ((TextBlock)Toggle.Content).Text=Revealed?"隐藏私钥":"显示私钥";
            Status.Text=Filled()?(Revealed?"已输入 · 当前可见":"已输入 · 已隐藏")+"，仅在本机加密保存，不随备份导出。":
                saved!=""?"已保存私钥，留空沿用。更换私钥或改用账号密码登录后，原私钥将从档案移除。":
                "请粘贴含 BEGIN 和 END 的完整私钥，或点「显示私钥」逐行输入。支持 OpenSSH 和 PEM。";
        }
        internal void Paste(string text){
            Engine.Check(!String.IsNullOrWhiteSpace(text),"没有可粘贴的私钥文本。");
            Engine.Check(text.Length<=Engine.MaxKeyLength,"私钥不能超过 64 KB。");
            if(Revealed)Plain.Text=text;else Masked.Password=text;
        }
        void ShowText(){
            Plain.Text=Masked.Password;Masked.Clear();
            Masked.Visibility=Visibility.Collapsed;Plain.Visibility=Visibility.Visible;
            Plain.Focus();Plain.CaretIndex=Plain.Text.Length;Refresh();
        }
        internal void Mask(){
            if(!Revealed)return;
            Masked.Password=Plain.Text;Plain.Clear();
            Plain.Visibility=Visibility.Collapsed;Masked.Visibility=Visibility.Visible;
            Refresh();
        }
        internal void Clear(){Plain.Clear();Masked.Clear();Mask();}
        internal void Apply(Machine m){
            Mask();
            if(ByKey.IsChecked!=true){
                m.SshAuth=ByPassword.IsChecked==true?"password":"";
                m.KeyFile=m.ProtectedKey="";
                return;
            }
            if(Manual.IsChecked==true){
                Engine.Check(Filled()||saved!="","密钥登录必须输入 SSH 私钥，或切换到「私钥文件」选择文件。");
                m.ProtectedKey=Filled()?Engine.ProtectKey(Masked.Password):saved;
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
