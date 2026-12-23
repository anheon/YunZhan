using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace YunZhan {
public static partial class Engine {
    [StructLayout(LayoutKind.Sequential)]
    struct HandleInfo {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;
        public uint Volume,High,Low,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file,out HandleInfo info);

    static bool KeyPermissions(FileStream file,SecurityIdentifier user){
        var acl=file.GetAccessControl();
        var owner=(SecurityIdentifier)acl.GetOwner(typeof(SecurityIdentifier));
        Check(owner==user||owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)||
              owner.IsWellKnown(WellKnownSidType.LocalSystemSid),
              "私钥属于其他账号。请核实文件来源，使用当前账号拥有的私钥副本。");
        foreach(FileSystemAccessRule rule in acl.GetAccessRules(true,true,typeof(SecurityIdentifier))){
            if(rule.AccessControlType!=AccessControlType.Allow)continue;
            var sid=(SecurityIdentifier)rule.IdentityReference;
            if(sid!=user&&!sid.IsWellKnown(WellKnownSidType.LocalSystemSid)&&
               !sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid))return false;
        }
        return true;
    }
    // Inspect and repair using the same open file handle. No path-based ACL
    // writes, no ownership changes, and never change a linked or shared file.
    internal static bool CheckKeyFile(string path,Func<string,bool> confirm=null){
        Check(!String.IsNullOrWhiteSpace(path),"密钥登录必须选择私钥文件或手动输入私钥。");
        Check(System.Text.RegularExpressions.Regex.IsMatch(path,@"\A[A-Za-z]:\\[^:]+\z")&&
              !path.EndsWith(".pub",StringComparison.OrdinalIgnoreCase),"请选择本机 SSH 私钥文件，不能使用公钥。");
        path=Path.GetFullPath(path);
        var disk=new DriveInfo(Path.GetPathRoot(path));
        Check(disk.DriveType==DriveType.Fixed||disk.DriveType==DriveType.Removable,"请选择本地磁盘上的私钥。");
        Check(File.Exists(path),"未找到私钥或没有读取权限，请重新选择私钥文件。");
        for(string part=path;part!=null;part=Path.GetDirectoryName(part))
            Check((File.GetAttributes(part)&FileAttributes.ReparsePoint)==0,"请直接选择本机私钥文件，不能通过链接访问。");
        var rights=FileSystemRights.Read;
        if(confirm!=null)rights|=FileSystemRights.ChangePermissions;
        using(var file=new FileStream(path,FileMode.Open,rights,FileShare.Read,4096,FileOptions.None))
        using(var account=WindowsIdentity.GetCurrent()){
            Check(file.Length>0&&file.Length<=MaxKeyLength,"私钥文件为空或超过 64 KB。");
            using(var reader=new StreamReader(file,Encoding.ASCII,false,4096,true))
                NormalizeKey(reader.ReadToEnd());
            if(KeyPermissions(file,account.User))return true;
            if(confirm==null)return false;
            HandleInfo info;
            Check(GetFileInformationByHandle(file.SafeFileHandle,out info)&&info.Links==1&&
                  (info.Attributes&(uint)FileAttributes.ReparsePoint)==0,
                  "无法确认私钥是独立文件，已停止修复。请使用独立的本机私钥副本。");
            if(!confirm(path))return false;
            var acl=new FileSecurity();
            acl.SetAccessRuleProtection(true,false);
            acl.AddAccessRule(new FileSystemAccessRule(account.User,FileSystemRights.FullControl,AccessControlType.Allow));
            file.SetAccessControl(acl);
            Check(file.GetAccessControl().AreAccessRulesProtected&&KeyPermissions(file,account.User),
                  "无法确认修复结果，请在文件属性中核对安全权限。");
            return true;
        }
    }
}
}
