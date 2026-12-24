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
public partial class Shell:Window {
 const string Ink="#182944",Blue="#2463ED",Muted="#62748E",Gray="#F3F6FC",Line="#E1E8F2",White="#FFFFFF",Green="#008464",Navy="#111F3A";
 static bool dark;
 static Brush B(string s){
    if(dark){
        switch(s){
            case Gray:s="#111A2A";break;
            case White:s="#202E44";break;
            case Line:s="#354865";break;
            case Ink:s="#EAF2FF";break;
            case Muted:s="#B7C8DE";break;
            case Green:s="#37DEB5";break;
            case "#EAF1FF":case "#F4F7FC":case "#EDF4FF":case "#F8FAFE":case "#EFF4FB":s="#2A3F60";break;
            case "#DCF7EE":case "#E2F8F0":s="#143D38";break;
        }
    }
    return new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));}
 static Thickness M(double l,double t=0,double r=0,double b=0){return new Thickness(l,t,r,b);}
 static TextBlock T(string text,double size=14,string color=Ink,bool bold=false){
    return new TextBlock{Text=text,FontSize=size,Foreground=dark&&(color==White||color==Blue||color=="#37598E"||color=="#1A54DB")?Brushes.White:B(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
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
 Machine example=Machine.Example();
 bool busy;
 IdentityEditor identityEditor;
 string active="首页总览";
 string banner="";
 List<Machine> LoadNodes(){
    try{return Engine.Migrate();}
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
   if(!preview)Engine.SessionKey.Cleanup();
   Init(preview);
   if(!preview)InitUpdates();
   TitleWindow();
   nodes=preview?new List<Machine>():LoadNodes();
   Content=frame;frame.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(205)});frame.ColumnDefinitions.Add(new ColumnDefinition());
   var sidebar=new DockPanel{Background=B(Navy)};frame.Children.Add(sidebar);
   var brand=Pad(H(Brand(),Pad(V(T("云栈",23,White,true),T("VPS  ASSISTANT",10,"#93B2E1",true)),12)),23,27,0,33);
   DockPanel.SetDock(brand,Dock.Top);sidebar.Children.Add(brand);
   var lockInfo=Pad(V(Pad(T("本地保险箱",13,"#DEE9FF",true),0,0,0,6),T("Windows 账号加密",11,"#94ADD0")),10,0);
   var foot=Pad(V(H(Glyph("shield","#62DFC0",21),lockInfo),Pad(T("YUNZHAN     /     V2.2.3",10,"#7894BD",true),0,22)),23,10,0,24);
   DockPanel.SetDock(foot,Dock.Bottom);sidebar.Children.Add(foot);
   nav=new StackPanel{Margin=M(14,0,14)};sidebar.Children.Add(new ScrollViewer{Content=nav,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
   main=new Border{Background=B(Gray)};Grid.SetColumn(main,1);frame.Children.Add(main);
   Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){if(busy){e.Cancel=true;MessageBox.Show("操作正在进行中，请等待完成。","云栈");}};
   Home();
 }
 void TitleWindow(){
   Title="云栈 2.2  ·  VPS 助手";Width=Math.Min(1140,SystemParameters.WorkArea.Width-30);Height=Math.Min(792,SystemParameters.WorkArea.Height-26);MinWidth=925;MinHeight=575;WindowStartupLocation=WindowStartupLocation.CenterScreen;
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
 bool demoPage;
 void Page(string section,string title,string sub,Machine context=null){
   identityEditor=null;
   updateView=null;
   demoPage=context!=null&&context.Demo;
   ReleaseMonitor();watching=null;paint=null;active=section;nav.Children.Clear();
   nav.Children.Add(Pad(T("管理",11,"#809ABF",true),16,0,0,12));
   Link("首页总览","home",Home);Link("我的服务器","server",Servers);Link("网络测速","speed",SpeedPage);
   Link("数据中心","backup",Backup);
   Link("软件设置","shield",Settings);

   var body=new DockPanel{Margin=M(30,25,30,0),MaxWidth=1240};
   var right=section=="首页总览"?(UIElement)Btn("使用指南",Help,White,Muted,36,"guide"):Btn("返回首页总览",Home,White,Muted,36,"back");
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
   Page("首页总览","首页总览","服务器、协议与流量概况");
   if(nodes.Count>0){Dashboard();return;}
   var hero=new Grid{Height=212,ClipToBounds=true};
   var art=(Viewbox)Art();art.Width=397;art.Opacity=.98;hero.Children.Add(art);
   hero.SizeChanged+=delegate{art.Width=Math.Min(397,Math.Max(245,hero.ActualWidth-310));};
   var badge=H(new Ellipse{Width=6,Height=6,Fill=B("#73F3E5")},Pad(T("HY2    /    WireGuard    /    VLESS    /    AnyTLS",12,"#D4F6FF",true),8));
   var heroText=V(badge,Pad(T("从一台 VPS 开始",29,White,true),0,10),Pad(T("添加服务器查看监控，按需部署协议。",14,"#E4F0FF"),0,6),
      Pad(H(Btn("添加服务器",()=>Edit(null),White,"#1A54DB",40,"plus"),Pad(Btn("离线演示",()=>Hub(example),"#364FBD",White,40,"play"),12)),0,20));
   heroText.VerticalAlignment=VerticalAlignment.Center;heroText.HorizontalAlignment=HorizontalAlignment.Left;
   hero.Children.Add(Pad(heroText,29));
   var outer=Card(hero,Blue,0,18,false);outer.Background=new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#1D4AD4"),(Color)ColorConverter.ConvertFromString("#2688F9"),20);
   Add(outer);
   Add(Split(H(T("我的服务器",18,Ink,true),Pad(Chip(nodes.Count.ToString()),9)),Btn("全部服务器",Servers,Gray,Blue,32,"arrow")),20);
   {
      var row=Split(H(Tile("server",Muted,"#EFF4FB",46),Pad(V(T("还没有添加服务器",15,Ink,true),Pad(T("添加服务器即可查看监控，无需部署协议。",13,Muted),0,6)),15)),Lite("准备清单",Help,"guide"));
      Add(Card(row,White,21),10);
   }
   Add(T("常用工具",18,Ink,true),22);
   Add(Cols(new[]{1d,1,1},Pad(Tool("pulse","连接检查","检查系统与端口",Blue,"#E9F1FF",()=>Pick(Hub)),0,0,6),
       Pad(Tool("speed","下载测速","验证节点实际速度","#00866C","#DCF8F0",SpeedPage),6,0,6),
       Pad(Tool("backup","加密备份","在本机保存档案","#8056DC","#F0EAFF",Backup),6)),12);
 }
 FrameworkElement Tool(string glyph,string name,string sub,string fg,string bg,Action action){
    var b=Btn(V(Split(Tile(glyph,fg,bg,36),Glyph("arrow","#899BB4",17)),Pad(T(name,15,Ink,true),0,12),Pad(T(sub,12,Muted),0,4)),action,White,Ink,132);
    b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=M(18,0,18);
    return Card(b,White,0);
 }
 void Servers(){Pick(Hub);}
 static TextBox Field(string val,int max=88){
   var t=new TextBox{Text=val,FontSize=14,MaxLength=max,Height=40,VerticalContentAlignment=VerticalAlignment.Center,Padding=M(12,0,8,0),BorderBrush=B("#D7E1F1"),Background=B("#F8FAFE"),Foreground=B(Ink)};
   return t;
 }
 static StackPanel Labeled(string name,UIElement field){return V(Pad(T(name,13,Ink,true),0,0,0,7),field);}
 void Persist(){Engine.Save(Engine.StorePath,nodes);}
 void Edit(Machine existing){
    var m=existing==null?Machine.New():existing.DeepCopy();
    Page("我的服务器",existing==null?"添加服务器":"编辑档案",existing==null?
        "通过 SSH 只读检查并采集主机指标。已有服务不影响添加，不会安装、停止或接管服务。":"更换地址时重新检查已有服务，修改登录设置时先验证连接。");
    var name=Field(m.Name,42);var address=Field(m.Host,15);var ssh=Field(m.Ssh.ToString(),5);
    var identity=identityEditor=new IdentityEditor(m,existing!=null,path=>Ask("修复 SSH 私钥权限",
        "以下文件允许其他账号访问。\n\n"+path+"\n\n将禁用权限继承，只授予当前 Windows 账号完全控制。其他账号将失去访问权限。文件内容和所在文件夹保持不变。\n\n确认修复并继续？"));
    if(m.Instances(false).Any(x=>x.InUse)){address.IsReadOnly=true;}
    var aws=new CheckBox{Content="AWS Lightsail Debian（admin 登录，使用免密 sudo）",IsChecked=m.Lightsail,FontSize=14,Foreground=B(Ink)};
    var form=V(Heading("服务器信息","可添加你有权管理的 Debian 12 / 13 公网主机。添加后默认仅监控。"),
       Pad(Cols(new[]{2d,2,1},Pad(Labeled("名称",name),0,0,9),Pad(Labeled("公网 IPv4",address),9,0,9),Pad(Labeled("SSH 端口",ssh),9)),0,18),

       Pad(identity.View,0,18),
       Pad(aws,0,15),Pad(T("默认使用 root 登录。Lightsail 请使用实例对应的 SSH 私钥。",13,Muted),0,9));
    var group=Field(m.Group,40);var memo=Field(m.Memo,160);var limit=Field(m.LimitGB.ToString(),7);
    var optional=V(Pad(Cols(new[]{1d,1},Pad(Labeled("分组",group),0,0,9),Labeled("每月流量提醒 GB · 0 关闭",limit)),0,12),Pad(Labeled("备注",memo),0,12));
    form.Children.Add(Pad(new Expander{Header="高级设置 · 分组、备注与流量提醒",Foreground=B(Ink),Content=optional},0,16));
    Add(Card(form,White,26));
    var submit=Btn(existing==null?"检查并保存":"保存档案",async ()=>{
      try{
       int a;Engine.Check(int.TryParse(ssh.Text,out a),"SSH 端口应为数字。");
       m.Ssh=a;m.Name=name.Text.Trim();m.Host=address.Text.Trim();identity.Apply(m);m.Eligible=false;m.Lightsail=aws.IsChecked==true;
       Engine.Check(int.TryParse(limit.Text,out m.LimitGB)&&m.LimitGB>=0,"流量提醒应为非负整数。");
       m.Group=group.Text.Trim();m.Memo=memo.Text.Trim();
       var next=Engine.Upsert(nodes,existing,m);
       bool added=existing==null||existing.Host!=m.Host;
       bool loginChanged=added||existing.Ssh!=m.Ssh||existing.Lightsail!=m.Lightsail||
           existing.LoginMode!=m.LoginMode||existing.KeyFile!=m.KeyFile||existing.InlineKey!=m.InlineKey||
           (!String.IsNullOrEmpty(m.KeyFile)&&identity.FileUpdated);
       var sample=loginChanged?await Inspect(next[0],added):null;
       Engine.Snapshot(nodes);Engine.Save(Engine.StorePath,next);nodes=next;
       history.Log(next[0].Id,existing==null?"添加服务器":"编辑服务器");
       problems.Remove(next[0].Id);
       if(loginChanged)StoreReading(next[0],sample);
       if(added)banner="已添加服务器，当前仅监控。未改动服务器上的服务。";
       Hub(next[0]);
      }catch(OperationCanceledException){subtitle.Text="已取消，未保存改动。";}
       catch(Exception ex){Error(ex);}
    },Blue,White,43,"check");
    Add(H(submit,Pad(Lite("取消",()=>{if(existing!=null)Hub(existing);else Home();}),12)),20);
    Add(Tip("监控使用 SSH、Python 3.11+、systemd 和 ss。只有手动选择协议并确认部署后，云栈才会安装服务。"),16);
 }
 public void SpeedPage(){Bench(null);}
 public void Backup(){Vault();}
 System.Threading.CancellationTokenSource reading;
 FrameworkElement progress;
 System.Threading.CancellationToken ReadProgress(string message){
    reading=new System.Threading.CancellationTokenSource();
    var stop=Lite("取消检查",()=>reading.Cancel());
    progress=Card(H(T(message,13,Ink,true),Pad(stop,15)),White,12);
    progress.HorizontalAlignment=HorizontalAlignment.Center;
    progress.VerticalAlignment=VerticalAlignment.Top;
    progress.Margin=M(0,14);Grid.SetColumn(progress,1);frame.Children.Add(progress);
    return reading.Token;
 }
 void EndRead(){
    if(reading==null)return;
    frame.Children.Remove(progress);progress=null;reading.Dispose();reading=null;
 }
 void StoreReading(Machine m,Sample sample){
    if(sample==null){problems[m.Id]="主机已连接，暂未取得监控数据，请手动刷新。";return;}
    try{history.Record(m.Id,sample);problems.Remove(m.Id);}
    catch(Exception){problems[m.Id]="监控数据未能写入本机历史库，请手动刷新。";}
 }
 async Task<Sample> Inspect(Machine candidate,bool inventory){
    Busy(true);
    try{
        var cancel=ReadProgress(inventory?"正在连接 SSH，检查已有服务…":"正在验证 SSH 登录…");
        var sample=await Task.Run(()=>{
           using(var session=new Engine.Batch())return session.ReadHost(candidate,inventory,cancel);
        });
        cancel.ThrowIfCancellationRequested();
        return sample;
    }finally{EndRead();Busy(false);}
 }
 void Busy(bool value){
    busy=value;nav.IsEnabled=!value;main.IsEnabled=!value;
 }
 public void Help(){
    Page("使用指南","使用指南","云栈 2.2.3   /   Windows x64");
    Add(Card(V(Heading("四协议入门","添加后即可监控。如需部署，请手动选择协议并确认。"),
      Item("1","自由组合","HY2 与 WireGuard 使用 UDP。VLESS 与 AnyTLS 使用 TCP。VLESS 需要获授权的 TLS 1.3 站点。"),
      Item("2","查看运行情况","在服务器详情选择监控。添加时采集首个样本，之后可手动刷新或开启自动监控。"),
      Item("3","迁移与备份","在数据中心中保存本机备份或密码迁移包。请另行保管 SSH 私钥文件。"))));
    Add(Card(V(Heading("开源许可与源码","© 2026 YunZhan contributors  ·  AGPL-3.0-only  ·  本软件不提供担保。可按许可证条款修改和再分发。"),
      Pad(H(Lite("查看许可",()=>Process.Start("https://www.gnu.org/licenses/agpl-3.0.html")),
        Pad(Lite("定位源码包",()=>{
          string zip=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"SOURCE.zip");
          Engine.Check(File.Exists(zip),"发行包的 SOURCE.zip 位于程序目录。自行编译时，请查看构建所用的源码目录。");
          Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"/select,\""+zip+"\"");
        }),12)),0,14))));
    Add(Card(V(Heading("首次使用","先在首页总览试用离线演示。真实部署仅面向自己有权管理的干净主机。"),
      Item("1","准备主机","推荐全新 Debian 12 / 13，需有公网 IPv4、systemd、Python 3.11+、curl、tar、ip、nft、ss 与 OpenSSL。Lightsail Debian 请勾选 admin 登录并选择区域私钥，其他主机使用 root。"),
      Item("2","保存档案并检查","填写地址和端口，选择 SSH 私钥文件或账号密码登录。首次连接时核对 SSH 指纹。已有服务不会阻止添加。管理原有云栈服务请使用原档案或恢复备份。"),
      Item("3","确认部署","服务端从官方 GitHub 下载固定版本 sing-box 并校验 SHA-256。检查失败不会替换已有服务。请按访问模式核对云防火墙的入站范围。"),
      Item("4","使用配置","导出 YAML 并在 Clash Verge 订阅页作为本地文件导入。选择这个订阅和规则模式。不要覆盖旧订阅，配置文件含节点密码。"))),16);
    Add(Card(V(Heading("排查与清理","先检查防火墙、安全组和当前公网 IPv4 是否发生变化。"),
     Item("5","换了网络","固定 IP 模式可用「检查并修复」更新白名单。在协议管理中可勾选动态 IP 后确认修复，切换无需重装，云端安全组仍需单独核对。"),
      Item("6","卸载节点","移除 Windows 应用会保留本地档案和远端服务。若要停用节点，请先在对应档案中选择「卸载节点」。"),
     Item("7","退出与隐私","关闭软件即停止监控，无遥测。节点默认随服务器启动。测速会访问 Cloudflare，自动监控可在设置中关闭。"))),16);
 }
}
static class Program{
 [STAThread] public static void Main(string[] args){
    var channel=Environment.GetEnvironmentVariable("YUNZHAN_SSH_EVENT");
    if(!String.IsNullOrEmpty(channel)){Environment.ExitCode=Shell.SshPrompt(args,channel);return;}
    bool restart=false;
    using(var mx=new System.Threading.Mutex(false,@"Local\YunZhanDesktopA92")){
     bool owner=false;try{owner=mx.WaitOne(0);}catch(System.Threading.AbandonedMutexException){owner=true;}
     if(!owner){MessageBox.Show("云栈已经在运行。");return;}
     try{var app=new Application();var shell=new Shell();app.Run(shell);restart=shell.ApplyPendingUpdate();}
     catch(OperationCanceledException){}
     catch(Exception ex){MessageBox.Show("启动未完成。\n"+ex.GetBaseException().Message,"云栈");}
     finally{mx.ReleaseMutex();}
    }
    if(restart){
        try{Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location){UseShellExecute=false});}
        catch{MessageBox.Show("更新已完成，请手动重新打开云栈。","云栈");}
    }
 }
}
}
