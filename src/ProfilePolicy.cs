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
    public bool IncludeWireGuard;
    public List<string> ExcludedClients=new List<string>();
    internal bool Included(Machine n){
        return (n.Kind!="wg"||IncludeWireGuard)&&!ExcludedClients.Contains(n.Id);
    }
    internal void CheckPolicy(){
        Engine.Check(RouteMode>=0&&RouteMode<=2&&SelectionMode>=0&&SelectionMode<=2&&
            ExcludedClients!=null&&ExcludedClients.Count<=128&&ExcludedClients.All(i=>Regex.IsMatch(i??"",@"\A[a-f0-9]{32}\z")),
            "订阅设置无效，请核对档案。");
        Engine.Check(RuleTemplate!=null&&RuleTemplate.Length<=65536&&(RouteMode!=2||RuleTemplate!=""),"请先导入分流模板。");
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
                    int.TryParse(parts[1],out bits)&&bits>=0&&bits<=(v6?128:32),"无效的 IP 网段。");
            }
            if(fields[i]!="DIRECT"&&fields[i]!="REJECT"){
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
    static string PolicyGroup(string name,List<string> aliases,int mode){
        var kind=new[]{"select","fallback","url-test"}[mode];
        return "proxy-groups:\n  - name: "+name+"\n    type: "+kind+"\n    proxies: ["+
            String.Join(", ",aliases)+"]\n"+(mode==0?"":"    url: https://www.gstatic.com/generate_204\n    interval: 300\n    lazy: false\n"+
            (mode==2?"    tolerance: 50\n":""));
    }
    static string PolicyTail(int route,string custom){
        const string dns=@"dns:
  enable: true
  ipv6: false
  enhanced-mode: fake-ip
  fake-ip-range: 198.18.0.1/16
  fake-ip-filter: ['*.lan', '*.local', 'localhost', '+.msftconnecttest.com', '+.msftncsi.com', 'time.*.com', 'ntp.*.com']
  default-nameserver: ['https://223.5.5.5/dns-query', 'system']
  proxy-server-nameserver: ['https://223.5.5.5/dns-query', 'system']
  nameserver: ['https://1.1.1.1/dns-query#海外', 'https://8.8.8.8/dns-query#海外']
  direct-nameserver: ['https://223.5.5.5/dns-query#DIRECT','system']
";
        var b=new StringBuilder(dns.Replace("\r",""));
        if(route==0)b.Append("  nameserver-policy:\n    'geosite:cn,private': ['https://223.5.5.5/dns-query#DIRECT','system']\n");
        b.Append("rules:\n");
        if(route==2)return b.Append(custom).ToString();
        b.Append("  - GEOSITE,private,DIRECT\n");
        foreach(string net in new[]{"127.0.0.0/8","10.0.0.0/8","172.16.0.0/12","192.168.0.0/16","169.254.0.0/16"})
            b.Append("  - IP-CIDR,"+net+",DIRECT,no-resolve\n");
        if(route==0){
            foreach(var domain in ("github.com githubusercontent.com githubassets.com github.io githubcopilot.com huggingface.co hf.co hf.space "+
                "openai.com chatgpt.com oaistatic.com oaiusercontent.com anthropic.com claude.ai claude.com "+
                "google.com googleapis.com gstatic.com googlevideo.com youtube.com youtu.be ytimg.com").Split(' '))
                b.Append("  - DOMAIN-SUFFIX,"+domain+",海外\n");
            foreach(var site in new[]{"google","youtube","openai","netflix","twitter","telegram","github"})
                b.Append("  - GEOSITE,"+site+",海外\n");
            b.Append("  - GEOSITE,CN,DIRECT\n  - GEOIP,CN,DIRECT,no-resolve\n");
        }
        return b.Append("  - MATCH,海外\n").ToString();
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
        return output.Append(PolicyGroup("海外",aliases,settings.SelectionMode)).Append(PolicyTail(settings.RouteMode,settings.RuleTemplate)).ToString();
    }
    const string Preferences="unified-delay: true\ntcp-concurrent: true\nprofile:\n  store-selected: true\n  store-fake-ip: true\n";
    internal static void CheckRefresh(Machine m,bool online=false){
        Check(!m.Instances(false).Any(n=>(!online||n.Kind!="wg")&&m.Included(n)&&(n.Pending||n.HasProfile&&!n.Ready))&&
            !m.Bindings.Any(b=>m.Included(b.Node.AsClient(m))&&!b.Running),"部分节点已停止或状态不明，已暂停同步。请核对或取消勾选。");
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
    Func<Machine> PolicyPanel(Machine root,Dictionary<Machine,CheckBox> selected){
        var route=Choice(root.RouteMode,"智能分流","全局代理 · 保留局域网","自定义规则");
        var strategy=Choice(root.SelectionMode,"手动选择","故障转移","自动测速");
        route.HorizontalAlignment=strategy.HorizontalAlignment=HorizontalAlignment.Stretch;
        var template=root.RuleTemplate;
        var hint=T(template==""?"可从 YAML 提取单出口 rules，不读取其中的节点。":"已载入 "+template.Count(c=>c=='\n')+" 条自定义规则",13,Muted);
        var load=Lite("选择 YAML",()=>{
            var d=new OpenFileDialog{Filter="Mihomo 配置|*.yaml;*.yml",RestoreDirectory=true};
            if(d.ShowDialog()!=true)return;
            Engine.Check(new FileInfo(d.FileName).Length<=2097152,"模板不能超过 2 MB。");
            template=Engine.ReadRules(File.ReadAllText(d.FileName,new UTF8Encoding(false,true)));
            route.SelectedIndex=2;hint.Text="已提取 "+template.Count(c=>c=='\n')+" 条规则，请核对来源。";
        });
        Func<Machine> draft=()=>{
            var copy=root.DeepCopy();copy.SelectionMode=strategy.SelectedIndex;copy.RouteMode=route.SelectedIndex;
            copy.RuleTemplate=template;copy.CheckPolicy();return copy;
        };
        Action save=()=>{
            Chosen(selected);
            var copy=draft();
            copy.ExcludedClients=root.ExcludedClients.Where(id=>!selected.Keys.Any(n=>n.Id==id))
                .Concat(selected.Where(p=>p.Value.IsChecked!=true).Select(p=>p.Key.Id)).Distinct().ToList();
            copy.IncludeWireGuard=selected.Any(p=>p.Key.Kind=="wg"&&p.Value.IsChecked==true);
            var before=root.DeepCopy();
            Action<Machine> apply=c=>{root.RouteMode=c.RouteMode;root.SelectionMode=c.SelectionMode;root.RuleTemplate=c.RuleTemplate;
                root.ExcludedClients=c.ExcludedClients;root.IncludeWireGuard=c.IncludeWireGuard;};
            apply(copy);try{Persist();}catch{apply(before);throw;}
            QueueFeed(root);
            subtitle.Text="已保存此服务器的订阅选项。更新原文件默认保留原分流。";
        };
        var mobile=Btn("导出 FlClash 文件",()=>{
            string data=Engine.ClientProfile(Chosen(selected),draft(),true);
            string path=Filename("传到手机后，在 FlClash 添加本地文件","FlClash-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".yaml","Mihomo 配置|*.yaml");
            if(path==null)return;
            Engine.Check(Path.GetExtension(path).ToLowerInvariant()==".yaml","请使用 .yaml 扩展名。");
            WriteProfiles(new[]{path},new[]{data});
            MessageBox.Show("请将文件安全传到手机，在 FlClash 的配置页添加文件，使用规则模式。含明文凭据，请勿分享。","云栈");
        });
        Add(Card(V(Row(Labeled("分流模板",route),Labeled("节点选择",strategy)),Pad(Actions(load,hint),0,8),
            T("自动策略每 5 分钟探测 gstatic。手机文件由客户端管理 VPN。整机更新使用已保存的选择。",12,Muted),
            Pad(Actions(mobile,Lite("保存订阅选项",save),Lite("更新整机订阅",()=>{save();SyncServer(root);}),
                Lite("替换本地模板",()=>{save();SyncServer(root,true);}),Lite("恢复上一版",()=>RollbackProfile(root))),0,12))),12);
        return draft;
    }
}
}
