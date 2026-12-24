using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace YunZhan {
public partial class Shell {
    // OpenSSH invokes the same executable as a short-lived askpass helper.
    // The random event lets the parent dismiss an outstanding window on timeout.
    internal static string HostFingerprint(string prompt){
        if(!prompt.StartsWith("The authenticity of host ",StringComparison.Ordinal)||
           !prompt.Contains("Are you sure you want to continue connecting"))return "";
        return Regex.Match(prompt,@"(?m)^[\w-]+ key fingerprint is (SHA256:[A-Za-z0-9+/]{43})\.?\r?$").Groups[1].Value;
    }
    // Only the active editor holds the input. Never mirror masked keystrokes
    // into a plain TextBox or leave plaintext in its undo history.
    internal sealed class SshSecret {
        internal readonly PasswordBox Hidden=new PasswordBox{MaxLength=512};
        internal readonly TextBox Visible=new TextBox{MaxLength=512,IsUndoEnabled=false,Visibility=Visibility.Collapsed};
        internal readonly Button Toggle=new Button{Width=94,Height=40,FontSize=14,Background=B("#EAF1FF"),
            Foreground=B(Blue),BorderThickness=new Thickness(0),Cursor=System.Windows.Input.Cursors.Hand};
        internal readonly CheckBox Remember=Option("本次运行期间不再重复输入",false);
        internal readonly TextBlock Status=T("",13,Muted);
        internal readonly FrameworkElement View;
        readonly Button accept;
        readonly string label;
        bool Revealed { get{return Visible.Visibility==Visibility.Visible;} }

        internal SshSecret(bool key,Button submit){
            accept=submit;label=key?"口令":"密码";
            var editors=new Grid();
            foreach(var field in new Control[]{Hidden,Visible}){
                field.FontSize=16;field.Height=40;field.Padding=M(9,0,9);
                field.VerticalContentAlignment=VerticalAlignment.Center;
                field.BorderBrush=B("#B2C6E7");field.AllowDrop=false;
                System.Windows.Automation.AutomationProperties.SetName(field,key?"SSH 私钥口令":"SSH 登录密码");
                editors.Children.Add(field);
            }
            View=V(Split(editors,Pad(Toggle,10)),Pad(Status,0,9),Pad(Remember,0,14));
            Hidden.PasswordChanged+=delegate{Refresh();};
            Visible.TextChanged+=delegate{Refresh();};
            Toggle.Click+=delegate{
                if(Revealed){
                    Mask();Hidden.Focus();
                    System.Windows.Documents.EditingCommands.MoveToDocumentEnd.Execute(null,Hidden);
                }else{
                    Visible.Text=Hidden.Password;
                    Hidden.Clear();
                    Hidden.Visibility=Visibility.Collapsed;Visible.Visibility=Visibility.Visible;
                    Visible.Focus();Visible.CaretIndex=Visible.Text.Length;
                    Refresh();
                }
            };
            Refresh();
        }
        void Refresh(){
            bool filled;
            if(Revealed)filled=Visible.Text.Length>0;
            else using(var secret=Hidden.SecurePassword)filled=secret.Length>0;
            accept.IsEnabled=filled;
            accept.Opacity=filled?1:0.48;
            Toggle.Content=(Revealed?"隐藏":"显示")+label;
            Status.Text=(filled?"已输入":"尚未输入")+"  ·  "+label+(Revealed?"可见":"已隐藏");
        }
        internal void Mask(){
            if(!Revealed)return;
            Hidden.Password=Visible.Text;
            Visible.Clear();Visible.Visibility=Visibility.Collapsed;Hidden.Visibility=Visibility.Visible;
            Refresh();
        }
        internal string Value(){return Revealed?Visible.Text:Hidden.Password;}
        internal void Clear(){Visible.Clear();Hidden.Clear();}
    }
    static int Answer(byte[] bytes){
        try{using(var stdout=Console.OpenStandardOutput()){stdout.Write(bytes,0,bytes.Length);stdout.Flush();}}
        finally{Array.Clear(bytes,0,bytes.Length);}
        return 0;
    }
    internal static int SshPrompt(string[] args,string channel){
        try{
            using(var stop=EventWaitHandle.OpenExisting(channel)){
                if(stop.WaitOne(0))return 1;
                var prompt=String.Join(" ",args).Trim();
                string fp=HostFingerprint(prompt);
                bool verify=fp!="",key=prompt.StartsWith("Enter passphrase",StringComparison.Ordinal);
                bool password=prompt.EndsWith("password:",StringComparison.OrdinalIgnoreCase);
                if(!verify&&!key&&!password){stop.Set();return 1;}
                if(verify&&Environment.GetEnvironmentVariable("YUNZHAN_SSH_SILENT")=="1")return 1;
                if(!verify){
                    bool silent;
                    var response=LoginMemory.Take(channel,key,out silent);
                    if(response!=null)return Answer(response);
                    if(silent)return 1;
                }
                var target=Environment.GetEnvironmentVariable("YUNZHAN_SSH_TARGET");
                var dialog=new Window{Title="云栈 · SSH 登录",Width=490,SizeToContent=SizeToContent.Height,
                    ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterScreen,
                    FontFamily=new System.Windows.Media.FontFamily("Microsoft YaHei UI"),Background=B(White)};
                string title=verify?"核对 SSH 主机指纹":key?"解锁 SSH 私钥":"输入 SSH 登录密码";
                var accept=new Button{Content=verify?"指纹一致，继续":"继续",IsDefault=!verify,Padding=M(18,8,18,8),
                    Foreground=B(White),Background=B(Blue),BorderThickness=new Thickness(0)};
                var cancel=new Button{Content="取消",IsCancel=true,Padding=M(18,8,18,8)};
                var input=verify?null:new SshSecret(key,accept);
                if(input!=null)dialog.Deactivated+=delegate{input.Mask();};
                accept.Click+=delegate{if(accept.IsEnabled)dialog.DialogResult=true;};
                var fingerprint=new TextBox{Text=fp,IsReadOnly=true,BorderThickness=new Thickness(0),FontSize=13,
                    FontFamily=new System.Windows.Media.FontFamily("Consolas"),Foreground=B(Ink)};
                dialog.Content=Pad(V(Heading(title,target),Pad(verify?(FrameworkElement)fingerprint:input.View,0,18),
                    Pad(T(verify?"请与服务商控制台提供的 SHA-256 指纹逐字核对。无法核实时请取消。":
                        key?"请输入这份私钥的解锁口令（passphrase）。退出云栈后清除。":
                        "请输入服务器账号的登录密码（password）。退出云栈后清除。",13,Muted),0,12),
                    Pad(H(cancel,Pad(accept,10)),0,22)),26,24,26,24);
                dialog.Loaded+=delegate{dialog.Activate();if(verify)cancel.Focus();else input.Hidden.Focus();};
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
                var limit=DateTime.UtcNow.AddSeconds(120);
                timer.Tick+=delegate{if(stop.WaitOne(0)||DateTime.UtcNow>=limit)dialog.Close();};
                timer.Start();
                byte[] bytes;
                try{
                    if(dialog.ShowDialog()!=true||stop.WaitOne(0)){stop.Set();return 1;}
                    bytes=Encoding.UTF8.GetBytes((verify?"yes":input.Value())+"\n");
                }finally{
                    timer.Stop();
                    if(input!=null)input.Clear();
                }
                if(input!=null&&input.Remember.IsChecked==true){
                    try{LoginMemory.Offer(channel,key,bytes);}
                    catch{Array.Clear(bytes,0,bytes.Length);throw;}
                }
                return Answer(bytes);
            }
        }catch{return 1;}
    }
}
}
