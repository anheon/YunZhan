using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;

namespace YunZhan {
public partial class Shell {
    Window guideWindow;
    GuideView guideView;
    public void Help(){OpenGuide(null);}
    void OpenGuide(string topic){
        if(guideWindow==null){
            var view=new GuideView();
            var w=new Window{Title="云栈 · 使用说明",Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=Math.Min(920,SystemParameters.WorkArea.Width-32),Height=Math.Min(720,SystemParameters.WorkArea.Height-40),
                MinWidth=650,MinHeight=430,FontFamily=FontFamily,Background=B(Gray),UseLayoutRounding=true,Content=view.Root};
            w.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.Escape){e.Handled=true;w.Close();}
                else if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;view.Search.Focus();view.Search.SelectAll();}
            };
            w.Closed+=delegate{guideWindow=null;guideView=null;};
            guideView=view;guideWindow=w;w.Show();
        }
        if(topic!=null)guideView.Select(topic);
        if(guideWindow.WindowState==WindowState.Minimized)guideWindow.WindowState=WindowState.Normal;
        guideWindow.Activate();
    }

    // Packaged GUIDE.md and the built-in manual use the same source. Only
    // render the headings, lists and table used in this document as text.
    internal sealed class GuideView {
        internal readonly Grid Root=new Grid{Background=B(Gray)};
        internal readonly TextBox Search=Field("",80);
        internal readonly List<string> Titles=new List<string>();
        readonly Dictionary<string,List<string>> chapters=new Dictionary<string,List<string>>();
        readonly StackPanel menu=V(),article=V();
        readonly ScrollViewer reading=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        readonly TextBlock count=T("",12,Muted);
        string current;
        internal string Selected {get{return current;}}
        internal int Matches {get{return menu.Children.Count;}}
        internal GuideView(){
            using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("guide.md"))){
                List<string> lines=null;
                for(string line;(line=reader.ReadLine())!=null;){
                    line=line.Trim();
                    if(line.StartsWith("## ")){
                        string name=line.Substring(3);Titles.Add(name);
                        chapters.Add(name,lines=new List<string>());
                    }else if(lines!=null&&line!=""&&!line.StartsWith("| ---")){
                        lines.Add(line.Replace("`","").Replace("[正式发布页](https://github.com/anheon/YunZhan/releases)","正式发布页"));
                    }
                }
            }
            Root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(208)});
            Root.ColumnDefinitions.Add(new ColumnDefinition());
            var side=new DockPanel{Background=B(White)};
            var heading=Pad(V(H(Glyph("guide",Blue,22),Pad(T("使用说明",20,Ink,true),10)),
                Pad(count,0,12)),22,22,6,8);
            DockPanel.SetDock(heading,Dock.Top);side.Children.Add(heading);
            side.Children.Add(new ScrollViewer{Content=menu,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=M(10,2,6,12)});
            Root.Children.Add(side);
            var body=new DockPanel{Margin=M(22,20,19,16)};Grid.SetColumn(body,1);Root.Children.Add(body);
            Search.ToolTip="搜索全部章节  Ctrl + F";
            var bar=Pad(Split(Pad(Search,0,0,8),Lite("清除",()=>{Search.Clear();Search.Focus();})),0,0,0,16);
            var tools=V(Pad(T("搜索全部章节    Ctrl + F",13,Muted),0,0,0,6),bar);
            DockPanel.SetDock(tools,Dock.Top);body.Children.Add(tools);
            reading.Content=Pad(article,0,0,5,8);body.Children.Add(reading);
            Search.TextChanged+=delegate{Draw(Search.Text.Trim()==""?current:null);};
            Select(Titles[0]);
        }
        internal void Select(string topic){
            if(Search.Text!="")Search.Clear();
            Draw(topic);
        }
        static bool Contains(string line,string term){return line.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0;}
        void Draw(string requested){
            string term=Search.Text.Trim();
            var found=Titles.Where(t=>term==""||Contains(t,term)||chapters[t].Any(line=>Contains(line,term))).ToList();
            count.Text=term==""?"目录    /    "+Titles.Count+" 章":"找到 "+found.Count+" 个相关章节";
            current=found.Contains(requested)?requested:found.FirstOrDefault();
            menu.Children.Clear();article.Children.Clear();reading.ScrollToTop();
            foreach(string title in found){
                bool on=title==current;
                var button=Btn(title,()=>Draw(title),on?Blue:White,on?White:Ink,36);
                button.HorizontalAlignment=HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment=HorizontalAlignment.Left;button.Padding=M(12,0);
                menu.Children.Add(Pad(button,0,1,0,1));
            }
            if(current==null){
                article.Children.Add(Card(Heading("未找到相关内容","换个关键词试试，例如「私钥」「监控」或「备份」。")));
                return;
            }
            var page=V(T(current,23,Ink,true));
            var lines=chapters[current];bool all=term==""||Contains(current,term);
            for(int i=0;i<lines.Count;i++){
                string line=lines[i];
                bool heading=line.StartsWith("### ");
                if(!all&&!Contains(line,term)&&!(heading&&i+1<lines.Count&&Contains(lines[i+1],term))
                    &&!(i>0&&lines[i-1].StartsWith("### ")&&Contains(lines[i-1],term)))continue;
                if(line.StartsWith("|")){
                    var cells=line.Trim('|').Split('|').Select(x=>(FrameworkElement)T(x.Trim(),13,Ink)).ToArray();
                    page.Children.Add(Pad(Row(cells),0,8));continue;
                }
                if(heading)line=line.Substring(4);
                if(line.StartsWith("- "))line="•  "+line.Substring(2);
                var label=T(line,heading?16:14,heading?Blue:Ink,heading);
                label.LineHeight=heading?26:24;
                if(term!=""&&Contains(line,term)){
                    label.Inlines.Clear();int start=0,at;
                    while((at=line.IndexOf(term,start,StringComparison.OrdinalIgnoreCase))>=0){
                        label.Inlines.Add(new Run(line.Substring(start,at-start)));
                        label.Inlines.Add(new Run(line.Substring(at,term.Length)){Background=B("#FFE9A6"),Foreground=System.Windows.Media.Brushes.Black});
                        start=at+term.Length;
                    }
                    label.Inlines.Add(new Run(line.Substring(start)));
                }
                page.Children.Add(Pad(label,0,heading?18:9));
            }
            if(current=="软件更新")page.Children.Add(Pad(Lite("正式发布页",()=>Process.Start("https://github.com/anheon/YunZhan/releases")),0,16));
            if(current=="许可与源码"){
                page.Children.Add(Pad(Actions(Lite("查看许可",()=>Process.Start("https://www.gnu.org/licenses/agpl-3.0.html")),
                    Lite("定位源码包",()=>{
                        string zip=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"SOURCE.zip");
                        Engine.Check(File.Exists(zip),"发行包的 SOURCE.zip 位于程序目录。自行编译时请查看构建所用的源码目录。");
                        Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"/select,\""+zip+"\"");
                    })),0,16));
            }
            article.Children.Add(Card(page,White,23));
        }
    }
}
}
