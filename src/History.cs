using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Text;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace YunZhan {
public class Preferences {
    public int Theme,Raw=1,Minute=30,Hour=180,Logs=90,Tests=180;
    public bool Auto,AutoUpdate;
    public Preferences Copy(){return (Preferences)MemberwiseClone();}
}
public class Sample {
    public long Rx,Tx,Up,At,Down,Sent,MemoryTotal,DiskTotal,DiskFree;
    [System.Web.Script.Serialization.ScriptIgnore] public ServiceList Listing;
    public int Cpu,Mem,Disk,Connections;
    public string Boot;
    public Dictionary<string,string> Units=new Dictionary<string,string>();
    public Dictionary<string,long> Bytes=new Dictionary<string,long>();
    public Dictionary<string,string> Run=new Dictionary<string,string>();
    public Dictionary<string,long> Memory=new Dictionary<string,long>(),Restarts=new Dictionary<string,long>();
    public long Delta=-1;
    public bool RateKnown;
    public static Sample Parse(IEnumerable<string> lines){
        var value=new Sample{At=History.Now};
        foreach(var line in lines){
            if(line.StartsWith("space:")){
                var f=line.Substring(6).Split(',');
                long mem,total,free;
                if(f.Length==3&&long.TryParse(f[0],out mem)&&long.TryParse(f[1],out total)&&long.TryParse(f[2],out free)
                        &&mem>0&&total>0&&free>=0&&free<=total){
                    value.MemoryTotal=mem;value.DiskTotal=total;value.DiskFree=free;
                }
            }else if(line.StartsWith("item:")||line.StartsWith("listing:")){
                if(value.Listing==null)value.Listing=new ServiceList();
                value.Listing.Append(line);
            }else if(line.StartsWith("unit:")){
                var f=line.Substring(5).Split(',');
                Engine.Check((f.Length==5||f.Length==7)&&Machine.Kinds.Contains(f[0]),"服务统计格式不正确");
                value.Units.Add(f[0],f[1]);
                if(f.Length==7){
                    long mem=long.Parse(f[5]),restarts=long.Parse(f[6]);
                    if(mem>=0)value.Memory.Add(f[0],mem);
                    if(restarts>=0)value.Restarts.Add(f[0],restarts);
                }
                long a=long.Parse(f[2]),b=long.Parse(f[3]);
                if(a>=0&&b>=0&&f[4].Length>0){
                    value.Run[f[0]]=f[4];value.Bytes[f[0]]=checked(a+b);
                }
            }else if(line.StartsWith("sample:")){
                var f=line.Substring(7).Split(',');
                Engine.Check(f.Length==8&&value.Boot==null,"监控数据格式不正确");
                value.Cpu=int.Parse(f[0]);value.Mem=int.Parse(f[1]);value.Disk=int.Parse(f[2]);
                value.Rx=long.Parse(f[3]);value.Tx=long.Parse(f[4]);value.Up=long.Parse(f[5]);
                value.Connections=int.Parse(f[6]);value.Boot=f[7];
                Engine.Check(new[]{value.Cpu,value.Mem,value.Disk}.All(v=>v>=0&&v<=100)
                    &&value.Rx>=0&&value.Tx>=0&&value.Up>=0&&value.Connections>=0,"监控数据超出范围");
            }
        }
        Engine.Check(!String.IsNullOrEmpty(value.Boot)&&value.Units.Count==4,"监控回执不完整。");
        return value;
    }
}
public class History:IDisposable {
    const string Lib="winsqlite3.dll";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Callback(IntPtr arg,int count,IntPtr values,IntPtr labels);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int sqlite3_open16(string path,out IntPtr db);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_exec(IntPtr db,byte[] sql,Callback callback,IntPtr arg,IntPtr error);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_get_autocommit(IntPtr db);
    IntPtr db;
    bool memory;
    public static long Now{get{return DateTimeOffset.UtcNow.ToUnixTimeSeconds();}}
    public static string Local(long t){return DateTimeOffset.FromUnixTimeSeconds(t).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");}
    public History(bool demo=false){
        memory=demo;
        Open();
    }
    void Open(){
        if(!memory)Directory.CreateDirectory(Engine.Home);
        try{
          Engine.Check(sqlite3_open16(memory?":memory:":Path.Combine(Engine.Home,"history.db"),out db)==0,"无法打开历史数据库。");
          Query(@"PRAGMA busy_timeout=3000;
          CREATE TABLE IF NOT EXISTS events(t INTEGER,k TEXT,id TEXT,data TEXT);
          CREATE INDEX IF NOT EXISTS search ON events(k,id,t);
          CREATE INDEX IF NOT EXISTS event_order ON events(k);
          CREATE TABLE IF NOT EXISTS trend(id TEXT,step INTEGER,t INTEGER,c INTEGER,m INTEGER,d INTEGER,n INTEGER,rx INTEGER,tx INTEGER,PRIMARY KEY(id,step,t));
          CREATE TABLE IF NOT EXISTS gaps(id TEXT,day TEXT,PRIMARY KEY(id,day));
          CREATE TABLE IF NOT EXISTS usage(id TEXT,day TEXT,bytes INTEGER,PRIMARY KEY(id,day));");
          // Legacy buckets have no independent count for valid rate observations.
          if(!Query("PRAGMA table_info(trend)").Any(r=>r[1]=="rates"))
              Query("ALTER TABLE trend ADD COLUMN rates INTEGER");
        }catch{Dispose();throw;}
    }
    public void Dispose(){if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;}}
    // SQL metadata is ASCII. User-provided content only enters as encrypted base64.
    static string Q(string s){return "'"+s.Replace("'","''")+"'";}
    List<string[]> Query(string sql){
        var rows=new List<string[]>();
        Callback callback=delegate(IntPtr a,int n,IntPtr vals,IntPtr labels){
            var row=new string[n];
            for(int i=0;i<n;i++)row[i]=Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(vals,i*IntPtr.Size));
            rows.Add(row);return 0;
        };
        Engine.Check(db!=IntPtr.Zero&&sqlite3_exec(db,Encoding.UTF8.GetBytes(sql+"\0"),callback,IntPtr.Zero,IntPtr.Zero)==0,"历史数据库操作失败，请检查磁盘空间。");
        return rows;
    }
    string Encode(object obj){
        var raw=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(obj));
        return Convert.ToBase64String(memory?raw:ProtectedData.Protect(raw,null,DataProtectionScope.CurrentUser));
    }
    T Decode<T>(string value){
        var raw=Convert.FromBase64String(value);
        return new JavaScriptSerializer().Deserialize<T>(Encoding.UTF8.GetString(memory?raw:ProtectedData.Unprotect(raw,null,DataProtectionScope.CurrentUser)));
    }
    public void Add(string kind,string id,object item){
        Query("INSERT INTO events VALUES("+Now+","+Q(kind)+","+Q(id)+","+Q(Encode(item))+")");
    }
    public List<T> Recent<T>(string kind,string id=null,int count=50){
        // The wall clock can go backwards. Events are inserted, never updated.
        return Query("SELECT data FROM events WHERE k="+Q(kind)+(id==null?"":" AND id="+Q(id))+" ORDER BY rowid DESC LIMIT "+count)
          .Select(r=>Decode<T>(r[0])).ToList();
    }
    internal List<Score> RecentTests(IEnumerable<string> nodeIds){
        var ids=nodeIds.Distinct().Select(Q).ToArray();
        if(ids.Length==0)return new List<Score>();
        return Query("SELECT data FROM events WHERE k='test' AND id IN ("+String.Join(",",ids)+") ORDER BY rowid DESC LIMIT 15")
            .Select(r=>Decode<Score>(r[0])).ToList();
    }
    public void Log(string id,string line){Add("log",id,Local(Now)+"   "+line);}
    void Transaction(Action action){
        Query("BEGIN IMMEDIATE");
        try{
            action();
            Query("COMMIT");
        }catch{
            // SQLITE_BUSY at COMMIT leaves the transaction open. Other errors
            // can already have rolled it back.
            if(sqlite3_get_autocommit(db)==0){
                try{Query("ROLLBACK");}
                catch{Dispose();if(!memory)Open();}
            }
            throw;
        }
    }
    public void Clear(){
        Transaction(()=>Query("DELETE FROM events WHERE k<>'prefs';DELETE FROM trend;DELETE FROM usage;DELETE FROM gaps;"));
        try{Query("VACUUM");}
        catch(InvalidOperationException ex){throw new InvalidOperationException("历史记录已清除，数据库压缩未完成。",ex);}
    }
    internal void SavePreferences(Preferences p){
        Transaction(()=>{Add("prefs","",p);Trim(p);});
    }
    public void Trim(Preferences p){
        Query("DELETE FROM events WHERE (k='log' AND t<"+(Now-p.Logs*86400L)+") OR (k='test' AND t<"+(Now-p.Tests*86400L)+") OR (k='version' AND t<"+(Now-p.Tests*86400L)+");"+
              "DELETE FROM events WHERE k='prefs' AND rowid<>(SELECT MAX(rowid) FROM events WHERE k='prefs');"+
              "DELETE FROM trend WHERE (step=1 AND t<"+(Now-p.Raw*86400L)+") OR (step=60 AND t<"+(Now-p.Minute*86400L)+") OR (step=3600 AND t<"+(Now-p.Hour*86400L)+");");
    }
    public Sample Last(string id){return Recent<Sample>("last",id,1).FirstOrDefault();}
    static string Day(long t){return Local(t).Substring(0,10);}
    internal static long DayStart(long t,TimeZoneInfo zone){
        var midnight=TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(t),zone).Date;
        // Some zones skip or repeat midnight. Use the first valid local instant.
        while(zone.IsInvalidTime(midnight))midnight=midnight.AddMinutes(1);
        var offset=zone.IsAmbiguousTime(midnight)?zone.GetAmbiguousTimeOffsets(midnight).Max():zone.GetUtcOffset(midnight);
        return new DateTimeOffset(midnight,offset).ToUnixTimeSeconds();
    }
    public void Record(string id,Sample s){
        var last=Last(id);
        long dt=last==null?0:s.At-last.At;
        if(last!=null&&dt==0)return;
        // After clock correction the first sample is a new counter baseline.
        if(dt<0)last=null;
        s.RateKnown=false;s.Down=0;s.Sent=0;s.Delta=-1;
        Transaction(()=>{
            if(last!=null&&last.Boot==s.Boot&&last.Rx<=s.Rx&&last.Tx<=s.Tx){
                var rx=s.Rx-last.Rx;var tx=s.Tx-last.Tx;
                if(dt<=600){s.RateKnown=true;s.Down=rx/dt;s.Sent=tx/dt;}
                if(Day(last.At).Substring(0,7)==Day(s.At).Substring(0,7)){
                    // Book cross-day increments once, on the observation date.
                    s.Delta=rx+tx;
                    Increment(id,s.At,s.Delta);
                    foreach(var k in s.Bytes.Keys)if(last.Bytes.ContainsKey(k)&&s.Run[k]==last.Run[k]&&s.Bytes[k]>=last.Bytes[k])
                        Increment(id+"-"+k,s.At,s.Bytes[k]-last.Bytes[k]);
                }
            }
            if(s.Delta<0)Query("INSERT OR IGNORE INTO gaps VALUES("+Q(id)+","+Q(Day(s.At))+")");
            foreach(int step in new[]{1,60,3600,86400}){
                long bucket=step==86400?DayStart(s.At,TimeZoneInfo.Local):s.At/step*step;
                // A repeated wall-clock second belongs to the new sample. Only
                // the longer intervals combine observations into averages.
                string update=step==1?
                    "c=excluded.c,m=excluded.m,d=excluded.d,n=1,rx=excluded.rx,tx=excluded.tx,rates=excluded.rates":
                    "c=c+excluded.c,m=m+excluded.m,d=d+excluded.d,rates=coalesce(rates,n)+excluded.rates,n=n+1,rx=rx+excluded.rx,tx=tx+excluded.tx";
                Query("INSERT INTO trend VALUES("+Q(id)+","+step+","+bucket+","+s.Cpu+","+s.Mem+","+s.Disk+",1,"+s.Down+","+s.Sent+","+(s.RateKnown?1:0)+") "+
                    "ON CONFLICT(id,step,t) DO UPDATE SET "+update);
            }
            Query("DELETE FROM events WHERE k='last' AND id="+Q(id));Add("last",id,s);
        });
    }
    void Increment(string id,long at,long bytes){
        Query("INSERT INTO usage VALUES("+Q(id)+","+Q(Day(at))+","+bytes+") ON CONFLICT(id,day) DO UPDATE SET bytes=bytes+excluded.bytes");
    }
    internal bool HasGap(string id){
        string day=Day(Now);
        return Query("SELECT 1 FROM gaps WHERE id="+Q(id)+" AND day BETWEEN "+Q(day.Substring(0,7)+"-01")+" AND "+Q(day)+" LIMIT 1").Count!=0;
    }
    public long Total(string id,bool month=false){
        string day=Day(Now);
        return long.Parse(Query("SELECT coalesce(sum(bytes),-1) FROM usage WHERE id="+Q(id)+" AND day BETWEEN "+Q(month?day.Substring(0,7)+"-01":day)+" AND "+Q(day))[0][0]);
    }
    public List<string[]> Series(string id,int step,int count,long? through=null){
        var rows=Query("SELECT t,c/n,m/n,d/n,rx/nullif(coalesce(rates,n),0),tx/nullif(coalesce(rates,n),0) FROM trend WHERE id="+Q(id)+" AND step="+step+(through.HasValue?" AND t<="+through.Value:"")+" ORDER BY t DESC LIMIT "+count);
        rows.Reverse();return rows;
    }
    public string Csv(){
        var result=new StringBuilder("server_id,time_local,interval_s,cpu_pct,memory_pct,disk_pct,rx_Bps,tx_Bps\n");
        foreach(var r in Query("SELECT id,t,step,c/n,m/n,d/n,rx/nullif(coalesce(rates,n),0),tx/nullif(coalesce(rates,n),0) FROM trend WHERE step>=60 ORDER BY t")){
            r[1]=Local(long.Parse(r[1]));result.AppendLine(String.Join(",",r));
        }
        result.AppendLine("\nid,day,observed_bytes");
        foreach(var r in Query("SELECT id,day,bytes FROM usage ORDER BY day"))result.AppendLine(String.Join(",",r));
        result.AppendLine("\nnode_id,time_local,mode,cold_ms,repeat_ms,jitter_ms,success_pct,MBps");
        foreach(var score in AllTests())
            result.AppendLine(String.Join(",",score.Node,score.When,score.Level,score.Cold,score.Repeat,score.Jitter,score.Success,score.DownloadFailed?"":score.Speed.ToString(CultureInfo.InvariantCulture)));
        return result.ToString();
    }
    IEnumerable<Score> AllTests(){
        // Read small batches without holding every decrypted score in memory.
        string before="";
        while(true){
            var rows=Query("SELECT rowid,data FROM events WHERE k='test'"+before+" ORDER BY rowid DESC LIMIT 512");
            foreach(var row in rows)yield return Decode<Score>(row[1]);
            if(rows.Count<512)yield break;
            before=" AND rowid<"+long.Parse(rows.Last()[0],CultureInfo.InvariantCulture);
        }
    }
}
}
