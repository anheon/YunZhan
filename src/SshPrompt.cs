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
    internal static int SshPrompt(string[] args,string channel){
        try{
            using(var stop=EventWaitHandle.OpenExisting(channel)){
                if(stop.WaitOne(0))return 1;
                var prompt=String.Join(" ",args).Trim();
                string fp=HostFingerprint(prompt);
                bool verify=fp!="",key=prompt.StartsWith("Enter passphrase",StringComparison.Ordinal);
                bool password=prompt.EndsWith("password:",StringComparison.OrdinalIgnoreCase);
                if(!verify&&!key&&!password){stop.Set();return 1;}
                var target=Environment.GetEnvironmentVariable("YUNZHAN_SSH_TARGET");
                var dialog=new Window{Title="云栈 · SSH 登录",Width=490,SizeToContent=SizeToContent.Height,
                    ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterScreen,
                    FontFamily=new System.Windows.Media.FontFamily("Microsoft YaHei UI"),Background=B(White)};
                string title=verify?"核对 SSH 主机指纹":key?"解锁 SSH 私钥":"输入 SSH 登录密码";
                var field=new PasswordBox{FontSize=16,Padding=new Thickness(8),MaxLength=512};
                var accept=new Button{Content=verify?"指纹一致，继续":"继续",IsDefault=!verify,Padding=M(18,8,18,8),
                    Foreground=B(White),Background=B(Blue),BorderThickness=new Thickness(0)};
                var cancel=new Button{Content="取消",IsCancel=true,Padding=M(18,8,18,8)};
                accept.Click+=delegate{
                    using(var secret=field.SecurePassword)if(verify||secret.Length>0)dialog.DialogResult=true;
                };
                var fingerprint=new TextBox{Text=fp,IsReadOnly=true,BorderThickness=new Thickness(0),FontSize=13,
                    FontFamily=new System.Windows.Media.FontFamily("Consolas"),Foreground=B(Ink)};
                dialog.Content=Pad(V(Heading(title,target),Pad(verify?(FrameworkElement)fingerprint:field,0,18),
                    Pad(T(verify?"请与服务商控制台提供的 SHA-256 指纹逐字核对。无法核实时请取消。":
                        "本次输入只交给 Windows OpenSSH，不保存到档案。",13,Muted),0,12),
                    Pad(H(cancel,Pad(accept,10)),0,22)),26,24,26,24);
                dialog.Loaded+=delegate{dialog.Activate();if(verify)cancel.Focus();else field.Focus();};
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
                var limit=DateTime.UtcNow.AddSeconds(120);
                timer.Tick+=delegate{if(stop.WaitOne(0)||DateTime.UtcNow>=limit)dialog.Close();};
                timer.Start();
                bool ok;
                try{ok=dialog.ShowDialog()==true;}finally{timer.Stop();}
                if(!ok||stop.WaitOne(0)){stop.Set();return 1;}
                byte[] bytes=Encoding.UTF8.GetBytes((verify?"yes":field.Password)+"\n");
                field.Clear();
                try{using(var stdout=Console.OpenStandardOutput()){stdout.Write(bytes,0,bytes.Length);stdout.Flush();}}
                finally{Array.Clear(bytes,0,bytes.Length);}
                return 0;
            }
        }catch{return 1;}
    }
}
}
