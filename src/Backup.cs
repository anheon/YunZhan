using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Web.Script.Serialization;
namespace YunZhan {
public static partial class Engine {
    public static string Snapshots{get{return Path.Combine(Home,"snapshots");}}
    public static void Snapshot(List<Machine> nodes){
        if(nodes.Count==0)return;
        Directory.CreateDirectory(Snapshots);
        // Sequence survives restarts and clock changes. Older automatic snapshots
        // have only a local timestamp and sort before all sequenced ones.
        var format=System.Globalization.CultureInfo.InvariantCulture;
        var pattern=new System.Text.RegularExpressions.Regex(@"\A[0-9]{8}-[0-9]{6}-[0-9]{7}(?:-s([0-9]{12}))?\.yzbak\z");
        var previous=Directory.GetFiles(Snapshots,"*.yzbak")
            .Select(p=>new {Path=p,Match=pattern.Match(Path.GetFileName(p))})
            .Where(x=>x.Match.Success)
            .Select(x=>new {x.Path,Sequence=x.Match.Groups[1].Success?long.Parse(x.Match.Groups[1].Value,format):0L})
            .OrderByDescending(x=>x.Sequence).ThenByDescending(x=>x.Path,StringComparer.Ordinal).ToList();
        long next=previous.Count==0?1:previous[0].Sequence+1;
        Check(next<=999999999999L,"自动快照序号已达上限，请先手动备份。");
        string name=DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff",format)+"-s"+next.ToString("D12",format)+".yzbak";
        string current=Path.Combine(Snapshots,name);
        ExportBackup(current,nodes);
        Check(Read(current).Count==nodes.Count,"未能确认本次快照，请先手动备份。");
        foreach(var old in previous.Skip(24))File.Delete(old.Path);
    }
    // Authenticated portable archives. Verify before decrypting, never store passwords.
    static byte[] Transfer(byte[] input,string password,bool write){
        Check(password!=null&&password.Length>=12,"迁移密码至少 12 个字符。");
        var magic=Encoding.ASCII.GetBytes("YZPORT2\n");
        var salt=new byte[16];var iv=new byte[16];
        if(write){
            using(var rng=RandomNumberGenerator.Create()){rng.GetBytes(salt);rng.GetBytes(iv);}
        }else{
            Check(input.Length>=88&&input.Take(8).SequenceEqual(magic),"迁移文件格式不正确。");
            Array.Copy(input,8,salt,0,16);Array.Copy(input,24,iv,0,16);
        }
        using(var kdf=new Rfc2898DeriveBytes(password,salt,600000,HashAlgorithmName.SHA256))
        using(var aes=Aes.Create()){
            aes.Key=kdf.GetBytes(32);aes.IV=iv;aes.Mode=CipherMode.CBC;aes.Padding=PaddingMode.PKCS7;
            using(var mac=new HMACSHA256(kdf.GetBytes(32))){
                if(write){
                    using(var enc=aes.CreateEncryptor()){
                        byte[] blob=magic.Concat(salt).Concat(iv).Concat(enc.TransformFinalBlock(input,0,input.Length)).ToArray();
                        return blob.Concat(mac.ComputeHash(blob)).ToArray();
                    }
                }
                int length=input.Length-32;
                var tag=mac.ComputeHash(input,0,length);
                int mismatch=0;
                for(int i=0;i<32;i++)mismatch|=tag[i]^input[length+i];
                Check(mismatch==0,"密码错误或备份不完整。");
                using(var dec=aes.CreateDecryptor())return dec.TransformFinalBlock(input,40,length-40);
            }
        }
    }
    public static void Portable(string path,List<Machine> rows,string pass){
        ValidateRows(rows);
        Check(rows.Count>0&&!File.Exists(path)&&Path.GetExtension(path).ToLowerInvariant()==".yzport","请选择新的 .yzport 文件。");
        var bytes=Transfer(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(BackupRows(rows))),pass,true);
        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write))file.Write(bytes,0,bytes.Length);
    }
    public static List<Machine> ImportPortable(string path,string pass){
        Check(new FileInfo(path).Length<4194304,"备份过大。");
        var rows=new JavaScriptSerializer().Deserialize<List<Machine>>(Encoding.UTF8.GetString(Transfer(File.ReadAllBytes(path),pass,false)));
        ValidateRows(rows);
        foreach(var root in rows)root.MarkRestored();
        foreach(var root in rows)foreach(var n in root.Instances(false)){
            n.SshAuth=n.LoginMode;
            n.KeyFile=n.ProtectedKey=n.ParentKey="";n.Reopen();
        }
        return rows;
    }
}
}
