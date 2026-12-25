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

    string kernel="";
    static List<Machine> Chosen(Dictionary<Machine,CheckBox> selection){
        var result=selection.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToList();
        Engine.Check(result.Count>0,"请先选择可用的节点。");return result;
    }
    Dictionary<Machine,CheckBox> NodeList(Machine root,Machine only,bool subscription=false){
        var available=new Dictionary<Machine,CheckBox>();
        var group=root==null?nodes:new List<Machine>{root};
        foreach(var m in group){
            var choices=new WrapPanel();
            foreach(var n in m.Clients()){
                var check=Option(n.Label+"   "+n.Net+" "+n.Port+(n.External==null?"":" · 导入"),only==null?(!subscription||m.Included(n)):n.Id==only.Id);
                choices.Children.Add(Pad(check,0,6,20,6));available.Add(n,check);
            }
            if(choices.Children.Count>0)Add(Card(V(T(m.Name,15,Ink,true),Pad(choices,0,7)),White,16),10);
        }
        if(available.Count==0)Add(Card(V(Heading("还没有可用节点","请核对已部署的节点，或对兼容的现有服务选择「完全监管」。"),
            Pad(Actions(Lite("我的服务器",Servers),Lite("使用说明",Help,"guide")),0,10))),14);
        return available;
    }
    static string Filename(string title,string name,string filter){
        var d=new SaveFileDialog{Title=title,FileName=name,Filter=filter,OverwritePrompt=true,RestoreDirectory=true};
        return d.ShowDialog()==true?d.FileName:null;
    }
    static void NewFile(string path,string data){
        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
        using(var writer=new StreamWriter(file,new UTF8Encoding(false)))writer.Write(data);
    }
    internal static void WriteProfiles(string[] paths,string[] payloads){
        Engine.Check(paths.Length==payloads.Length&&paths.Length>0,"导出内容不完整。");
        foreach(var path in paths)
            Engine.Check(!File.Exists(path)&&!Directory.Exists(path),"导出目标已存在，请更换文件名。\n"+path);
        // Reserve every destination exclusively before writing any credentials.
        var files=new FileStream[paths.Length];
        try{
            for(int i=0;i<paths.Length;i++)
                files[i]=new FileStream(paths[i],FileMode.CreateNew,FileAccess.Write,FileShare.None);
            var utf8=new UTF8Encoding(false,true);
            for(int i=0;i<files.Length;i++){
                var bytes=utf8.GetBytes(payloads[i]);
                files[i].Write(bytes,0,bytes.Length);
                files[i].Flush(true);
            }
            foreach(var file in files)file.Dispose();
        }catch(Exception error){
            var left=new List<string>();
            for(int i=0;i<files.Length;i++){
                if(files[i]==null)continue;
                try{files[i].Dispose();}catch(IOException){}
                try{File.Delete(paths[i]);}
                catch(Exception){left.Add(paths[i]);}
            }
            if(left.Count>0)throw new IOException("导出失败，以下文件可能含有明文凭据，请手动清理。\n"+String.Join("\n",left),error);
            throw;
        }
    }
    public void Profiles(Machine root,Machine only=null){
        Page("我的服务器",root==null?"组合导出":"订阅管理",root==null?"选择多个服务器的节点":root.Name+"   ·   选择要导出的节点，WireGuard 默认独立");
        var selected=NodeList(root,only,true);
        if(selected.Count==0){
            if(root!=null&&root.Feed!=null)Add(Lite("管理在线订阅",()=>Online(root)),10);
            return;
        }
        Func<Machine> draft=()=>root??new Machine();
        if(root!=null&&only==null)draft=PolicyPanel(root,selected);
        if(only!=null)Add(Lite("管理全部订阅节点",()=>Profiles(root)),10);
        var preview=T("",13,Muted);
        Action refresh=delegate{
            var lines=selected.Where(x=>x.Value.IsChecked==true).Select((x,i)=>
                "YZ-"+(i+1)+"-"+x.Key.Label+"     "+x.Key.Name+"    "+x.Key.Net+" "+x.Key.Port+(x.Key.External==null?"":"   已导入")+"    凭据 ••••••");
            preview.Text=String.Join("\n",lines);
        };
        foreach(var c in selected.Values){c.Checked+=delegate{refresh();};c.Unchecked+=delegate{refresh();};}
        refresh();
        Action<bool> save=split=>{
            var list=Chosen(selected);
            var policy=draft();
            var payloads=split?list.Select(n=>Engine.ClientProfile(new[]{n},policy,false)).ToArray():new[]{Engine.ClientProfile(list,policy,false)};
            string path=Filename("请选择新文件","YunZhan-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".yaml","Mihomo 配置|*.yaml");
            if(path==null)return;
            Engine.Check(Path.GetExtension(path).ToLowerInvariant()==".yaml","请使用 .yaml 扩展名。");
            var paths=split?list.Select((n,i)=>Path.Combine(Path.GetDirectoryName(path),
                Path.GetFileNameWithoutExtension(path)+"-"+(i+1)+"-"+n.Label+".yaml")).ToArray():new[]{path};
            WriteProfiles(paths,payloads);
            foreach(var n in list){
                history.Add("version",n.Owner,Stamp()+"    "+n.Name+" / "+n.Label+"    "+n.Net+" "+n.Port+"    "+(split?"独立":"组合")+"导出");
                history.Log(n.Owner,"导出 "+n.Label+" 配置");
            }
            MessageBox.Show("已保存 "+payloads.Length+" 份配置至\n"+Path.GetDirectoryName(path),"云栈");
        };
        var mobile=Btn("导出手机配置",()=>{
            string data=Engine.ClientProfile(Chosen(selected),draft(),true);
            string path=Filename("传到手机后，在 FlClash 添加本地文件","FlClash-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".yaml","Mihomo 配置|*.yaml");
            if(path==null)return;
            Engine.Check(Path.GetExtension(path).ToLowerInvariant()==".yaml","请使用 .yaml 扩展名。");
            WriteProfiles(new[]{path},new[]{data});
            MessageBox.Show("请安全传到手机，在 FlClash 添加本地文件并选择规则模式。含明文凭据，请勿分享。","云栈");
        });
        Add(Actions(Btn("导出电脑配置",()=>save(false)),mobile,Lite("分别导出",()=>save(true)),Lite("如何导入",()=>OpenGuide("导出配置"),"guide")),14);
        Add(Card(V(T("脱敏预览",16,Ink,true),Pad(preview,0,9))),14);
        Add(Tip("导出文件包含明文凭据，请妥善保管。已导入的节点建议先验证连接。"),12);
        if(root!=null&&only==null)Add(Split(Heading("HTTPS 在线订阅",root.Feed==null?"可选 · 需要域名和有效证书":"每台设备独立链接 · 使用已保存的选项"),Btn(root.Feed==null?"在线订阅":"设备管理",()=>Online(root))),10);
        Add(Actions(Lite("复制分享链接",()=>CopyLink(SingleClient(selected)))),8);
        Add(T("分享时只勾选一个节点。链接含凭据，不包含分流规则，请勿发给他人。WireGuard 和 Shadowsocks 请导出 YAML。",13,Muted),6);
        var versions=history.Recent<string>("version",root==null?null:root.Id,10);
        if(versions.Count>0)Add(Card(Heading("导出记录",String.Join("\n",versions))),12);
        Add(Lite("返回",()=>{if(root==null)Home();else Hub(root);}),12);
    }
    bool SelectCore(){
        var d=new OpenFileDialog{Title="选择可信的本地 Mihomo 程序",Filter="Mihomo|*mihomo*.exe",RestoreDirectory=true};
        if(d.ShowDialog()!=true)return false;
        kernel=d.FileName;return true;
    }
    public void Bench(Machine root,Machine only=null){
        Page("网络测速","网络测速","逐项测试当前电脑到节点的实际表现，不修改系统代理");
        var level=Choice(1,"快速 · 仅请求","标准 · 5 MB / 节点","深度 · 30 MB / 节点");
        var info=T("",13,Muted);
        Add(Split(Pad(info,0,0,10),level));
        var selection=NodeList(root,only);
        if(selection.Count==0)return;
        Action update=delegate{
            int count=selection.Values.Count(c=>c.IsChecked==true);
            info.Text="已选 "+count+" 项    ·    "+new[]{3,5,9}[level.SelectedIndex]+" 次请求 / 项    ·    下载样本共 "+count*new[]{0,5,30}[level.SelectedIndex]+" MB";
        };
        level.SelectionChanged+=delegate{update();};
        foreach(var c in selection.Values){c.Checked+=delegate{update();};c.Unchecked+=delegate{update();};}update();
        var db=history;
        var result=V();var old=V();
        Action log=delegate{
            old.Children.Clear();
            var records=db.RecentTests(selection.Keys.Select(k=>k.Id));
            foreach(var row in records)old.Children.Add(Pad(V(T(row.Title+"   ·   "+row.When,13,Ink,true),T(row.Summary(),12,Muted)),0,10));
        };
        log();
        Add(Actions(Btn("开始测速",()=>{
            var list=Chosen(selection);
            if(!File.Exists(kernel)&&!SelectCore())return;
            if(!Ask("确认测速","将执行以下内核读取临时配置并访问 Cloudflare。请确认来源可信。固定 IP 节点首次请求失败时，会用已信任的 SSH 密钥只读核对白名单。\n"+kernel+"\n\n"+info.Text))return;
            MeasureBatch(list,level.SelectedIndex,result,log);
        },Blue,White,40,"speed"),Lite("选择内核",()=>SelectCore()),
            Lite("导出配置",()=>Profiles(root,only)),root==null?null:Lite("返回管理",()=>Hub(root))),12);
        Add(result,8);Add(Card(V(T("历史记录",16,Ink,true),old)),12);
        Add(Tip("首次与后续请求分开记录。抖动为相邻后续请求的耗时差均值。成功率只计算出口核对请求。下载失败时保留核对结果，该项不参与本轮推荐。"),12);
    }
    internal async void MeasureBatch(List<Machine> list,int level,StackPanel result,Action refresh){
        if(busy)return;
        Busy(true);result.Children.Clear();
        var done=new List<Score>();
        try{
            foreach(var n in list){
                var status=T("启动临时内核…",13,Muted);
                result.Children.Add(Pad(Card(V(T(n.Name+"   /   "+n.Label,14,Ink,true),Pad(status,0,6)),White,14),0,8));
                Score score;
                try{
#if TEST
                    if(testGroup)score=TestScore(n,level);
                    else
#endif
                    score=await Task.Run(()=>Engine.Probe(n,kernel,msg=>Dispatcher.Invoke(()=>status.Text=msg),level));
                    status.Text=score.Summary();n.Speed=score.Rate();
                    if(!score.DownloadFailed)done.Add(score);
                }catch(Exception ex){
                    status.Text="未完成 · "+ex.Message;n.Speed="";
                    score=new Score{Node=n.Id,Title=n.Name+" / "+n.Label+"  未完成",Level=level,Failure=ex is SourceMismatch?"固定 IP 白名单与当前 SSH 来源不符":"本次测速未完成"};
                }
                var db=history;db.Add("test",n.Id,score);db.Log(n.Owner,n.Label+" 测速 "+(score.Success==0?"未完成":score.Summary()));
                Persist();
            }
            if(done.Count>1){
                var best=done.OrderByDescending(x=>x.Rank()).First();
                string text="综合建议    "+best.Title+"\n响应较快    "+done.OrderBy(x=>x.Repeat<0?x.Cold:x.Repeat).First().Title;
                if(level>0)text+="\n下载较快    "+done.OrderByDescending(x=>x.Speed).First().Title;
                result.Children.Add(Pad(Card(Heading("本轮结果",text+"\n仅比较成功的项目，优先考虑成功率，兼顾响应与下载。")),0,10));
            }
            refresh();
        }catch(Exception ex){Error(ex);}
        finally{Busy(false);}
    }

}
}
