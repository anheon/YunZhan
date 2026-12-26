using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace YunZhan {
public partial class Machine {
    // Per-server preferences. Never embed an imported document or its credentials.
    public int RouteMode, SelectionMode;
    public string RuleTemplate="";
    public bool IncludeWireGuard, DisableDns, DisableHf;
    public string DirectSites="", ProxySites="";
    public List<string> ExcludedClients=new List<string>();
    internal bool Included(Machine n){
        return (n.Kind!="wg"||IncludeWireGuard)&&!ExcludedClients.Contains(n.Id);
    }
    internal void CheckPolicy(){
        Engine.Check(RouteMode>=0&&RouteMode<=2&&SelectionMode>=0&&SelectionMode<=2&&
            ExcludedClients!=null&&ExcludedClients.Count<=128&&ExcludedClients.All(i=>Regex.IsMatch(i??"",@"\A[a-f0-9]{32}\z")),
            "订阅设置无效，请核对档案。");
        Engine.Check(RuleTemplate!=null&&RuleTemplate.Length<=65536&&(RouteMode!=2||RuleTemplate!=""),"请先导入分流模板。");
        Engine.CheckDomains(this);
        if(RuleTemplate!="")Engine.Check(Engine.ReadRules("rules:\n"+RuleTemplate)==RuleTemplate,"分流规则无效。");
    }
}
public static partial class Engine {
    internal static string ReadRules(string yaml){
        // Select only flat Mihomo rules. Reject unknown actions rather than
        // guessing how multiple provider groups map to a single server.
        var lines=yaml.Replace("\r","").Split('\n');
        var starts=Enumerable.Range(0,lines.Length).Where(i=>Regex.IsMatch(lines[i],@"^rules: *(#.*)?$")).ToList();
        Check(starts.Count==1,"需要一段独立的 rules 列表。");
        var rows=new List<string>();string target=null;
        foreach(string raw in lines.Skip(starts[0]+1)){
            if(Regex.IsMatch(raw,@"^[a-zA-Z][\w-]*:"))break;
            var line=raw.Trim();
            if(line==""||line.StartsWith("#"))continue;
            Check(line.StartsWith("- ")&&rows.Count<1024,"仅支持每行一条的分流规则，最多 1024 条。");
            string rule=line.Substring(2).Split('#')[0].Trim();
            var fields=rule.Split(',').Select(s=>s.Trim()).ToArray();
            int i=fields[0]=="MATCH"?1:2;
            bool cidr=fields[0]=="IP-CIDR"||fields[0]=="IP-CIDR6";
            Check((fields.Length==i+1||(cidr||fields[0]=="GEOIP")&&fields.Length==i+2&&fields[i+1]=="no-resolve")&&
                (i==1||Regex.IsMatch(fields[0],@"\A(?:DOMAIN|DOMAIN-SUFFIX|DOMAIN-KEYWORD|GEOSITE|GEOIP|IP-CIDR6?)\z")&&
                Regex.IsMatch(fields[1],@"\A[a-zA-Z0-9._:/@-]{1,253}\z"))&&
                Regex.IsMatch(fields[i],@"\A[\p{L}0-9_-]{1,48}\z")&&(rows.Count==0||!rows.Last().StartsWith("  - MATCH,")),
                "不支持此规则。请使用域名、GEOSITE、GEOIP、IP-CIDR 和末尾的 MATCH。");
            if(cidr){
                var parts=fields[1].Split('/');System.Net.IPAddress ip;int bits;
                bool v6=fields[0]=="IP-CIDR6";
                Check(parts.Length==2&&System.Net.IPAddress.TryParse(parts[0],out ip)&&ip.GetAddressBytes().Length==(v6?16:4)&&
                    (v6?parts[0].Contains(":"):parts[0]==ip.ToString())&&Regex.IsMatch(parts[1],@"\A(?:0|[1-9][0-9]{0,2})\z")&&
                    int.TryParse(parts[1],out bits)&&bits>=0&&bits<=(v6?128:32),"无效的 IP 网段。");
            }
            if(fields[i]==HfGroup)Check(fields[0]=="DOMAIN-SUFFIX"&&fields[1]=="hf.co","HF 下载组仅支持 hf.co 后缀规则。");
            if(fields[i]==OtherGroup)Check(fields[0]=="MATCH","其他网站组只能用于末尾的 MATCH 规则。");
            if(fields[i]!="DIRECT"&&fields[i]!="REJECT"&&fields[i]!=HfGroup&&fields[i]!=OtherGroup){
                Check(target==null||target==fields[i],"请使用只有一个代理出口的模板。");
                target=fields[i];fields[i]="海外";
            }
            rows.Add("  - "+String.Join(",",fields));
        }
        Check(rows.Count>0&&rows.Last().StartsWith("  - MATCH,")&&target!=null,"需要一个代理出口和末尾 MATCH 规则。");
        string result=String.Join("\n",rows)+"\n";
        Check(result.Length<=65536,"规则段超过 64 KB。");
        return result;
    }
    internal const string HfGroup="HF模型下载", OtherGroup="其他网站";
    static bool HasOther(Machine m){
        return m.RouteMode==0||m.RouteMode==2&&m.RuleTemplate.EndsWith("  - MATCH,"+OtherGroup+"\n",StringComparison.Ordinal);
    }
    static string ManualGroup(string name,string main){
        return "  - name: "+name+"\n    type: select\n    proxies: [DIRECT, "+main+"]\n";
    }
    internal static List<string> Domains(string text){
        Check(text!=null&&text.Length<=8192,"每列网站例外最多 8192 个字符。");
        var domains=text.ToLowerInvariant().Split(new[]{'\r','\n',' ','\t',',','，'},StringSplitOptions.RemoveEmptyEntries)
            .Distinct().ToList();
        Check(domains.Count<=128,"每列最多 128 个不同的域名。");
        foreach(var site in domains)
            Check(Machine.DomainOK(site)&&!site.Contains("-."),"请填写纯域名，例如 example.org。不要填写网址、通配符、端口或 IP。");
        return domains;
    }
    internal static void CheckDomains(Machine m){
        var direct=Domains(m.DirectSites);
        var proxy=Domains(m.ProxySites);
        Check(!direct.Intersect(proxy).Any(),"同一个域名不能同时设为直连和代理。");
        if(m.RouteMode==0&&!m.DisableHf)
            Check(!direct.Concat(proxy).Any(s=>s=="hf.co"||s.EndsWith(".hf.co")||s=="hf-mirror.com"||s.EndsWith(".hf-mirror.com")),
                "HF 下载组已管理 hf.co 和 hf-mirror.com。请删除冲突的例外或关闭下载组。");
    }
    static bool HasHf(Machine m){
        return m.RouteMode==0?!m.DisableHf:m.RouteMode==2&&m.RuleTemplate.Contains(","+HfGroup+"\n");
    }
    static string PolicyGroup(string name,List<string> aliases,Machine m,bool external=false){
        var mode=m.SelectionMode;
        var kind=new[]{"select","fallback","url-test"}[mode];
        return "proxy-groups:\n  - name: "+name+"\n    type: "+kind+"\n    proxies: ["+
            String.Join(", ",aliases)+"]\n"+(mode==0?"":"    url: https://www.gstatic.com/generate_204\n    interval: 300\n    lazy: false\n"+
            (mode==2?"    tolerance: 50\n":""))+
            (HasHf(m)&&!external?ManualGroup(HfGroup,name):"")+
            (HasOther(m)?ManualGroup(OtherGroup,name):"");
    }
    const string ProxyDomains="gitlab.com gitlab.io github.com githubusercontent.com githubassets.com github.io githubcopilot.com ghcr.io "+
        "huggingface.co hf.space openai.com chatgpt.com oaistatic.com oaiusercontent.com anthropic.com claude.ai claude.com claudeusercontent.com "+
        "perplexity.ai pplx.ai copilot.microsoft.com gemini.google.com store.steampowered.com steamcommunity.com "+
        "docker.io docker.com dockerusercontent.com";
    // Explicit storefronts and console hosts. Do not proxy all S3, OCI storage or Cloudflare customer traffic.
    const string Storefronts="amazon.com amazon.ca amazon.com.mx amazon.com.br amazon.co.uk amazon.de amazon.fr amazon.it amazon.es "+
        "amazon.nl amazon.se amazon.pl amazon.com.be amazon.ie amazon.co.jp amazon.in amazon.sg amazon.com.au "+
        "amazon.ae amazon.sa amazon.eg amazon.com.tr amazon.co.za media-amazon.com ssl-images-amazon.com";
    const string CloudConsoles="aws.amazon.com console.aws signin.aws awsapps.com awsstatic.com "+
        "cloud.oracle.com login.oracle.com identity.oraclecloud.com auth.oraclecloud.com dash.cloudflare.com";
    const string DirectDomains="amazon.cn amazon.com.cn amazonaws.cn bing.com bing.net bingapis.com bingusercontent.com bingstatic.com msn.com microsoft.com microsoftonline.com "+
        "microsoftonline-p.com microsoft365.com office.com office.net office365.com outlook.com live.com live.net windows.com windowsupdate.com "+
        "microsoftedge.com onedrive.com 1drv.com 1drv.ms sharepoint.com sharepointonline.com msauth.net msauthimages.net "+
        "msftauth.net msftauthimages.net msftconnecttest.com msftncsi.com xbox.com xboxlive.com skype.com bilibili.com biliapi.net biliapi.com "+
        "bilivideo.com hdslb.com b23.tv msedge.net mzstatic.com apple.com.cn apple.com steamcontent.com steamserver.net steamstatic.com "+
        "steamusercontent.com download.epicgames.com download.jetbrains.com pypi.org pythonhosted.org npmjs.org npmjs.com "+
        "dl.google.com dl.l.google.com fonts.googleapis.com fonts.gstatic.com connectivitycheck.gstatic.com";
    const string ProxySites="google,youtube,openai,github,telegram,twitter,netflix";
    static string Routing(Machine m){
        var b=new StringBuilder("  - GEOSITE,private,DIRECT\n");
        foreach(string net in new[]{"127.0.0.0/8","10.0.0.0/8","172.16.0.0/12","192.168.0.0/16","169.254.0.0/16"})
            b.Append("  - IP-CIDR,"+net+",DIRECT,no-resolve\n");
        var direct=new HashSet<string>(Domains(m.DirectSites));
        foreach(var site in direct.Concat(Domains(m.ProxySites)).OrderByDescending(s=>s.Length).ThenBy(s=>s,StringComparer.Ordinal))
            b.Append("  - DOMAIN-SUFFIX,"+site+","+(direct.Contains(site)?"DIRECT":"海外")+"\n");
        if(m.RouteMode==2)return b.Append(m.RuleTemplate).ToString();
        if(m.RouteMode==1)return b.Append("  - MATCH,海外\n").ToString();
        b.Append("  - DOMAIN-SUFFIX,hf-mirror.com,DIRECT\n  - DOMAIN-SUFFIX,hf.co,"+(HasHf(m)?HfGroup:"DIRECT")+"\n");
        foreach(var domain in (Storefronts+" "+CloudConsoles+" "+ProxyDomains).Split(' '))b.Append("  - DOMAIN-SUFFIX,"+domain+",海外\n");
        foreach(var domain in DirectDomains.Split(' '))b.Append("  - DOMAIN-SUFFIX,"+domain+",DIRECT\n");
        b.Append("  - GEOSITE,google-cn,DIRECT\n  - GEOSITE,apple-cn,DIRECT\n");
        foreach(var site in ProxySites.Split(','))b.Append("  - GEOSITE,"+site+",海外\n");
        return b.Append("  - GEOSITE,CN,DIRECT\n  - GEOSITE,gfw,海外\n  - GEOIP,CN,DIRECT,no-resolve\n  - MATCH,"+OtherGroup+"\n").ToString();
    }
    static string PolicyTail(Machine m,string main="海外"){
        var rules=Routing(m);
        var b=new StringBuilder();
        if(!m.DisableDns){
            const string local="['https://223.5.5.5/dns-query#DIRECT', 'https://doh.pub/dns-query#DIRECT']";
            string abroad="['https://1.1.1.1/dns-query#"+main+"', 'https://8.8.8.8/dns-query#"+main+"']";
            bool direct=HasOther(m)||m.RouteMode==2&&m.RuleTemplate.EndsWith("MATCH,DIRECT\n",StringComparison.Ordinal);
            b.Append(@"dns:
  enable: true
  ipv6: false
  enhanced-mode: fake-ip
  fake-ip-range: 198.18.0.1/16
  fake-ip-filter: ['+.lan', '+.local', 'localhost', '+.home.arpa', '+.msftconnecttest.com', '+.msftncsi.com', 'captive.apple.com', 'connectivitycheck.gstatic.com', 'connectivitycheck.android.com', 'time.*.com', 'ntp.*.com', '+.pool.ntp.org']
  default-nameserver: ['https://223.5.5.5/dns-query', 'system']
  proxy-server-nameserver: ['https://223.5.5.5/dns-query#DIRECT', 'system']
".Replace("\r",""));
            b.Append("  nameserver: "+(direct?local:abroad)+"\n  direct-nameserver: "+local+"\n  direct-nameserver-follow-policy: true\n  nameserver-policy:\n");
            b.Append("    'geosite:private': ['system']\n");
            if(m.RouteMode==0){
                b.Append("    'geosite:cn,google-cn,apple-cn': "+local+"\n    'geosite:"+ProxySites+",gfw': "+abroad+"\n");
            }
            // Mirror the first matching suffix in DNS, including exceptions to broad service lists.
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var suffixes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var line in rules.Split('\n')){
                var fields=line.Trim().Split(',');
                if(fields.Length!=3||fields[0]!="- DOMAIN-SUFFIX"&&fields[0]!="- DOMAIN"||!Machine.DomainOK(fields[1].ToLowerInvariant()))continue;
                string domain=(fields[0]=="- DOMAIN"?"":"+.")+fields[1];
                if(!seen.Add(domain))continue;
                string servers=fields[2]=="海外"?abroad:local;
                // DNS favours a specific hostname, routing favours the first match.
                for(string part=fields[1];part.Contains(".");part=part.Substring(part.IndexOf('.')+1)){
                    string prior;
                    if(suffixes.TryGetValue(part,out prior)){servers=prior;break;}
                }
                if(fields[0]=="- DOMAIN-SUFFIX")suffixes[fields[1]]=servers;
                b.Append("    '"+domain+"': "+servers+"\n");
            }
        }
        return b.Append("rules:\n").Append(rules.Replace(",海外\n",","+main+"\n").Replace(",海外,no-resolve\n",","+main+",no-resolve\n")).ToString();
    }
    internal static string ClientProfile(IEnumerable<Machine> chosen,Machine settings,bool mobile){
        var list=chosen.ToList();
        Check(list.Count>0,"请至少勾选一个节点。");
        settings.CheckPolicy();
        var output=new StringBuilder(mobile?"mode: rule\nipv6: false\n":Header(7890).Replace("\r","").Replace("proxies:\n",""));
        output.Append(Preferences+"proxies:\n");
        var aliases=new List<string>();
        foreach(var n in list){
            var alias="YZ-"+(aliases.Count+1)+"-"+n.Label;
            aliases.Add(alias);output.Append(Entry(n,alias).Replace("\r",""));
        }
        return output.Append(PolicyGroup("海外",aliases,settings)).Append(PolicyTail(settings)).ToString();
    }
    const string Preferences="unified-delay: true\ntcp-concurrent: true\nprofile:\n  store-selected: true\n  store-fake-ip: true\n";
    internal static IEnumerable<Machine> Unavailable(Machine m){
        return m.Instances(false).Where(n=>n.InUse&&(!n.Ready||n.Pending||n.Missing))
            .Concat(m.Bindings.Where(b=>!b.Running).Select(b=>b.Node.AsClient(m)));
    }
    internal static void CheckRefresh(Machine m,bool online=false){
        bool blocked=m.Instances(false).Any(n=>(!online||n.Kind!="wg")&&m.Included(n)&&
            !n.MonitorMode&&(n.Pending||n.Missing||n.HasProfile&&!n.Ready&&n.State!="已停止"))||
            m.Bindings.Any(b=>m.Included(b.Node.AsClient(m))&&(b.Unverified||b.Failed));
        Check(!blocked,"部分节点状态不明。请检查或在订阅管理中排除后保存。");
    }
    internal static byte[] PreviousProfile(Machine m,string path){
        var file=Path.Combine(Home,"subscriptions",Path.GetFileName(path)+".previous.dpapi");
        LocalPath(file);Check(File.Exists(file),"没有上一次更新的备份。");
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
        Check(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').StartsWith(LocalHeader(m),StringComparison.Ordinal),"备份与服务器不符。");
        return bytes;
    }
}
public partial class Shell {
    void RollbackProfile(Machine m){
        var path=Engine.LocalTarget(m,VergeProfiles);
        var now=File.ReadAllBytes(path);
        var old=Engine.PreviousProfile(m,path);
        if(!Ask("恢复本地订阅","将恢复上一次更新前的文件。旧节点密码可能已失效。恢复后请重新载入。\n"+path))return;
        Engine.SaveLocal(path,now,new UTF8Encoding(false,true).GetString(old));
        subtitle.Text="已恢复上一版，请在 Clash 重新载入。";
    }
    static string VergeProfiles {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "io.github.clash-verge-rev.clash-verge-rev","profiles");}}
    static TextBox SiteField(string domains){
        var text=Field(domains,8192);
        text.AcceptsReturn=true;text.Height=105;text.VerticalContentAlignment=VerticalAlignment.Top;
        text.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;text.TextWrapping=TextWrapping.Wrap;
        return text;
    }
    Func<Machine> PolicyPanel(Machine root,Dictionary<Machine,CheckBox> selected){
        var route=Choice(root.RouteMode,"智能省流","全局代理 · 保留局域网","自定义规则");
        var unavailable=Engine.Unavailable(root).Select(n=>new {
            Node=n,Exclude=Option("排除 "+n.Label+" "+n.Port+"（当前不可用）",!root.Included(n))
        }).ToList();
        if(unavailable.Count>0){
            var options=V(T("已停止和仅监控的节点暂不发布。状态不明的节点需先检查，或勾选排除并保存。",13,Muted));
            foreach(var u in unavailable)options.Children.Add(Pad(u.Exclude,0,6));
            Add(Card(options),10);
        }
        var strategy=Choice(root.SelectionMode,"手动选择","故障转移","自动测速");
        route.HorizontalAlignment=strategy.HorizontalAlignment=HorizontalAlignment.Stretch;
        var dns=Option("智能 DNS",!root.DisableDns);
        var hf=Option("HF 模型下载组",!root.DisableHf);
        var direct=SiteField(root.DirectSites);var proxy=SiteField(root.ProxySites);
        var exceptions=new Expander{Header="网站例外管理",FontSize=14,Foreground=B(Ink),
            Content=V(Pad(T("每行一个域名，包含其子域名。更具体的域名优先，局域网始终直连。",13,Muted),0,9),
                Row(Labeled("强制直连",direct),Labeled("强制代理",proxy)))};
        var template=root.RuleTemplate;
        var hint=T(template==""?"仅提取规则，不导入文件中的节点。":"已载入 "+template.Count(c=>c=='\n')+" 条规则",13,Muted);
        var load=Lite("选择 YAML",()=>{
            var d=new OpenFileDialog{Filter="Mihomo 配置|*.yaml;*.yml",RestoreDirectory=true};
            if(d.ShowDialog()!=true)return;
            Engine.Check(new FileInfo(d.FileName).Length<=2097152,"模板不能超过 2 MB。");
            template=Engine.ReadRules(File.ReadAllText(d.FileName,new UTF8Encoding(false,true)));
            hint.Text="已提取 "+template.Count(c=>c=='\n')+" 条规则，请核对来源。";
        });
        var custom=Actions(load,hint);
        var intro=T("",13,Muted);
        Action explain=()=>{
            bool smart=route.SelectedIndex==0;
            hf.Visibility=smart?Visibility.Visible:Visibility.Collapsed;
            custom.Visibility=route.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;
            intro.Text=smart?"「其他网站」默认直连，可在客户端切换到主出口。国内网站和 HF 下载独立分流。":
                route.SelectedIndex==1?"除内网和网站例外外，其余流量均使用代理，包括模型下载。":"保留模板的最终规则，支持主出口、HF模型下载和其他网站组。";
        };
        explain();route.SelectionChanged+=delegate{explain();};
        Func<Machine> draft=()=>{
            var copy=root.DeepCopy();copy.SelectionMode=strategy.SelectedIndex;copy.RouteMode=route.SelectedIndex;
            copy.DisableDns=dns.IsChecked!=true;copy.DisableHf=hf.IsChecked!=true;
            copy.DirectSites=String.Join("\n",Engine.Domains(direct.Text));copy.ProxySites=String.Join("\n",Engine.Domains(proxy.Text));
            copy.RuleTemplate=template;copy.CheckPolicy();
            copy.ExcludedClients=root.ExcludedClients.Where(id=>!selected.Keys.Any(n=>n.Id==id))
                .Concat(selected.Where(p=>p.Value.IsChecked!=true).Select(p=>p.Key.Id)).Distinct().ToList();
            foreach(var u in unavailable){
                copy.ExcludedClients.RemoveAll(id=>id==u.Node.Id);
                if(u.Exclude.IsChecked==true)copy.ExcludedClients.Add(u.Node.Id);
            }
            if(selected.Any(p=>p.Key.Kind=="wg"))copy.IncludeWireGuard=selected.Any(p=>p.Key.Kind=="wg"&&p.Value.IsChecked==true);
            return copy;
        };
        Action save=()=>{
            Chosen(selected);
            var copy=draft();
            var before=root.DeepCopy();
            Action<Machine> apply=c=>{root.RouteMode=c.RouteMode;root.SelectionMode=c.SelectionMode;root.RuleTemplate=c.RuleTemplate;
                root.DirectSites=c.DirectSites;root.ProxySites=c.ProxySites;root.DisableDns=c.DisableDns;root.DisableHf=c.DisableHf;
                root.ExcludedClients=c.ExcludedClients;root.IncludeWireGuard=c.IncludeWireGuard;};
            apply(copy);try{Persist();}catch{apply(before);throw;}
            QueueFeed(root);
            subtitle.Text="已保存。要应用到本机已有订阅，请更新完整配置。";
        };
        Add(Card(V(Row(Labeled("分流模式",route),Labeled("节点选择",strategy)),Pad(intro,0,9),
            custom,Actions(dns,hf),Pad(exceptions,0,8),
            Actions(Btn("保存订阅选项",save),Lite("更新本机节点",()=>SyncServer(draft())),
                Lite("更新完整配置",()=>SyncServer(draft(),true)),Lite("恢复上一版",()=>RollbackProfile(root))),
            Pad(T("本机更新使用当前勾选。仅更新节点保留原策略组、DNS 和规则。自动同步与在线订阅使用已保存选项。",13,Muted),0,6))),12);
        return draft;
    }
}
}
