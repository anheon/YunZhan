using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Path=System.IO.Path;
namespace YunZhan {
public partial class Shell {

    public void Vault(){
        Page("数据中心","数据中心","档案仅存本机。SSH 私钥、远端文件和统计数据库不包含在档案备份中。");
        var password=new PasswordBox{Height=35,MaxLength=128,VerticalContentAlignment=VerticalAlignment.Center,Padding=M(8)};
        var confirm=new PasswordBox{Height=35,MaxLength=128,VerticalContentAlignment=VerticalAlignment.Center,Padding=M(8)};
        var pick=Choice(0,new[]{"全部服务器"}.Concat(nodes.Select(n=>n.Name)).ToArray());
        Func<List<Machine>> rows=()=>pick.SelectedIndex==0?nodes:new List<Machine>{nodes[pick.SelectedIndex-1]};
        Action<bool> save=async portable=>{
            try{
            Engine.Check(nodes.Count>0,"暂无服务器档案。");
            if(portable)Engine.Check(password.Password.Length>=12&&password.Password==confirm.Password,"请两次输入相同的迁移密码，至少 12 个字符。");
            var path=Filename("选择新的备份文件","YunZhan-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+(portable?".yzport":".yzbak"),
                portable?"跨设备备份|*.yzport":"本机备份|*.yzbak");
            if(path==null)return;
            if(portable){
                string pass=password.Password;var export=rows();Busy(true);
                await Task.Run(()=>Engine.Portable(path,export,pass));
            }else Engine.ExportBackup(path,rows());
            password.Clear();confirm.Clear();history.Log("","导出档案备份 · "+rows().Count+" 台");
            MessageBox.Show("已保存至\n"+path,"云栈");
            }catch(Exception ex){Error(ex);}finally{Busy(false);}
        };
        Action<bool> load=async portable=>{
            try{
            var d=new OpenFileDialog{Filter=portable?"跨设备备份|*.yzport":"本机备份|*.yzbak",RestoreDirectory=true};
            if(d.ShowDialog()!=true)return;
            var pass=password.Password;var file=d.FileName;Busy(true);
            var input=await Task.Run(()=>portable?Engine.ImportPortable(file,pass):Engine.Read(file));
            password.Clear();confirm.Clear();RestorePreview(input);
            }catch(Exception ex){Error(ex);}finally{Busy(false);}
        };
        Add(Card(V(Split(Heading("服务器档案","本机备份仅限同一电脑和 Windows 账号使用。"),pick),
            Pad(Actions(Btn("导出加密备份",()=>save(false)),Lite("恢复备份",()=>load(false)),
            Lite("自动快照",()=>{Directory.CreateDirectory(Engine.Snapshots);System.Diagnostics.Process.Start("explorer.exe","\""+Engine.Snapshots+"\"");})),0,12),
            Pad(T("修改前自动保存，保留最近 25 份快照。通过「恢复备份」选择快照。",12,Muted),0,6))));
        Add(Card(V(Heading("跨电脑迁移","恢复时仅需填写左侧密码。请另行转移 SSH 私钥，迁移后需重新选择密钥。"),
            Pad(Row(Labeled("迁移密码 · 至少 12 个字符",password),Labeled("再次输入 · 仅导出时需要",confirm)),0,13),
            Pad(Actions(Lite("导出迁移包",()=>save(true)),Lite("导入迁移包",()=>load(true))),0,10))),12);
        Add(Card(V(Heading("数据记录","监控数据与测速记录导出为 CSV，流量为采样期间观察值。"),
            Pad(Actions(Lite("导出 CSV",()=>{
                string path=Filename("导出监控与测速记录","YunZhan-stats.csv","表格数据|*.csv");
                if(path!=null)NewFile(path,history.Csv());
            }),Lite("组合导出配置",()=>Profiles(null)),Btn("清除历史",()=>{
                if(Ask("清除全部历史记录","将永久删除统计、测速、导出与操作记录，保留服务器档案和备份。")){history.Clear();Vault();}
            },White,Muted)),0,12))),12);
        foreach(var n in nodes)Add(Card(Split(T(n.Name,15,Ink,true),Lite("监控与记录",()=>Monitor(n))),White,12),10);
        Records(history,null);
    }
    void RestorePreview(List<Machine> incoming){
        Page("数据中心","确认恢复","只更新本地档案。恢复后请先检查连接，不会将服务器回滚到快照状态。");
        var picks=new Dictionary<Machine,CheckBox>();
        foreach(var item in incoming){
            var conflicts=nodes.Where(x=>x.Id==item.Id||x.Host==item.Host||String.Equals(x.Name,item.Name,StringComparison.OrdinalIgnoreCase)).ToList();
            bool update=conflicts.Count==1&&conflicts[0].Id==item.Id&&conflicts[0].Host==item.Host;
            var c=Option(item.Name+"   "+item.Host+"    /    "+(update?"覆盖同一档案":conflicts.Count==0?"新增":"名称、编号或地址冲突"),conflicts.Count==0);
            c.IsEnabled=update||conflicts.Count==0;picks[item]=c;
            Add(Card(V(c,Pad(T("包含节点   "+String.Join("  ",item.Instances().Where(n=>n.InUse).Select(n=>n.Label)),13,Muted),0,9))),9);
        }
        Add(Actions(Btn("恢复所选",()=>{
            var chosen=Chosen(picks);
            var keep=nodes.Where(n=>!chosen.Any(v=>v.Id==n.Id)).ToList();
            var next=Engine.Merge(keep,chosen);
            Engine.Check(next.Count==keep.Count+chosen.Count,"存在重复档案，请重新选择。");
            if(!Ask("确认本地恢复","恢复 "+chosen.Count+" 条，覆盖 "+(nodes.Count-keep.Count)+" 条。旧凭据可能已在服务端失效。"))return;
            Engine.Snapshot(nodes);Engine.Save(Engine.StorePath,next);nodes=next;
            history.Log("","恢复 "+chosen.Count+" 条档案");Servers();
        }),Lite("取消",Vault)),15);
    }
    internal void ApplyPreferences(Preferences updated){
        history.SavePreferences(updated);
        prefs=updated;
    }
    public void Settings(){
        Page("软件设置","软件设置","选项保存在当前 Windows 账号内");
        var theme=Choice(prefs.Theme,"跟随系统","浅色","深色");
        var auto=Option("自动监控已保存服务器 · 仅使用已核对的 SSH 主机和非交互登录",prefs.Auto);
        Add(Card(V(Split(T("窗口主题",16,Ink,true),theme),Pad(auto,0,18),
            Pad(T("监控页 5 秒刷新，其他页面每 30 秒轮询一台，最小化后每 5 分钟轮询一台。关闭软件即停止。",13,Muted),0,10))));
        var values=new[]{prefs.Raw,prefs.Minute,prefs.Hour,prefs.Tests,prefs.Logs}.Select(x=>Field(x.ToString(),4)).ToArray();
        string[] names={"高频","分钟","小时","测速","日志"};
        Add(Card(V(Heading("保留天数","保存时清理过期记录。每日趋势与累计流量保留至手动清除。"),
            Pad(Row(values.Select((x,i)=>(FrameworkElement)Labeled(names[i],x)).ToArray()),0,12))),14);
        Add(Actions(Btn("保存设置",()=>{
            var days=values.Select(v=>{int x;Engine.Check(int.TryParse(v.Text,out x)&&x>=1&&x<=3650,"保留天数范围为 1 至 3650。");return x;}).ToArray();
            if(days[0]<prefs.Raw||days[1]<prefs.Minute||days[2]<prefs.Hour||days[3]<prefs.Tests||days[4]<prefs.Logs)
               if(!Ask("缩短保留期","超期记录将立即清除，继续吗？"))return;
            var updated=new Preferences{Theme=theme.SelectedIndex,Auto=auto.IsChecked==true,Raw=days[0],Minute=days[1],Hour=days[2],Tests=days[3],Logs=days[4]};
            ApplyPreferences(updated);
            Theme(prefs.Theme);main.Background=B(Gray);
            nextPoll=pollClock.ElapsedMilliseconds+5000;banner="设置已保存";Settings();
        }),Lite("使用指南",Help)),10);
        Add(Card(V(Heading("内核与更新","云栈 2.0.5   ·   部署使用 sing-box 1.14.10，安装时校验发布包。不会自动升级已有节点。"),
            Pad(T(kernel==""?"测速时选择本机可信的 Mihomo 程序。本次会话内记住选择。":kernel,13,Muted),0,10),
            Pad(Actions(Lite("选择测速内核",()=>{if(SelectCore())Settings();}),Lite("查看发布版本",()=>System.Diagnostics.Process.Start("https://github.com/anheon/YunZhan/releases"))),0,8))),14);
    }

}
}
