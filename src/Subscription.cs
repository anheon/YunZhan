using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Windows;

namespace YunZhan {
public static partial class Engine {
    const string LocalTag="# YunZhan local v1 ";
    const string BeginNodes="# YunZhan nodes begin\n",EndNodes="# YunZhan nodes end\n";
    static string LocalHeader(Machine m){
        Check(Regex.IsMatch(m.Id??"",@"\A[a-f0-9]{32}\z"),"档案标识无效。");
        return LocalTag+m.Id+" ";
    }
    internal static List<Machine> SubscriptionNodes(Machine m){
        var items=m.Clients().Where(m.Included).OrderBy(n=>n.Kind=="ss"?Machine.Kinds.Length:Array.IndexOf(Machine.Kinds,n.Kind)).ThenBy(n=>n.Port).ToList();
        Check(items.Count>0,"还没有可加入的节点。请先检查已部署协议或导入已有节点。");
        Check(items.All(n=>n.Host==m.Host&&n.Owner==m.Id)&&
            items.Select(n=>n.Kind+"/"+n.Port).Distinct().Count()==items.Count,"请核对档案归属及重复端口。");
        return items;
    }
    // Keep the SNI already in use when a pinned import only has the fallback name.
    static string LocalEntry(Machine n,string alias,string previous){
        string entry=Entry(n,alias);
        var x=n.External;
        if(x==null||x.Pin==""||x.Sni!="yunzhan.invalid")return entry;
        foreach(string block in Regex.Split(previous,@"(?m)^ {0,2}- ")){
            if(!Regex.IsMatch(block,@"(?m)^ *fingerprint: '?"+Regex.Escape(x.Pin)+@"'?$")||
                !Regex.IsMatch(block,@"(?m)^ *port: "+n.Port+"$"))continue;
            var s=Regex.Match(block,@"(?m)^ *sni: '?([a-z0-9.-]+)'?$");
            if(s.Success&&Machine.DomainOK(s.Groups[1].Value))
                return entry.Replace("    sni: 'yunzhan.invalid'\n","    sni: '"+s.Groups[1].Value+"'\n");
        }
        return entry;
    }
    internal static string LocalProfile(Machine m,string previous){
        m.CheckPolicy();var nodes=SubscriptionNodes(m);
        string tag=LocalHeader(m),prefix="YZ",group="海外",head,tail,old="";
        if(previous==null){
            head=tag+prefix+"\n"+Header(7890).Replace("\r\n","\n").Replace("proxies:\n","");
            head+=Preferences;
            tail=PolicyTail(m.RouteMode,m.RuleTemplate);
        }else{
            string s=previous.Replace("\r\n","\n");
            var first=Regex.Match(s,@"\A"+Regex.Escape(tag)+@"([a-zA-Z0-9_-]{1,32})\n");
            int a=s.IndexOf(BeginNodes,StringComparison.Ordinal),b=s.IndexOf(EndNodes,StringComparison.Ordinal);
            Check(first.Success&&a>0&&b>a&&s[a-1]=='\n'&&s[b-1]=='\n'&&
                a==s.LastIndexOf(BeginNodes,StringComparison.Ordinal)&&b==s.LastIndexOf(EndNodes,StringComparison.Ordinal),
                "本地订阅标识不完整或与服务器不符，未覆盖。");
            head=s.Substring(0,a);tail=s.Substring(b+EndNodes.Length);old=s.Substring(a,b-a);
            prefix=first.Groups[1].Value;
            var names=Regex.Matches(old,@"(?m)^proxy-groups:\n {0,2}- name: ([\p{L}0-9_-]{1,48})$");
            Check(names.Count==1&&Regex.Matches(old,@"(?m)^proxy-groups:$").Count==1&&
                !Regex.IsMatch(head+tail,@"(?m)^(?:proxies|proxy-groups):")&&
                !Regex.IsMatch(old,@"(?m)^(?!proxies:|proxy-groups:)[a-zA-Z]"),"订阅结构已改变，请先核对原文件。");
            group=names[0].Groups[1].Value;
        }
        var aliases=new List<string>();
        var buf=new StringBuilder(head+BeginNodes+"proxies:\n");
        foreach(var n in nodes){
            string alias=prefix+"-"+n.Label;
            if(aliases.Contains(alias))alias+="-"+n.Port;
            aliases.Add(alias);
            buf.Append(LocalEntry(n,alias,old).Replace("\r\n","\n"));
        }
        foreach(Match a in Regex.Matches(old,@"(?m)^ *(?:- )?name: ("+Regex.Escape(prefix)+@"-[a-zA-Z0-9-]+)$")){
            string name=a.Groups[1].Value;
            Check(aliases.Contains(name)||!(head+tail).Contains(name),"原规则仍引用 "+name+"，已保留原订阅。");
        }
        return buf.Append(PolicyGroup(group,aliases,m.SelectionMode)+EndNodes+tail).ToString();
    }
    static void LocalPath(string file){
        for(var d=new DirectoryInfo(Path.GetDirectoryName(file));d!=null;d=d.Parent)
            if(d.Exists)Check((d.Attributes&FileAttributes.ReparsePoint)==0,"不支持重定向的订阅目录。");
        if(File.Exists(file))Check((File.GetAttributes(file)&FileAttributes.ReparsePoint)==0&&
            new FileInfo(file).Length<=2097152,"订阅过大或已重定向。");
    }
    internal static string LocalTarget(Machine m,string profiles){
        string key=LocalHeader(m);
        var hits=new List<string>();
        if(Directory.Exists(profiles)){
            LocalPath(Path.Combine(profiles,"probe"));
            foreach(string file in Directory.EnumerateFiles(profiles,"L*.yaml")){
                var info=new FileInfo(file);
                if(info.Length>2097152||(info.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                using(var reader=new StreamReader(file,Encoding.UTF8)){
                    var first=reader.ReadLine();
                    if(first!=null&&first.StartsWith(key,StringComparison.Ordinal))hits.Add(file);
                }
            }
        }
        Check(hits.Count<2,"Clash 中有多份此服务器的本地订阅。请保留一份后重试。");
        string target=hits.SingleOrDefault()??Path.Combine(Home,"subscriptions","YunZhan-"+m.Id+".yaml");
        LocalPath(target);return target;
    }
    internal static void SaveLocal(string path,byte[] expected,string next){
        LocalPath(path);
        var raw=new UTF8Encoding(false,true).GetBytes(next);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if(expected==null){
            using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.Write(raw,0,raw.Length);
            return;
        }
        Check(File.Exists(path)&&File.ReadAllBytes(path).SequenceEqual(expected),"订阅刚刚发生变化，请重新打开。");
        if(raw.SequenceEqual(expected))return;
        string dir=Path.Combine(Home,"subscriptions");
        Directory.CreateDirectory(dir);
        string backup=Path.Combine(dir,Path.GetFileName(path)+".previous.dpapi");
        LocalPath(backup);
        Atomic(backup,ProtectedData.Protect(expected,null,DataProtectionScope.CurrentUser));
        Check(File.ReadAllBytes(path).SequenceEqual(expected),"订阅已被其他程序修改，未覆盖。");
        Atomic(path,raw);
    }
}
public partial class Shell {
    void AutoProfile(Machine m){
        QueueFeed(m);
        if(!m.AutoSync)return;
        try{
            string profiles=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "io.github.clash-verge-rev.clash-verge-rev","profiles");
            string file=Engine.LocalTarget(m,profiles);
            Engine.Check(Path.GetDirectoryName(file)==profiles,"尚未关联整机订阅。");
            Engine.Check(m.Clients().Any(),"没有可用节点，旧配置仍存在，请手动核对。");
            Engine.CheckRefresh(m);
            var old=File.ReadAllBytes(file);
            string next=Engine.LocalProfile(m,new UTF8Encoding(false,true).GetString(old).TrimStart('\uFEFF'));
            Engine.SaveLocal(file,old,next);
            history.Log(m.Id,"已更新本地订阅，请在 Clash 重新载入");
        }catch(Exception ex){MessageBox.Show("自动同步未完成，请核对原订阅。\n"+ex.Message,"云栈");}
    }
    void SyncServer(Machine m,bool replace=false){
        var nodes=Engine.SubscriptionNodes(m);
        string profiles=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "io.github.clash-verge-rev.clash-verge-rev","profiles");
        string file=Engine.LocalTarget(m,profiles);
        bool linked=Path.GetDirectoryName(file)==profiles;
        byte[] old=File.Exists(file)?File.ReadAllBytes(file):null;
        string next=Engine.LocalProfile(m,old==null?null:new UTF8Encoding(false,true).GetString(old).TrimStart('\uFEFF'));
        if(replace)next=Engine.LocalProfile(m,null);
        string summary=String.Join("\n",nodes.Select(n=>n.Label+"  "+n.Net+" "+n.Port+(n.External==null?"  云栈部署":"  已导入")));
        string note=linked?"更新现有 Clash 本地订阅的节点和选择组，保留外部分流规则。更新后请在 Clash 中重新载入该订阅。":
            "尚未检测到已关联的 Clash 本地订阅。首次使用时只需导入一次此文件。已有其他订阅时请先核对，避免重复导入。";
        if(replace)note="将重新生成完整本地文件，覆盖原有 DNS、规则、别名和其他设置。原文件会加密备份。";
        if(!Ask("整机订阅 · "+m.Name,summary+"\n\n"+note+"\n仅包含已选的可用节点，原列表将被替换。文件含明文凭据，请勿分享。\n\n"+file))return;
        Engine.SaveLocal(file,old,next);
        history.Log(m.Id,"整机订阅 · "+nodes.Count+" 个节点");
        if(linked)MessageBox.Show("已更新原订阅。请在 Clash 中重新载入该配置，无需再次导入。","云栈");
        else System.Diagnostics.Process.Start("explorer.exe","/select,\""+file+"\"");
    }
}
}
