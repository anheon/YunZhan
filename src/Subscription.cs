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
    // A full refresh may be linked to a Verge group extension installed outside
    // the profile. Only reuse a recognised HF pair. Never edit the extensions.
    internal static bool ExternalHf(string file,string main,bool addingOther=false){
        var dir=Path.GetDirectoryName(file);
        var index=Path.Combine(Path.GetDirectoryName(dir),"profiles.yaml");
        if(!File.Exists(index))return false;
        LocalPath(index);
        string record=Regex.Split(File.ReadAllText(index),@"(?m)^- uid: ")
            .FirstOrDefault(s=>s.StartsWith(Path.GetFileNameWithoutExtension(file)+"\n",StringComparison.Ordinal)||
                               s.StartsWith(Path.GetFileNameWithoutExtension(file)+"\r\n",StringComparison.Ordinal));
        if(record==null)return false;
        Func<string,string> read=kind=>{
            var id=Regex.Match(record,@"(?m)^    "+kind+@": ([a-zA-Z0-9_-]{1,96})\r?$");
            if(!id.Success)return "";
            var path=Path.Combine(dir,id.Groups[1].Value+".yaml");
            LocalPath(path);
            return File.Exists(path)?File.ReadAllText(path):"";
        };
        var groups=read("groups");var rules=read("rules");
        Check(!(groups+rules).Contains(OtherGroup)||!addingOther,
              "Clash 扩展已定义其他网站组，请先核对扩展，未覆盖原文件。");
        if(!(groups+rules).Contains(HfGroup))return false;
        Check(Regex.IsMatch(groups,@"(?m)^ *- name: "+HfGroup+@"\s+type: select\s+proxies:\s+- DIRECT\s+- "+Regex.Escape(main)+@"\r?$")&&
              rules.Contains("DOMAIN-SUFFIX,hf.co,"+HfGroup)&&rules.Contains("DOMAIN-SUFFIX,hf-mirror.com,DIRECT"),
              "检测到其他 HF 扩展。请先核对 Clash 中的订阅策略组和规则，未覆盖原文件。");
        return true;
    }
    internal static string LocalProfile(Machine m,string previous,bool replace=false,string linkedFile=null){
        m.CheckPolicy();var nodes=SubscriptionNodes(m);
        string tag=LocalHeader(m),prefix="YZ",group="海外",head="",tail="",old="",groups="";
        if(previous!=null){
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
            Check(group!=HfGroup&&group!=OtherGroup,"原主出口与内置策略组重名，未覆盖。");
            groups=old.Substring(names[0].Index);
        }
        bool full=previous==null||replace;
        bool external=linkedFile!=null&&ExternalHf(linkedFile,group,full?HasOther(m):groups.Contains("name: "+OtherGroup));
        if(full){
            Check(!external||m.RouteMode==0&&!m.DisableHf,"现有 Clash 扩展控制 HF 下载。请保留智能省流和下载组，或先在 Clash 中移除该扩展。");
            head=tag+prefix+"\n"+Header(7890).Replace("\r\n","\n").Replace("proxies:\n","")+Preferences;
            tail=PolicyTail(m,group);
            // The extension prepends both HF rules; the standalone file must
            // remain valid and fail direct if separated from the extension.
            if(external)tail=tail.Replace("DOMAIN-SUFFIX,hf.co,"+HfGroup+"\n","DOMAIN-SUFFIX,hf.co,DIRECT\n");
        }
        var aliases=new List<string>();
        var buf=new StringBuilder(head+BeginNodes+"proxies:\n");
        var assigned=new Dictionary<string,string>();
        var reserved=new HashSet<string>();
        if(previous!=null){
            // Preserve existing labels by stable identity. Older profiles have only
            // protocol and port. Never give a removed label to a different node.
            Check(old.StartsWith(BeginNodes+"proxies:\n"),"原节点区格式不支持，已保留订阅。");
            string region=old.Substring((BeginNodes+"proxies:\n").Length,old.Length-groups.Length-(BeginNodes+"proxies:\n").Length);
            var chunks=Regex.Split(region,@"(?m)^ {0,2}- name: ");
            Check(chunks.Length>1&&chunks[0]=="","无法识别原节点区，已保留原订阅。");
            foreach(var chunk in chunks.Skip(1)){
                string alias=chunk.Split('\n')[0];
                var label=Regex.Match(alias,@"\A"+Regex.Escape(prefix)+@"-(HY2|WireGuard|VLESS|AnyTLS|Shadowsocks)(?:-[0-9]+)*\z");
                var port=Regex.Match(chunk,@"(?m)^ {2,4}port: ([0-9]{1,5})$");
                var id=Regex.Match(chunk,@"(?m)^ {2,4}# yz-id ([0-9a-f]{32})$");
                Check(label.Success&&port.Success&&reserved.Add(alias)&&!Regex.IsMatch(chunk,@"(?m)^ {0,2}- "),
                    "节点区有自定义或重复节点，未覆盖。请先备份并核对手动修改。");
                var found=nodes.SingleOrDefault(x=>x.Label==label.Groups[1].Value&&
                    (id.Success?x.Id==id.Groups[1].Value:x.Port.ToString()==port.Groups[1].Value));
                // A reclaimed import changes local identity. Require the same pinned server.
                if(found==null&&id.Success)found=nodes.SingleOrDefault(x=>x.DeploymentId!=""&&
                    x.Label==label.Groups[1].Value&&x.Port.ToString()==port.Groups[1].Value&&
                    !String.IsNullOrEmpty(x.Pin)&&Regex.IsMatch(chunk,@"(?m)^ {2,4}fingerprint: '?"+Regex.Escape(x.Pin)+@"'?$"));
                if(found!=null){
                    Check(!assigned.ContainsKey(found.Id),"旧订阅中有重复节点，请核对后重试。");
                    assigned.Add(found.Id,alias);
                }
            }
        }
        foreach(var n in nodes){
            string alias;
            if(!assigned.TryGetValue(n.Id,out alias)){
                string basic=prefix+"-"+n.Label;
                alias=basic;
                if(!reserved.Add(alias)){
                    alias=basic+"-"+n.Port;
                    for(int i=2;!reserved.Add(alias);i++)alias=basic+"-"+n.Port+"-"+i;
                }
            }
            aliases.Add(alias);
            buf.Append(LocalEntry(n,alias,old).Replace("\r\n","\n")).Append("    # yz-id "+n.Id+"\n");
        }
        if(full)groups=PolicyGroup(group,aliases,m,external);
        else{
            // Update exactly one managed membership list. Keep the user's
            // selection strategy, other groups, DNS and routing verbatim.
            var member=Regex.Match(groups,@"\Aproxy-groups:\n  - name: [^\n]+\n    type: (?:select|fallback|url-test)\n    proxies: \[([^\n\]]+)\]\n");
            Check(member.Success,"无法安全识别主出口，已保留原订阅。");
            var slot=member.Groups[1];
            var rest=groups.Remove(slot.Index,slot.Length);
            foreach(Match a in Regex.Matches(old,@"(?m)^ *(?:- )?name: ("+Regex.Escape(prefix)+@"-[a-zA-Z0-9-]+)$")){
                string name=a.Groups[1].Value;
                Check(aliases.Contains(name)||!(head+tail+rest).Contains(name),"原规则或策略组仍引用 "+name+"，已保留原订阅。");
            }
            groups=rest.Insert(slot.Index,String.Join(", ",aliases));
        }
        Check(!external||!groups.Contains("name: "+HfGroup),"订阅与扩展中的 HF 下载组重复，请使用更新完整配置。");
        int otherCount=Regex.Matches(groups,@"(?m)^  - name: "+OtherGroup+"$").Count;
        Check(otherCount<=1&&(!tail.Contains("MATCH,"+OtherGroup+"\n")||otherCount==1),
            "其他网站组重复或缺失，已保留原文件。");
        var result=buf.Append(groups+EndNodes+tail).ToString();
        Check(Regex.Matches(result,@"(?m)^rules:\s*$").Count==1&&Regex.IsMatch(tail,@"(?m)^ *- MATCH,[^\n]+$")&&
              Regex.Matches(groups,@"(?m)^  - name: "+HfGroup+"$").Count<=1&&
              (!tail.Contains(","+HfGroup+"\n")||external||groups.Contains("name: "+HfGroup)),"订阅的规则或下载组不完整，已保留原文件。");
        Check(Encoding.UTF8.GetByteCount(result)<=2097152,"更新后的订阅超过 2 MB，未写入。");
        return result;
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
            string next=Engine.LocalProfile(m,new UTF8Encoding(false,true).GetString(old).TrimStart('\uFEFF'),false,file);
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
        string next=Engine.LocalProfile(m,old==null?null:new UTF8Encoding(false,true).GetString(old).TrimStart('\uFEFF'),replace,linked?file:null);
        string summary=String.Join("\n",nodes.Select(n=>n.Label+"  "+n.Net+" "+n.Port+(n.External==null?"  云栈部署":"  已导入")));
        string note=linked?"只更新节点和主出口成员，保留本地策略组、DNS 和规则。更新后请在 Clash 中重新载入该订阅。":
            "尚未检测到已关联的 Clash 本地订阅。首次使用时只需导入一次此文件。已有其他订阅时请先核对，避免重复导入。";
        if(replace)note="将重新生成完整本地文件，替换原有 DNS、规则和组策略，保留主出口名称及 Clash 扩展。原文件会加密备份。";
        if(linked&&Engine.ExternalHf(file,Regex.Match(next,@"proxy-groups:\n  - name: ([^\n]+)").Groups[1].Value))note+="\n已识别 Clash 的 HF 下载扩展，将继续使用现有开关。";
        if(!Ask("整机订阅 · "+m.Name,summary+"\n\n"+note+"\n仅包含已选的可用节点，原列表将被替换。文件含明文凭据，请勿分享。\n\n"+file))return;
        Engine.SaveLocal(file,old,next);
        history.Log(m.Id,"整机订阅 · "+nodes.Count+" 个节点");
        if(linked)MessageBox.Show("已更新原订阅。请在 Clash 中重新载入该配置，无需再次导入。","云栈");
        else System.Diagnostics.Process.Start("explorer.exe","/select,\""+file+"\"");
    }
}
}
