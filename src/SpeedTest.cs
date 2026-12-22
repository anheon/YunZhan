using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

namespace YunZhan {
internal sealed class SourceMismatch : InvalidOperationException {
    internal SourceMismatch():base("当前 SSH 来源与固定 IP 白名单不符。请先确认常用网络，再到协议管理选择「检查并修复」。"){}
}
public sealed class Score {
    public string Node,Title,When=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    public int Level,Cold=-1,Repeat=-1,Jitter=-1,Success;
    public double Speed;
    public bool DownloadFailed;
    public string Failure="";
    public string Rate(){return DownloadFailed?"下载未完成":Speed>0?Speed.ToString("0.00")+" MB/s":"—";}
    public string Summary(){
        if(!String.IsNullOrEmpty(Failure))return Failure;
        return "首次 "+Ms(Cold)+"    后续 "+Ms(Repeat)+"    抖动 "+Ms(Jitter)+"    成功 "+Success+"%    "+Rate();
    }
    static string Ms(int n){return n<0?"—":n+" ms";}
    public double Rank(){
        return Success*.5+Math.Min(25,Math.Log(1+Speed)*7)+25/(1+(Repeat<0?Cold:Repeat)/160.0);
    }
    static HttpWebRequest Request(string url, IWebProxy proxy){
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.Proxy=proxy;req.Timeout=15000;req.ReadWriteTimeout=15000;
        req.KeepAlive=false;req.AllowAutoRedirect=false;req.ConnectionGroupName=Guid.NewGuid().ToString("N");
        return req;
    }
    public static Score Measure(Machine m,IWebProxy proxy,Action<string> report,int level){
        var record=new Score{Node=m.Id,Title=m.Name+" / "+m.Label,Level=level};
        int count=new[]{3,5,9}[level];
        var times=new List<int>();
        for(int i=0;i<count;i++){
            var request=Request("https://www.cloudflare.com/cdn-cgi/trace",proxy);
            var watch=Stopwatch.StartNew();
            try{
                using(var resp=(HttpWebResponse)request.GetResponse())
                using(var reader=new StreamReader(resp.GetResponseStream(),Encoding.UTF8)){
                    Engine.Check(resp.StatusCode==HttpStatusCode.OK&&reader.ReadToEnd().Replace("\r","").Split('\n').Contains("ip="+m.Host),"出口地址不匹配，已中止测速。");
                }
                int elapsed=(int)watch.ElapsedMilliseconds;
                if(i==0)record.Cold=elapsed;else times.Add(elapsed);
                report("出口已核对   "+(i+1)+"/"+count+"   "+elapsed+" ms");
            }catch(WebException e){
                if(e.Response!=null)e.Response.Close();
                if(i==0&&Engine.SourceChanged(m,report))throw new SourceMismatch();
                report("第 "+(i+1)+" 次请求未完成");
            }
        }
        int successes=times.Count+(record.Cold>=0?1:0);
        Engine.Check(successes>0,"未能验证出口。请在协议管理中检查节点，核对云防火墙和当前网络。");
        record.Success=100*successes/count;
        if(times.Count>0)record.Repeat=(int)times.Average();
        if(times.Count>1)record.Jitter=(int)times.Skip(1).Select((x,i)=>Math.Abs(x-times[i])).Average();
        if(level==0)return record;
        int size=level==1?5000000:30000000;
        report("下载 "+size/1000000+" MB 样本");
        record.FinishDownload(()=>Download(size,proxy));
        return record;
    }
    // The exit checks are complete. A failed download must not discard them.
    internal void FinishDownload(Func<double> fetch){
        try{Speed=fetch();DownloadFailed=false;return;}
        catch(WebException ex){if(ex.Response!=null)ex.Response.Close();}
        catch(IOException){}
        catch(InvalidOperationException){}
        Speed=0;DownloadFailed=true;
    }
    static double Download(int size,IWebProxy proxy){
        var download=Request("https://speed.cloudflare.com/__down?bytes="+size,proxy);
        var timer=Stopwatch.StartNew();
        using(var resp=(HttpWebResponse)download.GetResponse())
        using(var s=resp.GetResponseStream()){
            Engine.Check(resp.StatusCode==HttpStatusCode.OK&&(resp.ContentLength==size||resp.ContentLength==-1),"测速响应异常。");
            var buf=new byte[65536];int total=0,n;
            while(total<size&&(n=s.Read(buf,0,buf.Length))>0){
                total+=n;Engine.Check(timer.Elapsed.TotalSeconds<100,"下载超时。");
            }
            Engine.Check(total==size,"下载未完整结束。");
        }
        return size/1e6/Math.Max(.001,timer.Elapsed.TotalSeconds);
    }
}
}
