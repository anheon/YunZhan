using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QRCoder;

namespace YunZhan {
public partial class Shell {
    static Machine SingleClient(Dictionary<Machine,CheckBox> selection){
        var list=Chosen(selection);
        Engine.Check(list.Count==1,"请只勾选一个需要分享的节点。");
        return list[0];
    }
    internal static BitmapSource CodeImage(string link){
        var bytes=Encoding.UTF8.GetBytes(link);
        try{
            Engine.Check(bytes.Length<=1800,"分享内容过长，请改用 YAML 文件。");
            using(var qr=QRCodeGenerator.GenerateQrCode(bytes,QRCodeGenerator.ECCLevel.M)){
                int size=qr.ModuleMatrix.Count;
                int scale=Math.Max(2,420/size),width=size*scale;
                var pixels=new byte[width*width];
                for(int y=0;y<width;y++)for(int x=0;x<width;x++)
                    pixels[y*width+x]=qr.ModuleMatrix[y/scale][x/scale]?(byte)0:(byte)255;
                var image=BitmapSource.Create(width,width,96,96,PixelFormats.Gray8,null,pixels,width);
                image.Freeze();return image;
            }
        }finally{Array.Clear(bytes,0,bytes.Length);}
    }
    void ShowCode(Machine node){
        var bitmap=CodeImage(ClientNode.Link(node));
        var image=new Image{Source=bitmap,Stretch=Stretch.Uniform,SnapsToDevicePixels=true};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.NearestNeighbor);
        var w=new Window{Owner=this,Title="云栈 · 扫码导入",Background=B(White),FontFamily=FontFamily,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=Math.Min(490,SystemParameters.WorkArea.Width-30),
            Height=Math.Min(630,SystemParameters.WorkArea.Height-30),MinHeight=360,MinWidth=320,ShowInTaskbar=false};
        var body=new DockPanel{Margin=M(23,18,23,18)};
        var title=Pad(Heading(node.Name+"   /   "+node.Label+"  "+node.Port,"在 FlClash 添加配置时选择扫码。只在自己的设备上使用。"),0,0,0,12);
        DockPanel.SetDock(title,Dock.Top);body.Children.Add(title);
        var bottom=Pad(Split(T("含连接凭据。离开窗口或 60 秒后自动关闭。",13,Muted),Lite("关闭",()=>w.Close())),0,12);
        DockPanel.SetDock(bottom,Dock.Bottom);body.Children.Add(bottom);
        body.Children.Add(image);w.Content=body;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(60)};
        timer.Tick+=delegate{timer.Stop();if(w.IsVisible)w.Close();};
        w.Deactivated+=delegate{if(w.IsVisible)w.Dispatcher.BeginInvoke(new Action(()=>{if(w.IsVisible)w.Close();}));};
        w.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){if(e.Key==System.Windows.Input.Key.Escape)w.Close();};
        timer.Start();
        try{w.ShowDialog();}finally{timer.Stop();image.Source=null;}
    }
    void CopyLink(Machine n){
        var uri=ClientNode.Link(n);
        if(!Ask("复制 "+n.Label+" 分享链接","链接包含完整节点凭据，剪贴板历史或同步可能保留副本。仅粘贴到可信客户端。确认复制？"))return;
        Clipboard.SetText(uri);
        subtitle.Text="已复制分享链接。使用后请清除剪贴板及其历史。";
    }
    FrameworkElement ImportActions(Machine m,bool standalone){
        bool any=m.Imports.Count>0;
        return Actions(Lite(any?"导入与管理已有节点（"+m.Imports.Count+"）":"导入已有节点",()=>ImportPage(m),"down"),
            m.Clients().Any()?Btn("更新整机订阅",()=>SyncServer(m)):null,
            standalone&&any?Lite("导出配置",()=>Profiles(m),"down"):null,
            standalone&&any?Lite("网络测速",()=>Bench(m),"speed"):null);
    }
    static readonly string[] importKeys={"","hy2-yaml","hy2-yml","hy2-json","sing","jp","yz-hy2","yz-anytls","yz-vless"};
    static readonly string[] importSources={"粘贴客户端分享链接","Hysteria 2  ·  /etc/hysteria/config.yaml","Hysteria 2  ·  /etc/hysteria/config.yml",
        "Hysteria 2  ·  /etc/hysteria/config.json","sing-box  ·  /etc/sing-box/config.json","jp-hy2  ·  /opt/jp-hy2/config.json",
        "云栈 HY2  ·  /opt/yunzhan-hy2/config.json","云栈 AnyTLS  ·  /opt/yunzhan-anytls/config.json","云栈 VLESS  ·  /opt/yunzhan-vless/config.json"};
    internal void ImportPage(Machine m,string prefer=null){
        Page("我的服务器","导入已有节点","只保存客户端连接信息。不会接管、停止或重装服务。");
        Add(Actions(Lite("返回管理",()=>Hub(m)),Lite("使用说明",()=>OpenGuide("导入已有节点"),"guide")));
        ServiceList list;
        string found=listings.TryGetValue(m.Id,out list)?String.Join("、",list.Rows.Where(x=>x.Service&&
            System.Text.RegularExpressions.Regex.IsMatch(x.Name,"hy2|hysteria|anytls|vless|sing-box|xray",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Take(6).Select(x=>x.Label)):"";
        Add(Card(Heading(m.Name,found==""?"可在「查看服务」中核对服务名称。也可直接使用分享链接。":"最近检测到  "+found+"。请核对所选配置。")),10);
        var source=Choice(0,importSources);source.HorizontalAlignment=HorizontalAlignment.Stretch;
        var link=new PasswordBox{Height=38,MaxLength=4096,Padding=M(9,6,9,4)};
        var paste=Labeled("分享链接 · HY2、AnyTLS 或 VLESS Reality，地址需与服务器档案一致",link);
        var protocol=Choice(0,"HY2","AnyTLS","VLESS Reality");
        var account=Field("",80);var sni=Field("",253);
        var remote=V(Row(Labeled("协议",protocol),Labeled("用户名称（多用户时填写）",account)),
            Pad(Labeled("TLS 服务器名称（SNI）· 公共证书请填真实域名",sni),0,12),
            Pad(T("通过 SSH 只读导入你有权管理的单个节点。配置缺失或认证方式不支持时，请使用分享链接。",13,Muted),0,8));
        remote.Visibility=Visibility.Collapsed;
        var message=T("",13,Muted);var preview=V();
        Action reset=delegate{preview.Children.Clear();message.Text="";};
        link.PasswordChanged+=delegate{reset();};sni.TextChanged+=delegate{reset();};account.TextChanged+=delegate{reset();};
        protocol.SelectionChanged+=delegate{reset();};
        source.SelectionChanged+=delegate{
            int i=source.SelectedIndex;reset();link.Clear();
            paste.Visibility=i==0?Visibility.Visible:Visibility.Collapsed;remote.Visibility=i==0?Visibility.Collapsed:Visibility.Visible;
            protocol.IsEnabled=i==4||i==5;protocol.SelectedIndex=i==7?1:i==8?2:0;
        };
        if(prefer!=null&&Array.IndexOf(importKeys,prefer)>0)source.SelectedIndex=Array.IndexOf(importKeys,prefer);
        else if(found.IndexOf("jp-hy2",StringComparison.OrdinalIgnoreCase)>=0&&!m.Imports.Any(n=>n.Kind=="hy2"))source.SelectedIndex=5;
        else if(found.IndexOf("yunzhan-hy2",StringComparison.OrdinalIgnoreCase)>=0)source.SelectedIndex=6;
        else if(found.IndexOf("yunzhan-anytls",StringComparison.OrdinalIgnoreCase)>=0)source.SelectedIndex=7;
        else if(found.IndexOf("yunzhan-vless",StringComparison.OrdinalIgnoreCase)>=0)source.SelectedIndex=8;
        else if(found.IndexOf("hysteria",StringComparison.OrdinalIgnoreCase)>=0)source.SelectedIndex=1;
        else if(found.IndexOf("jp-hy2",StringComparison.OrdinalIgnoreCase)>=0)source.SelectedIndex=5;
        else if(found.IndexOf("sing-box",StringComparison.OrdinalIgnoreCase)>=0)source.SelectedIndex=4;
        var read=Btn("读取并预览",async ()=>{
            if(busy||polling){message.Text="正在采集，请稍后再试。";return;}
            reset();int index=source.SelectedIndex;
            try{
                ClientNode node;
                if(index==0){try{node=ClientNode.ParseLink(link.Password,m.Host);}finally{link.Clear();}}
                else{
                    if(!Ask("确认只读导入",m.Name+"  ·  "+protocol.Text+"\n"+importSources[index]+"\n\n仅在你有权管理的服务器上继续。将通过 SSH 读取所选节点连接信息及公开证书指纹。预览后由你决定是否保存。"))return;
                    var copy=m.Copy();copy.ParentKey=m.InlineKey;copy.Kind=new[]{"hy2","anytls","vless"}[protocol.SelectedIndex];copy.Owner=m.Id;
                    copy.ImportSource=importKeys[index];copy.ImportAccount=account.Text.Trim();
                    string encoded=null;
                    Busy(true);
                    try{
                        var cancel=ReadProgress("正在读取所选节点…");
                        await Task.Run(()=>{using(var batch=new Engine.Batch())batch.Run(copy,"import-node",x=>encoded=x,null,cancel:cancel);});
                        cancel.ThrowIfCancellationRequested();
                    }finally{EndRead();Busy(false);}
                    node=Engine.DecodeNode(encoded,copy.Kind,sni.Text);
                }
                Engine.Check(!m.Instances(false).Any(n=>n.Kind==node.Kind&&n.InUse),"该协议已有云栈档案，请在协议管理中核对后导出。");
                Engine.Check(!m.Imports.Any(x=>x.Kind==node.Kind&&x.Port==node.Port),"此节点已导入。更新前请先移除本地记录。");
                PreviewClient(m,node,preview);
            }catch(OperationCanceledException){message.Text="已取消，未保存。";}
            catch(InvalidOperationException e){message.Text=e.Message;}
            catch(Exception){message.Text="读取失败，请核对配置来源、分享链接及 SSH 连接。";}
        });
        Add(Card(V(Labeled("导入来源",source),Pad(paste,0,12),Pad(remote,0,12),Pad(Actions(read),0,14),message)),12);
        Add(preview,10);
        foreach(var item in m.Imports){
            var client=item.AsClient(m);
            Add(Card(Split(Heading(client.Label+"   /   "+client.Port,"仅用于连接 · 不管理远端服务"),
                Actions(Lite("导出",()=>Profiles(m,client)),Lite("扫码",()=>ShowCode(client)),Lite("移除",()=>{
                    if(!Ask("移除导入记录","仅移除本地 "+client.Label+" "+client.Port+"，远端服务和已有备份不受影响。"))return;
                    var old=m.Imports;m.Imports=old.Where(x=>x!=item).ToList();
                    try{Persist();}catch{m.Imports=old;throw;}ImportPage(m);
                }))),White,14),10);
        }
    }
    void PreviewClient(Machine m,ClientNode node,StackPanel panel){
        var client=node.AsClient(m);
        var status=T("尚未验证连接。可用本机 Mihomo 验证，也可先保存后测速。",13,Muted);
        var verify=Lite("验证连接",async ()=>{
            if(busy||polling)return;
            if(!File.Exists(kernel)&&!SelectCore())return;
            if(!Ask("验证节点连接","将使用所选 Mihomo 临时配置访问 Cloudflare，核对出口地址。请确认内核可信。\n"+kernel))return;
            Busy(true);
            try{
                status.Text="正在验证…";
                var score=await Task.Run(()=>Engine.Probe(client,kernel,msg=>{},0));
                status.Text="已验证出口 · "+score.Summary();
            }catch(Exception){status.Text="未通过出口验证，请核对节点参数、访问范围及本机网络。";}
            finally{Busy(false);}
        });
        var save=Btn("加密保存",()=>{
            Engine.Check(nodes.Contains(m),"服务器档案已变更，请重新选择。");
            var old=m.Imports;m.Imports=new List<ClientNode>(old){node};
            try{Persist();}catch{m.Imports=old;throw;}
            banner="已导入 "+client.Label+"，仅保存本地连接信息。";Hub(m);
        });
        var trust=node.Kind=="vless"?"使用 Reality 公钥":node.Pin==""?"连接时校验域名及证书":"已绑定证书指纹";
        panel.Children.Add(Card(V(Heading(client.Label+"   /   "+client.Net+" "+client.Port,
            "SNI  "+node.Sni+"    ·    "+trust+"    ·    凭据已隐藏"),Pad(status,0,10),
            Pad(Actions(verify,save,Lite("取消",()=>panel.Children.Clear())),0,10))));
    }
}
}
