using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace YunZhan {
// One random, non-file-backed exchange per SSH process. Only encrypted
// responses cross the helper boundary. Nothing goes into argv or the profile.
internal sealed class LoginMemory:IDisposable {
    const int Capacity=8192,Header=16;
    const byte Empty=0,Offered=1,Used=2,Remember=3;
    static readonly Dictionary<string,byte[]> cache=new Dictionary<string,byte[]>();
    static int epoch;
    readonly int generation;
    readonly string scope;
    readonly byte[] previous;
    readonly MemoryMappedFile map;
    internal readonly bool Cached;
    static string Scope(Machine m){
        string id=m.Kind=="hy2"?m.Id:m.Owner;
        return String.Join("\n",id,m.Host,m.Ssh.ToString(),m.Lightsail?"admin":"root",m.LoginMode,m.KeyFile,m.InlineKey);
    }
    internal static bool Has(Machine m){lock(cache)return cache.ContainsKey(Scope(m));}
    static void Remove(string id){
        byte[] old;
        if(cache.TryGetValue(id,out old)){Array.Clear(old,0,old.Length);cache.Remove(id);}
    }
    internal static void Forget(Machine m=null){
        lock(cache){
            epoch++;
            if(m==null){foreach(var v in cache.Values)Array.Clear(v,0,v.Length);cache.Clear();}
            else Remove(Scope(m));
        }
    }
    internal LoginMemory(Machine m,string channel,bool silent){
        scope=Scope(m);
        lock(cache){
            generation=epoch;
            Cached=cache.TryGetValue(scope,out previous);
            if(silent&&!Cached)return;
            var security=new MemoryMappedFileSecurity();
            using(var user=WindowsIdentity.GetCurrent()){
                security.SetAccessRuleProtection(true,false);
                security.AddAccessRule(new AccessRule<MemoryMappedFileRights>(user.User,MemoryMappedFileRights.FullControl,AccessControlType.Allow));
            }
            map=MemoryMappedFile.CreateNew(channel+"-login",Capacity,MemoryMappedFileAccess.ReadWrite,
                MemoryMappedFileOptions.None,security,HandleInheritability.None);
            using(var view=map.CreateViewAccessor()){
                view.Write(1,silent);
                if(Cached)Write(view,previous,Offered);
            }
        }
    }
    // The first byte distinguishes a server password from a private-key passphrase.
    static void Write(MemoryMappedViewAccessor view,byte[] blob,byte state){
        Engine.Check(blob.Length<=Capacity-Header,"登录信息过长。");
        view.WriteArray(Header,blob,0,blob.Length);
        view.Write(4,blob.Length);
        view.Write(0,state);
    }
    static byte[] Read(MemoryMappedViewAccessor view){
        int n=view.ReadInt32(4);
        Engine.Check(n>1&&n<=Capacity-Header,"登录信息无效。");
        var blob=new byte[n];view.ReadArray(Header,blob,0,n);
        return blob;
    }
    internal static byte[] Take(string channel,bool key,out bool silent){
        using(var shared=MemoryMappedFile.OpenExisting(channel+"-login",MemoryMappedFileRights.ReadWrite))
        using(var view=shared.CreateViewAccessor()){
            silent=view.ReadBoolean(1);
            // A new challenge before a receipt supersedes the previous answer.
            if(view.ReadByte(0)==Remember)view.Write(0,Empty);
            if(view.ReadByte(0)!=Offered||view.ReadByte(Header)!=(key?1:2))return null;
            view.Write(0,Used);
            var blob=Read(view);
            var enc=new byte[blob.Length-1];Buffer.BlockCopy(blob,1,enc,0,enc.Length);
            return ProtectedData.Unprotect(enc,null,DataProtectionScope.CurrentUser);
        }
    }
    internal static void Offer(string channel,bool key,byte[] response){
        var enc=ProtectedData.Protect(response,null,DataProtectionScope.CurrentUser);
        var blob=new byte[enc.Length+1];blob[0]=(byte)(key?1:2);
        Buffer.BlockCopy(enc,0,blob,1,enc.Length);
        using(var shared=MemoryMappedFile.OpenExisting(channel+"-login",MemoryMappedFileRights.ReadWrite))
        using(var view=shared.CreateViewAccessor())Write(view,blob,Remember);
    }
    bool done;
    internal void Finish(bool authenticated){
        if(done||map==null)return;
        done=true;
        using(var view=map.CreateViewAccessor()){
            byte state=view.ReadByte(0);
            lock(cache){
                if(generation!=epoch)return;
                byte[] now;cache.TryGetValue(scope,out now);
                if(!Object.ReferenceEquals(now,previous))return;
                if(state==Remember&&authenticated){Remove(scope);cache[scope]=Read(view);}
                else if(!authenticated&&(state==Used||state==Remember))Remove(scope);
            }
        }
    }
    public void Dispose(){
        if(map==null)return;
        try{Finish(false);}finally{map.Dispose();}
    }
}
}
