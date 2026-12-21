using System;
using System.Text;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using Microsoft.Win32;
using Path=System.IO.Path;
using Brush=System.Windows.Media.Brush;
namespace YunZhan {
public class Shell:Window {
 const string Ink="#182944",Blue="#2463ED",Muted="#62748E",Gray="#F3F6FC",Line="#E1E8F2",White="#FFFFFF",Green="#008464",Navy="#111F3A";
 static Brush B(string s){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));}
 static Thickness M(double l,double t=0,double r=0,double b=0){return new Thickness(l,t,r,b);}
 static TextBlock T(string text,double size=14,string color=Ink,bool bold=false){
    return new TextBlock{Text=text,FontSize=size,Foreground=B(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
 }
 static StackPanel V(params UIElement[] xs){var v=new StackPanel();foreach(var x in xs)if(x!=null)v.Children.Add(x);return v;}
 static StackPanel H(params UIElement[] xs){var v=V(xs);v.Orientation=Orientation.Horizontal;v.VerticalAlignment=VerticalAlignment.Center;return v;}
 static TView Pad<TView>(TView v,double l=0,double t=0,double r=0,double b=0) where TView:FrameworkElement {v.Margin=M(l,t,r,b);return v;}
 static DockPanel Split(UIElement a,UIElement b){
   var d=new DockPanel{LastChildFill=true};DockPanel.SetDock(b,Dock.Right);d.Children.Add(b);d.Children.Add(a);return d;}
 static Border Card(UIElement content,string fill=White,double pad=20,double rad=14,bool outline=true){
   return new Border{Child=content,CornerRadius=new CornerRadius(rad),Background=B(fill),Padding=new Thickness(pad),BorderThickness=new Thickness(outline?1:0),BorderBrush=B(Line)};
 }
 static Grid Cols(double[] ratios,params UIElement[] items){
    var g=new Grid();for(int i=0;i<items.Length;i++){g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(ratios[i],GridUnitType.Star)});Grid.SetColumn(items[i],i);g.Children.Add(items[i]);}return g;}
 static readonly Dictionary<string,string> Paths=new Dictionary<string,string>{
 {"home","M3,3 H10 V10 H3Z M14,3 H21 V10 H14Z M3,14 H10 V21 H3Z M14,14 H21 V21 H14Z"},
 {"server","M3,4 H21 V10 H3 Z M3,14 H21 V20 H3 Z M6,7 H7 M6,17 H7 M15,7 H18 M15,17 H18"},
 {"speed","M3,19 A10,10 0 1 1 21,19 H3 M12,14 L17,8 M7,10 L6,9 M12,7 V6 M5,15 H6 M18,15 H19"},
 {"backup","M6,17 H5 A4,4 0 0 1 5,9 A7,7 0 0 1 19,9 A4.1,4.1 0 0 1 18,17 M12,21 V11 M8,15 L12,11 L16,15"},
 {"guide","M3,4 Q8,2 12,6 Q16,2 21,4 V20 Q16,18 12,21 Q8,18 3,20Z M12,6 V21"},
 {"shield","M12,2 L21,6 V11 Q20,18 12,22 Q4,18 3,11 V6Z M8,11 L11,14 L16,9"},
 {"plus","M4,12 H20 M12,4 V20"},
 {"arrow","M4,12 H20 M14,6 L20,12 L14,18"},
 {"back","M20,12 H4 M10,6 L4,12 L10,18"},
 {"down","M12,3 V16 M6,10 L12,16 L18,10 M3,16 V21 H21 V16"},
 {"check","M4,12 L10,18 L20,6"},
 {"pulse","M2,12 H7 L10,4 L14,20 L17,12 H22"},
 {"play","M6,3 L21,12 L6,21Z"},
 {"key","M13,14 A6,6 0 1 0 10,11 L3,18 V21 H7 V18 H10 L13,14 M16,7 L17,8"},
 {"file","M5,2 H14 L20,8 V22 H5 Z M14,2 V8 H20 M9,13 H16 M9,17 H14"},
 {"pin","M12,22 Q4,14 4,10 A8,8 0 1 1 20,10 Q20,14 12,22 M9,10 A3,3 0 1 1 15,10 A3,3 0 1 1 9,10"},
 {"box","M12,2 L22,7 L12,12 L2,7 Z M2,7 V17 L12,22 L22,17 V7 M12,12 V22"},
 {"ring","M12,2 A10,10 0 1 1 11.99,2 M12,11 V17 M12,7 V7.5"}
 };
 static FrameworkElement Glyph(string key,string color,double size=18){
    var g=new Grid{Width=24,Height=24};g.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse(Paths[key]),Stroke=B(color),StrokeThickness=1.8,StrokeLineJoin=PenLineJoin.Round,StrokeEndLineCap=PenLineCap.Round,StrokeStartLineCap=PenLineCap.Round});
    return new Viewbox{Child=g,Width=size,Height=size};
 }
 static Border Tile(string key,string color=Blue,string bg="#EAF1FF",int size=42){
   var b=Card(Glyph(key,color,size*.53),bg,0,11,false);b.Height=b.Width=size;b.VerticalAlignment=VerticalAlignment.Center;b.HorizontalAlignment=HorizontalAlignment.Left;return b;}
 static Border Chip(string s,bool ok=false){
    var a=Card(T(s,12,ok?Green:Blue,true),ok?"#E2F8F0":"#EAF1FF",0,7,false);a.Padding=M(10,5,10,5);a.HorizontalAlignment=HorizontalAlignment.Left;a.VerticalAlignment=VerticalAlignment.Center;return a;}
 static ControlTemplate template;
 static Button Btn(object label,Action action,string fill=Blue,string fg=White,int h=40,string glyph=null){
    object content=label;
    if(label is string){var t=T((string)label,14,fg,true);content=glyph==null?(object)t:H(Glyph(glyph,fg,17),Pad(t,7));}
    var button=new Button{Content=content,Template=template,Foreground=B(fg),Background=B(fill),Padding=M(16,0,16,0),Height=h,Cursor=Cursors.Hand,VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};
    button.Click+=delegate{try{action();}catch(Exception ex){Error(ex);}};return button;
 }
 static Button Lite(string text,Action act,string i=null){return Btn(text,act,"#EAF1FF",Blue,40,i);}
 static void Error(Exception ex){MessageBox.Show(ex.Message,"云栈 · 操作未完成",MessageBoxButton.OK,MessageBoxImage.Warning);}
 bool Ask(string title,string text){return MessageBox.Show(this,text,title,MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)==MessageBoxResult.OK;}
 static FrameworkElement Heading(string s,string desc){return V(T(s,19,Ink,true),Pad(T(desc,13,Muted),0,6));}
 static UIElement Tip(string s){return Pad(Card(Cols(new[]{1.0,22},Glyph("ring",Blue),T(s,13,"#37598E")),"#EDF4FF",15,10,false),0,16);}
 static UIElement Item(string num,string title,string sub){var n=Card(T(num,13,Blue,true),"#EAF2FF",8,8,false);n.VerticalAlignment=VerticalAlignment.Top;return Pad(Cols(new[]{1.0,16},n,Pad(V(T(title,15,Ink,true),Pad(T(sub,13,Muted),0,5)),12)),0,15);}
 Grid frame=new Grid();
 StackPanel panel,nav;
 TextBlock subtitle;
 Border main;
 List<Machine> nodes;
 readonly Machine example=Machine.Example();
 bool busy;
 string active="工作台";
 string banner="";
 List<Machine> LoadNodes(){
    if(!File.Exists(Engine.StorePath))return new List<Machine>();
    try{return Engine.Read(Engine.StorePath);}
    catch(Exception ex){
       if(MessageBox.Show("本机档案无法读取。\n"+ex.Message+"\n\n选择“是”从 .yzbak 恢复，原文件会另存一份。选择“否”退出，文件保持不变。","云栈 · 恢复档案",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)throw new OperationCanceledException();
       var d=new OpenFileDialog{Title="选择此电脑和账号创建的备份",Filter="云栈备份|*.yzbak"};
       if(d.ShowDialog()!=true)throw new OperationCanceledException();
       var recovered=Engine.Merge(new List<Machine>(),Engine.Read(d.FileName));
       string old=Engine.Recover(recovered);
       banner="档案已恢复。原文件已保留为 "+Path.GetFileName(old)+"。";
       return recovered;
    }
 }
 public Shell(bool preview=false){
   template=(ControlTemplate)XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>
   <Border Name='b' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}' CornerRadius='9' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='0'>
    <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border>
   <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.80'/><Setter TargetName='b' Property='BorderThickness' Value='1'/><Setter TargetName='b' Property='BorderBrush' Value='#605481EE'/></Trigger>
    <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderThickness' Value='2'/><Setter TargetName='b' Property='BorderBrush' Value='#80B8FF'/></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.48'/></Trigger>
   </ControlTemplate.Triggers></ControlTemplate>");
   TitleWindow();
   nodes=preview?new List<Machine>():LoadNodes();
   Content=frame;frame.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(205)});frame.ColumnDefinitions.Add(new ColumnDefinition());
   var sidebar=new DockPanel{Background=B(Navy)};frame.Children.Add(sidebar);
   var brand=Pad(H(Brand(),Pad(V(T("云栈",23,White,true),T("VPS  ASSISTANT",10,"#93B2E1",true)),12)),23,27,0,33);
   DockPanel.SetDock(brand,Dock.Top);sidebar.Children.Add(brand);
   var lockInfo=Pad(V(Pad(T("本地保险箱",13,"#DEE9FF",true),0,0,0,6),T("Windows 账号加密",11,"#94ADD0")),10,0);
   var foot=Pad(V(H(Glyph("shield","#62DFC0",21),lockInfo),Pad(T("YUNZHAN     /     V1.5.0",10,"#7894BD",true),0,22)),23,10,0,24);
   DockPanel.SetDock(foot,Dock.Bottom);sidebar.Children.Add(foot);
   nav=new StackPanel{Margin=M(14,0,14)};sidebar.Children.Add(nav);
   main=new Border{Background=B(Gray)};Grid.SetColumn(main,1);frame.Children.Add(main);
   Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){if(busy){e.Cancel=true;MessageBox.Show("操作正在进行中，请等待完成。","云栈");}};
   Home();
 }
 void TitleWindow(){
   Title="云栈  ·  VPS 助手";Width=Math.Min(1140,SystemParameters.WorkArea.Width-30);Height=Math.Min(792,SystemParameters.WorkArea.Height-26);MinWidth=925;MinHeight=575;WindowStartupLocation=WindowStartupLocation.CenterScreen;
   FontFamily=new FontFamily("Microsoft YaHei UI,Microsoft YaHei,Segoe UI");UseLayoutRounding=true;TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);Background=B(Gray);
 }
 static UIElement Brand(){
    var g=new Canvas{Width=40,Height=40};
    foreach(int i in new[]{2,1,0}){var shape=new System.Windows.Shapes.Path{Data=Geometry.Parse("M1,10 L20,0 L39,10 L20,20Z"),Fill=B(i==0?"#79E5FF":i==1?"#468DFF":"#3D5FFF")};Canvas.SetTop(shape,i*9);g.Children.Add(shape);}
    return g;
 }
 void Link(string section,string icon,Action fn){
    bool on=section==active;string col=on?White:"#B0C3E2";
    var btn=Btn(H(Glyph(icon,col,19),Pad(T(section,14,col,on),13)),fn,on?"#2B63E9":Navy,col,45);
    btn.HorizontalAlignment=HorizontalAlignment.Stretch;btn.HorizontalContentAlignment=HorizontalAlignment.Left;nav.Children.Add(Pad(btn,0,1,0,5));
 }
 void Page(string section,string title,string sub){
   active=section;nav.Children.Clear();
   nav.Children.Add(Pad(T("管理",11,"#809ABF",true),16,0,0,12));
   Link("工作台","home",Home);Link("我的服务器","server",Servers);Link("下载测速","speed",SpeedPage);Link("备份与恢复","backup",Backup);
   nav.Children.Add(Pad(T("支持",11,"#809ABF",true),16,22,0,12));
   Link("使用指南","guide",Help);
   var body=new DockPanel{Margin=M(30,25,30,0),MaxWidth=1240};
   var right=section=="工作台"?(UIElement)Btn("使用指南",Help,White,Muted,36,"guide"):Btn("返回工作台",Home,White,Muted,36,"back");
   subtitle=T(sub,13,Muted);
   var bar=Split(V(T(title,25,Ink,true),Pad(subtitle,0,5)),right);
   DockPanel.SetDock(bar,Dock.Top);body.Children.Add(Pad(bar,0,0,0,20));
   panel=new StackPanel{Margin=M(0,0,4,26)};
   var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=panel};
   body.Children.Add(scroll);main.Child=body;
   if(banner!=""){panel.Children.Add(Pad(Card(T(banner,14,Green,true),"#DCF7EE",13,9,false),0,0,0,14));banner="";}
 }
 void Add(UIElement u,double t=0){var f=(FrameworkElement)u;f.Margin=M(0,t);panel.Children.Add(u);}
 static UIElement Art(){
   using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Art.xaml"))
     return new Viewbox{Child=(UIElement)XamlReader.Load(s),Stretch=Stretch.Uniform,StretchDirection=StretchDirection.Both,HorizontalAlignment=HorizontalAlignment.Right};
 }
 public void Home(){
   Page("工作台","工作台","管理私人节点与客户端配置");
   var hero=new Grid{Height=212,ClipToBounds=true};
   var art=(Viewbox)Art();art.Width=397;art.Opacity=.98;hero.Children.Add(art);
   hero.SizeChanged+=delegate{art.Width=Math.Min(397,Math.Max(245,hero.ActualWidth-310));};
   var badge=H(new Ellipse{Width=6,Height=6,Fill=B("#73F3E5")},Pad(T("HYSTERIA  2     /     单节点",12,"#D4F6FF",true),8));
   var heroText=V(badge,Pad(T("从一台 VPS 开始",29,White,true),0,10),Pad(T("连接服务器，一键部署，然后导出 Clash 配置。",14,"#E4F0FF"),0,6),
      Pad(H(Btn("添加服务器",()=>Edit(null),White,"#1A54DB",40,"plus"),Pad(Btn("离线演示",()=>Detail(example),"#364FBD",White,40,"play"),12)),0,20));
   heroText.VerticalAlignment=VerticalAlignment.Center;heroText.HorizontalAlignment=HorizontalAlignment.Left;
   hero.Children.Add(Pad(heroText,29));
   var outer=Card(hero,Blue,0,18,false);outer.Background=new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#1D4AD4"),(Color)ColorConverter.ConvertFromString("#2688F9"),20);
   Add(outer);
   Add(Split(H(T("我的服务器",18,Ink,true),Pad(Chip(nodes.Count.ToString()),9)),Btn("全部服务器",Servers,Gray,Blue,32,"arrow")),20);
   if(nodes.Count==0){
      var row=Split(H(Tile("server",Muted,"#EFF4FB",46),Pad(V(T("还没有添加服务器",15,Ink,true),Pad(T("建议先体验离线部署，再为新服务器创建档案。",13,Muted),0,6)),15)),Lite("准备清单",Help,"guide"));
      Add(Card(row,White,21),10);
   }else foreach(var m in nodes.Take(2)) Add(ServerRow(m,()=>Detail(m)),10);
   Add(T("常用工具",18,Ink,true),22);
   Add(Cols(new[]{1d,1,1},Pad(Tool("pulse","连接检查","检查系统与端口",Blue,"#E9F1FF",()=>Select("连接检查",Detail)),0,0,6),
       Pad(Tool("speed","下载测速","验证节点实际速度","#00866C","#DCF8F0",SpeedPage),6,0,6),
       Pad(Tool("backup","加密备份","在本机保存档案","#8056DC","#F0EAFF",Backup),6)),12);
 }
 FrameworkElement Tool(string glyph,string name,string sub,string fg,string bg,Action action){
    var b=Btn(V(Split(Tile(glyph,fg,bg,36),Glyph("arrow","#899BB4",17)),Pad(T(name,15,Ink,true),0,12),Pad(T(sub,12,Muted),0,4)),action,White,Ink,132);
    b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=M(18,0,18);
    return Card(b,White,0);
 }
 UIElement ServerRow(Machine m,Action click){
   var info=V(T(m.Name,15,Ink,true),Pad(T(m.Host+"   ·   "+(m.Demo?"仅本地模拟":m.OS==""?"SSH "+m.Ssh:m.OS),12,Muted),0,6));
   var row=Split(Cols(new[]{1d,8},Tile("server"),Pad(info,12)),H(Chip(m.Demo?"演示":m.State,m.Ready),Pad(Lite("打开",click,"arrow"),14)));
   return Card(row,White,17);
 }
 void Select(string title,Action<Machine> action){
   Page("我的服务器",title,"选择要检查的服务器");
   foreach(var m in nodes)Add(ServerRow(m,()=>action(m)),10);
   Add(ServerRow(example,()=>action(example)),10);
   Add(Btn("添加服务器",()=>Edit(null),Blue,White,42,"plus"),22);
 }
 void Servers(){Select("我的服务器",Detail);}
 static TextBox Field(string val,int max=88){
   var t=new TextBox{Text=val,FontSize=14,MaxLength=max,Height=40,VerticalContentAlignment=VerticalAlignment.Center,Padding=M(12,0,8,0),BorderBrush=B("#D7E1F1"),Background=B("#F8FAFE"),Foreground=B(Ink)};
   return t;
 }
 static StackPanel Labeled(string name,UIElement field){return V(Pad(T(name,13,Ink,true),0,0,0,7),field);}
 void Persist(){Engine.Save(Engine.StorePath,nodes);}
 void Edit(Machine existing){
    var m=existing==null?Machine.New():existing.Copy();
    Page("我的服务器",existing==null?"添加服务器":"编辑档案","先保存本地档案。只有点击检查或部署时才会连接服务器。");
    var name=Field(m.Name,42);var address=Field(m.Host,15);var ssh=Field(m.Ssh.ToString(),5);var port=Field(m.Port.ToString(),5);var file=Field(m.KeyFile,1024);file.IsReadOnly=true;
    if(m.HasProfile||m.Pending){port.IsReadOnly=address.IsReadOnly=true;}
    var browse=Lite("选择私钥",()=>{var d=new OpenFileDialog{Title="选择 OpenSSH 私钥（不要选 .pub）",Filter="密钥文件|*.*"};if(d.ShowDialog()==true)file.Text=d.FileName;});
    var clear=Btn("清空",()=>file.Text="",White,Muted);
    var aws=new CheckBox{Content="AWS Lightsail Debian（admin 登录，使用免密 sudo）",IsChecked=m.Lightsail,FontSize=14,Foreground=B(Ink)};
    var form=V(Heading("服务器信息","仅用于自己管理的全新 Debian 12 / 13 公网主机。已搭建服务的主机请勿重复部署。"),
       Pad(Cols(new[]{1d,1},Pad(Labeled("名称",name),0,0,9),Pad(Labeled("公网 IPv4",address),9)),0,20),
       Pad(Cols(new[]{1d,1},Pad(Labeled("SSH 端口",ssh),0,0,9),Pad(Labeled("HY2 端口（UDP）",port),9)),0,18),
       Pad(Labeled("SSH 私钥（可选）",Split(Pad(file,0,0,10),H(browse,clear))),0,18),
       Pad(aws,0,15),Pad(T("未勾选时使用 root 登录。Lightsail 请选择对应区域的 .pem 私钥。",13,Muted),0,9));
    Add(Card(form,White,26));
    var submit=Btn("保存档案",()=>{
       int a,b;Engine.Check(int.TryParse(ssh.Text,out a),"SSH 端口应为数字。");Engine.Check(int.TryParse(port.Text,out b),"节点端口应为数字。");
       m.Ssh=a;m.Port=b;m.Name=name.Text.Trim();m.Host=address.Text.Trim();m.KeyFile=file.Text;m.Eligible=false;m.Lightsail=aws.IsChecked==true;
       var next=Engine.Upsert(nodes,existing,m);Engine.Save(Engine.StorePath,next);nodes=next;Detail(next[0]);
    },Blue,White,43,"check");
    Add(H(submit,Pad(Lite("取消",()=>{if(existing!=null)Detail(existing);else Home();}),12)),20);
    Add(Tip("部署需要 root 权限、Python 3、OpenSSL、curl 和 nftables。检查通过后可选择固定或动态 IP 模式。云防火墙需另行配置。"),16);
 }
 ProgressBar workBar;
 void Busy(bool flag){busy=flag;nav.IsEnabled=!flag;main.IsEnabled=!flag;if(workBar!=null){workBar.Visibility=flag?Visibility.Visible:Visibility.Collapsed;workBar.IsIndeterminate=flag;}}
 Button ExportButton(Machine m){
    return Btn(m.Demo?"预览配置":"导出配置",()=>Export(m),Blue,White,42,"down");
 }
 internal CheckBox accessChoice;
 public void Detail(Machine m){
    accessChoice=null;
    Page("我的服务器",m.Name,m.Demo?"离线演示  /  模拟结果，不联网、不写入真实档案":(m.Lightsail?"admin@":"root@")+m.Host+"   ·   SSH "+m.Ssh+"   ·   UDP "+m.Port);
    var top=Split(H(Tile("server"),Pad(Heading("私人节点   ·   HY2","国内直连，境外通过单一节点访问"),14)),Chip(m.State,m.Ready||m.Eligible));
    var info=Cols(new[]{1d,1.15,1},V(T("服务器系统",12,Muted),Pad(T(m.OS==""?"尚未检测":m.OS,14,Ink,true),0,7)),
       V(T("上次操作",12,Muted),Pad(T(m.Last==""?"尚无记录":m.Last,14,Ink,true),0,7)),
       V(T("上次下载测速",12,Muted),Pad(T(m.Speed==""?"尚未测速":m.Speed,14,Ink,true),0,7)));
    var action=H();
    if(m.Ready)action.Children.Add(ExportButton(m));
    else if(m.Eligible)action.Children.Add(Btn("一键部署",()=>Run(m,"install"),Blue,White,42,"box"));
    else action.Children.Add(Btn("检查连接",()=>Run(m,"check"),Blue,White,42,"pulse"));
    if(m.Ready||m.Eligible)action.Children.Add(Pad(Lite("重新检查",()=>Run(m,"check")),10));
    if(m.Ready)action.Children.Add(Pad(Lite("下载测速",()=>Measure(m),"speed"),10));
    if(!m.Demo)action.Children.Add(Pad(Btn("编辑档案",()=>Edit(m),White,Muted),6));
    if(m.Demo)action.Children.Add(Pad(Btn("重置演示",()=>{ResetDemo();Detail(m);},White,Muted),10));
    var overview=V(top,Pad(info,0,23));
    if((m.Eligible||m.HasProfile||m.Ready)&&!m.Missing&&!m.Legacy){
       bool deploying=m.Eligible;
       accessChoice=new CheckBox{Content="动态 IP 模式",IsChecked=m.DynamicIp,FontSize=14,FontWeight=FontWeights.SemiBold,Foreground=B(Ink),VerticalContentAlignment=VerticalAlignment.Center};
       var hint=T("",13,Muted);
       var switchMode=Lite("应用模式",()=>Run(m,"repair"));
       switchMode.Visibility=Visibility.Collapsed;
       action.Children.Insert(0,Pad(switchMode,0,0,10));
       Action describe=()=>{
          bool wide=accessChoice.IsChecked==true;
          bool changing=!deploying&&wide!=m.DynamicIp;
          switchMode.Visibility=changing?Visibility.Visible:Visibility.Collapsed;
          foreach(UIElement control in action.Children)if(control!=switchMode)control.Visibility=changing?Visibility.Collapsed:Visibility.Visible;
          string apply=deploying?"部署时生效。":changing?"点「应用模式」确认后生效。":"";
          hint.Text=apply+(wide?"任意 IPv4 均可连接此 UDP 端口，仍需节点密码。适合校园网或热点。":"仅允许本次 SSH 的公网 IPv4。更换网络后可能需要更新白名单。");
          hint.Foreground=B(wide?"#95520C":Muted);
       };
       accessChoice.Checked+=delegate{describe();};accessChoice.Unchecked+=delegate{describe();};describe();
       var status=deploying?"部署选项":m.DynamicIp?"上次核对 · 动态 IP":"上次核对 · 固定 IP";
       overview.Children.Add(Pad(Card(V(Split(accessChoice,T(status,12,Muted)),Pad(hint,0,7)),"#F4F7FC",13,10,false),0,17));
    }
    overview.Children.Add(Pad(action,0,18));
    Add(Card(overview,White,22));
    var log=V(Split(T("运行记录",16,Ink,true),T(m.Demo?"模拟环境":"本机记录",12,Muted)));
    workBar=new ProgressBar{Height=4,Visibility=Visibility.Collapsed,Background=B("#E5EFFF"),Foreground=B(Blue),BorderThickness=new Thickness(0),Margin=M(0,12,0,0)};
    log.Children.Add(workBar);
    if(m.Capacity!="")log.Children.Add(Pad(T(m.Capacity,13,Muted),0,10));
    var outbox=T(m.Note==""?"准备就绪。先检查系统、权限、端口及已有服务。":m.Note,13,Ink);
    outbox.LineHeight=23;
    var sl=new ScrollViewer{Content=outbox,MaxHeight=148,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    log.Children.Add(Pad(sl,0,9));currentLog=outbox;currentScroll=sl;
    Add(Card(log),16);
    if(m.Missing){
       var reset=Lite("重置本地档案",()=>{
          if(!Ask("重置本地档案","未在 "+m.Host+" 找到原服务。请确认服务器地址正确且服务确已移除。将先备份旧凭据，再为本地档案分配新凭据。此操作不修改服务器。"))return;
          var fresh=Engine.ForgetMissing(m);
          var saved=Path.Combine(Engine.Home,"before-reset-"+Guid.NewGuid().ToString("N")+".yzbak");
          Engine.ExportBackup(saved,new List<Machine>{m});
          var next=nodes.Select(x=>x.Id==m.Id?fresh:x).ToList();Engine.Save(Engine.StorePath,next);
          nodes=next;banner="旧档案已加密保存在 "+saved;Detail(fresh);
       });
       Add(Card(Split(Pad(Heading("远端未发现节点","如已卸载或重装系统，可先备份并重置此档案。"),0,0,8),reset)),15);
    }else if(m.Legacy)Add(Tip("这是 1.0 部署的节点，缺少文件校验清单。当前版本仅检查、测速和导出。"),14);
    else if(m.HasProfile||m.Ready){
       var controls=H(Lite("检查并修复",()=>Run(m,"repair")),Pad(Btn(m.Demo?"模拟卸载":"卸载节点",()=>Run(m,"remove"),"#FFF1F0","#BB3940"),8));
       Add(Card(Split(Pad(Heading("维护","按上方选择更新来源规则并重启云栈服务。"),0,0,8),controls)),15);
    }
    if(!m.Demo&&!m.HasProfile&&!m.Pending)Add(Btn("移除本地档案",()=>{if(Ask("移除本地档案","仅移除这条本地记录，不会连接服务器。")){var next=nodes.Where(x=>x.Id!=m.Id).ToList();Engine.Save(Engine.StorePath,next);nodes=next;Home();}},Gray,Muted),14);
    if(!m.Ready&&!m.Missing)Add(Tip(m.Demo?"此处只会播放模拟步骤。可以安全体验检查、部署、导出预览、测速与卸载。":m.Pending?"尚未收到部署结果，已保留原凭据。请用此档案重新检查，确认后再操作。":m.HasProfile?"节点凭据已保留。先检查连接。如需切换访问模式，选择后点「应用模式」。":"首次登录时请在 OpenSSH 窗口核对服务商提供的主机指纹。检查通过后仍需单独确认，才会写入服务器。"),14);
 }
 void ResetDemo(){example.DynamicIp=false;example.Eligible=false;example.State="待检查";example.Speed="";example.Note="";example.Last="";}
 TextBlock currentLog;ScrollViewer currentScroll;
 void Write(Machine m,string line){
    if(m.Note!="")m.Note+="\n";m.Note+=line;
    if(m.Note.Length>4096)m.Note=m.Note.Substring(m.Note.Length-4096);
    currentLog.Text=m.Note;currentScroll.ScrollToEnd();
 }
 async void Run(Machine m,string op){
    if(busy)return;
    bool changeAccess=op=="install"||op=="repair";
    bool wide=accessChoice!=null?accessChoice.IsChecked==true:m.DynamicIp;
    if(!m.Demo&&op!="check"){
      string body=op=="install"?"将下载并校验 sing-box 1.14.10，新增 /opt/yunzhan-hy2 和开机启动服务。":op=="repair"?"将更新访问规则并重启此云栈节点。":"将移除本工具在此主机创建的服务、防火墙项和密钥。导出的配置将失效。";
      if(changeAccess)body+="\n\nUDP "+m.Port+(wide?" · 动态 IP\n此端口将允许任意 IPv4 来源，公网暴露范围扩大。保留密码认证和客户端证书指纹验证。请勿分享 YAML。":" · 固定 IP\n仅允许本次 SSH 来源公网 IPv4。其他地址将失去访问权限。")+"\n云端安全组和 SSH 规则不会自动更改。";
      if(!Ask(op=="install"?"确认部署":op=="repair"?(wide==m.DynamicIp?"确认修复":"确认切换访问模式"):"确认卸载",m.Name+"  /  "+m.Host+"\n\n"+body+"\n\n仅在确认自己有权管理该主机时继续。"))return;
    }
    if(changeAccess)m.RequestedDynamic=wide;
    Busy(true);
    try{
      m.Note="";Write(m,m.Demo?"演示开始 · 本轮不会联网":"请在 SSH 窗口完成验证，口令输入时不会显示。");
      if(m.Demo){
        string[] lines=op=="check"?new[]{"已识别 Debian 13","检查端口、磁盘和已安装服务","检查通过，可以部署"}:
         op=="install"?new[]{"模拟校验安装包","模拟创建证书和防火墙规则","模拟启动 HY2 节点","部署演示完成，可预览配置"}:
         op=="repair"?new[]{wide?"模拟启用动态 IP":"模拟更新白名单","已恢复模拟节点"}:new[]{"模拟移除服务和防火墙规则","已卸载演示节点"};
        foreach(string line in lines){await Task.Delay(360);Write(m,line);}
        m.Eligible=op=="check"&&!m.Ready;
        m.State=op=="remove"?"已卸载":m.Eligible?"检查通过":"已部署";
        if(changeAccess)m.DynamicIp=wide;
        if(op=="remove"){m.Speed="";m.DynamicIp=false;}
      }else{
        m.Missing=false;
        await Task.Run(()=>Engine.Remote(m,op,x=>Dispatcher.Invoke(()=>Write(m,x)),
            ()=>Dispatcher.Invoke(()=>Engine.MarkForCheck(m,op,Persist))));
        if(m.Ready)Write(m,"服务端检查通过。请导出配置并实际测速，确认网络可达。");
      }
    }catch(Exception ex){m.State="需检查";m.Eligible=false;Write(m,ex.Message);}
    finally{m.RequestedDynamic=null;Finish(m);}
 }
 void Finish(Machine m){
    m.Last=DateTime.Now.ToString("yyyy-MM-dd HH:mm");Busy(false);
    try{if(!m.Demo)Persist();}catch(Exception ex){MessageBox.Show(this,"本次状态未能写入本机。请在退出前用“备份与恢复”导出备份。\n"+ex.Message,"档案未保存");}Detail(m);
 }
 void Export(Machine m){
    if(m.Demo){MessageBox.Show(this,"演示预览 · 不能用于联网\n\n节点名称     HY2\n协议             Hysteria 2\n示例地址     192.0.2.10\n分流             国内直连，境外 HY2\n\n真实配置包含密码与证书指纹。请勿公开分享。","配置预览");return;}
    var d=new SaveFileDialog{Title="保存含节点凭据的配置，请勿公开分享",FileName="YunZhan-HY2.yaml",Filter="Clash 配置|*.yaml",OverwritePrompt=true};
    if(d.ShowDialog()!=true)return;
    Engine.Check(!File.Exists(d.FileName),"为保护已有配置，请选择新文件名。");
    var data=Encoding.UTF8.GetBytes(Engine.Profile(m,false,7890));using(var f=new FileStream(d.FileName,FileMode.CreateNew))f.Write(data,0,data.Length);
    MessageBox.Show(this,"已保存到 "+d.FileName+"\n\n在 Clash Verge 的订阅页面导入本地文件。软件不会替换你当前使用的配置。请像保护密码一样保管此文件。","配置已导出");
 }
 public void SpeedPage(){
    Page("下载测速","下载测速","通过临时本机端口验证节点的公网出口和实际下载速度。");
    Add(Card(V(Heading("测试方式","仅测试本工具部署的节点。不会切换系统代理。"),Item("1","选择可信的 Mihomo 内核","例如 Clash Verge 安装目录中的 verge-mihomo.exe，软件不读取它原来的配置。"),
        Item("2","验证出口并下载 5 MB","先确认代理出口等于服务器公网 IPv4，再通过 Cloudflare 测试文件统计下载速度。独立内核在测试后退出。"))));
    foreach(var m in nodes.Where(n=>n.Ready))Add(ServerRow(m,()=>Measure(m)),14);
    Add(ServerRow(example,()=>Measure(example)),14);
    if(!nodes.Any(n=>n.Ready))Add(Lite("前往我的服务器",Servers,"server"),18);
 }
 async void Measure(Machine m){
    if(busy)return;
    string path=null;
    if(!m.Demo){
       var d=new OpenFileDialog{Title="选择可信的 Mihomo 内核",Filter="Mihomo|*mihomo*.exe"};
       if(d.ShowDialog()!=true)return;
       path=d.FileName;
       if(!Ask("启动独立测速","将运行你选择的程序\n"+path+"\n\n该内核会在临时目录读取本节点配置。请确认文件可信，测试流量约 5 MB。"))return;
    }
    Detail(m);Busy(true);
    try{
        m.Note="";Write(m,m.Demo?"模拟测速，无网络请求":"正在启动临时本机内核…");
        if(m.Demo){await Task.Delay(700);m.Speed="3.20 MB/s";Write(m,"此速度为演示数据。");}
        else m.Speed=await Task.Run(()=>Engine.Speed(m,path,x=>Dispatcher.Invoke(()=>Write(m,x))));
        Write(m,"本次下载速度  "+m.Speed);
    }catch(Exception ex){m.Speed="";Write(m,"测速未完成。"+ex.Message);}
    finally{Finish(m);}
 }
 public void Backup(){
    Page("备份与恢复","备份与恢复","手动导出本地服务器档案，或找回此前保存的连接。");
    var shield=H(Tile("shield",Green,"#E2F8F0",50),Pad(Heading("Windows 账号加密","只允许当前电脑上的同一个 Windows 账号解密。"),16));
    Add(Card(V(shield,Pad(T("服务器名称、端口、私钥路径和节点凭据都包含在备份中。SSH 私钥文件、登录口令和 VPS 本身的文件不会打包。重装系统前请另行做好服务器和密钥备份。",14,Muted),0,23),
        Pad(H(Btn("导出加密备份",()=>{Engine.Check(nodes.Count>0,"暂无服务器档案。");var d=new SaveFileDialog{FileName="YunZhan-"+DateTime.Now.ToString("yyyyMMdd-HHmm")+".yzbak",Filter="云栈备份|*.yzbak"};
        if(d.ShowDialog()==true){Engine.ExportBackup(d.FileName,nodes);banner="已校验并保存加密备份。";Backup();}},Blue,White,42,"down"),Pad(Lite("恢复备份",Restore,"backup"),12)),0,24)),White,26));
    Add(Card(V(Heading("备份范围","当前共 "+nodes.Count+" 台服务器。不会读取或更改 Clash 的订阅文件。"),Item("1","档案仅保存在本机",Engine.Home),Item("2","恢复操作不会连接服务器","按编号、地址和名称去重。恢复后的节点先重新检查，再测速或导出。"))),18);
 }
 void Restore(){
    var d=new OpenFileDialog{Filter="云栈备份|*.yzbak"};if(d.ShowDialog()!=true)return;
    var read=Engine.Read(d.FileName);
    var all=Engine.Merge(nodes,read);int added=all.Count-nodes.Count;
    if(added==0){MessageBox.Show("没有可新增的档案，重复的名称、地址或编号已跳过。");return;}
    if(Ask("恢复本机备份","新增 "+added+" 个档案，跳过 "+(read.Count-added)+" 个重复项。继续吗？")){
       Engine.Save(Engine.StorePath,all);nodes=all;banner="恢复完成，已有记录未修改。";Servers();}
 }
 public void Help(){
    Page("使用指南","使用指南","云栈 1.5.0   /   Windows x64");
    Add(Card(V(Heading("开源许可与源码","© 2026 YunZhan contributors  ·  AGPL-3.0-only  ·  本软件不提供担保。可按许可证条款修改和再分发。"),
      Pad(H(Lite("查看许可",()=>Process.Start("https://www.gnu.org/licenses/agpl-3.0.html")),
        Pad(Lite("定位源码包",()=>{
          string zip=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"SOURCE.zip");
          Engine.Check(File.Exists(zip),"发行包的 SOURCE.zip 位于程序目录。自行编译时，请查看构建所用的源码目录。");
          Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"/select,\""+zip+"\"");
        }),12)),0,14))));
    Add(Card(V(Heading("首次使用","先在工作台试用离线演示。真实部署仅面向自己有权管理的干净主机。"),
      Item("1","准备主机","推荐全新 Debian 12 / 13，需有公网 IPv4、systemd、Python 3.11+、curl、tar、ip、nft、ss 与 OpenSSL。Lightsail Debian 请勾选 admin 登录并选择区域私钥，其他主机使用 root。"),
      Item("2","保存档案并检查","输入地址和端口，可选本地私钥。核实首次连接的主机指纹，若指纹变化或出现安全警告，请停止并找服务商核实。"),
      Item("3","确认部署","服务端从官方 GitHub 下载固定版本 sing-box 并校验 SHA-256。检查失败不会替换已有服务。请按访问模式核对云防火墙的 UDP 入站范围。"),
      Item("4","使用配置","导出 YAML 并在 Clash Verge 订阅页作为本地文件导入。选择这个订阅和规则模式。不要覆盖旧订阅，配置文件含节点密码。"))),16);
    Add(Card(V(Heading("排查与清理","先检查防火墙、安全组和当前公网 IPv4 是否发生变化。"),
     Item("5","换了网络","固定 IP 模式可用「检查并修复」更新白名单。校园网可勾选动态 IP 后点「应用模式」，切换无需重装，云端安全组仍需单独核对。"),
      Item("6","卸载节点","移除 Windows 应用会保留本地档案和远端服务。若要停用节点，请先在对应档案中选择「卸载节点」。"),
     Item("7","退出与隐私","没有后台常驻、开机自启或遥测。仅服务器端 HY2 服务在部署后自动启动。测速会访问 Cloudflare，其他本地功能无需联网。"))),16);
 }
}
static class Program{
 [STAThread] public static void Main(string[] args){
    using(var mx=new System.Threading.Mutex(false,@"Local\YunZhanDesktopA92")){
     bool owner=false;try{owner=mx.WaitOne(0);}catch(System.Threading.AbandonedMutexException){owner=true;}
     if(!owner){MessageBox.Show("云栈已经在运行。");return;}
     try{var app=new Application();app.Run(new Shell());}
     catch(OperationCanceledException){}
     catch(Exception ex){MessageBox.Show("启动未完成。\n"+ex.GetBaseException().Message,"云栈");}
     finally{mx.ReleaseMutex();}
    }
 }
}
}
