using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

#if PACKAGED
namespace Revelation;
#endif

// Работаем только с локальными NTFS. Не подменяем удаление по дескриптору удалением по пути.
internal static partial class Native
{
    const uint Attributes = 0x80, Read = 0x80000000, Delete = 0x10000;
    const uint Reparse = 0x00200000, Backup = 0x02000000;
    const uint Bad = 0x400 | 0x1000 | 0x4000 | 0x40000 | 0x400000 | 0x40; // reparse, offline, encrypted, recall, device
    const uint Special = Bad | 4 | 0x200;
    internal static bool Omit(uint attributes) => (attributes & Special) != 0;
    internal static bool BadFolder(uint attributes) => (attributes & Bad) != 0;
    [StructLayout(LayoutKind.Sequential)] struct Info
    {
        public uint Flags, Cr1, Cr2, Ac1, Ac2, Wr1, Wr2, Volume, High, Low, Links, IdHigh, IdLow;
    }
    [StructLayout(LayoutKind.Sequential)] struct Basic
    {
        public long Created, Access, Written, Changed;
        public uint Flags;
    }
    [StructLayout(LayoutKind.Sequential)] struct Standard
    {
        public long Allocated, Size;
        public uint Links;
        public byte Pending, Directory;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct Entry
    {
        internal uint Flags, C1,C2,A1,A2,W1,W2,Hi,Lo,Reserved1,Reserved2;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] internal string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=14)] internal string Short;
        internal bool IsFolder => (Flags & 16) != 0;
        internal long Length => ((long)Hi<<32) | Lo;
        internal long Time => ((long)W2<<32) | W1;
    }
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle h, out Info i);
    [DllImport("kernel32.dll", EntryPoint="GetFileInformationByHandleEx", SetLastError=true)]
    static extern bool GetBasic(SafeFileHandle h, int kind, out Basic data, int bytes);
    [DllImport("kernel32.dll", EntryPoint="GetFileInformationByHandleEx", SetLastError=true)]
    static extern bool GetStandard(SafeFileHandle h, int kind, out Standard data, int bytes);
    [DllImport("kernel32.dll", EntryPoint="GetFileInformationByHandleEx", SetLastError=true)]
    static extern bool GetStreams(SafeFileHandle h, int kind, [Out] byte[] data, int bytes);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder path, uint capacity, uint flags);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle h, int kind, ref byte disposition, int size);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr FindFirstFileExW(string pattern,int info,out Entry e,int search,IntPtr filter,int flags);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool FindNextFileW(IntPtr h, out Entry e);
    [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);

    static string Long(string path) => @"\\?\" + path;
    static Exception Error() => new Win32Exception(Marshal.GetLastWin32Error());
    internal static bool ValidPart(string s)
    {
        if (string.IsNullOrEmpty(s) || s.EndsWith(".") || s.EndsWith(" ")) return false;
        foreach(char c in s)
            if (c < 32 || c == ':' || c == '/' || c == '\\' || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) return false;
        return true;
    }
    internal static bool Local(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length<3 || path[1]!=':' || path[2]!='\\' ||
            !((path[0]>='A'&&path[0]<='Z')||(path[0]>='a'&&path[0]<='z'))) return false;
        foreach(var part in path.Substring(3).TrimEnd('\\').Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries))
            if (!ValidPart(part)) return false;
        var drive = new DriveInfo(path.Substring(0,3));
        return drive.DriveType == DriveType.Fixed && drive.DriveFormat == "NTFS";
    }
    internal static string Join(string directory,string name) => directory.EndsWith(@"\") ? directory+name : directory+@"\"+name;
    internal static string Parent(string path) => path.Substring(0,Math.Max(3,path.LastIndexOf('\\')));
    internal static string Leaf(string path) => path.Substring(path.LastIndexOf('\\')+1);
    internal static IEnumerable<Entry> List(string path)
    {
        Entry item;
        var handle=FindFirstFileExW(Long(Join(path,"*")),1,out item,0,IntPtr.Zero,2);
        if(handle==new IntPtr(-1))
        {
            if(Marshal.GetLastWin32Error()==2) yield break;
            throw Error();
        }
        try
        {
            do { if(item.Name!="." && item.Name!="..") yield return item; } while(FindNextFileW(handle,out item));
            if(Marshal.GetLastWin32Error()!=18) throw Error();
        }
        finally { FindClose(handle); }
    }
    static SafeFileHandle Open(string path, uint rights, uint share, bool dir, bool verifyName)
    {
        var h=CreateFileW(Long(path),rights,share,IntPtr.Zero,3,Reparse|(dir?Backup:0u),IntPtr.Zero);
        try
        {
            if(h.IsInvalid) throw Error();
            if(verifyName)
            {
                var name=new StringBuilder(path.Length+16);
                var len=GetFinalPathNameByHandleW(h,name,(uint)name.Capacity,0);
                if(len==0 || len>=name.Capacity || !string.Equals(Long(path),name.ToString(),StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Путь изменён или перенаправлен.");
            }
            return h;
        }
        catch { h.Dispose(); throw; }
    }
    internal static SafeFileHandle Folder(string path,bool exact=false)
    {
        // Не разрешаем переименование открытого каталога во время обхода.
        var h=Open(path,Attributes,3,true,exact);
        try
        {
            Info i;
            if(!GetFileInformationByHandle(h,out i)) throw Error();
            if((i.Flags&16)==0 || BadFolder(i.Flags)) throw new IOException("Ссылка или недоступная папка.");
            return h;
        }
        catch { h.Dispose(); throw; }
    }
    internal sealed class Chain : IDisposable
    {
        readonly Stack<SafeFileHandle> pins = new Stack<SafeFileHandle>();
        internal Chain(string folder)
        {
            if(!Local(folder)) throw new IOException("Выберите локальную папку NTFS без перенаправлений.");
            try
            {
                string p=folder.Substring(0,3);
                pins.Push(Folder(p,true));
                foreach(string part in folder.Substring(3).Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries))
                {
                    p=Join(p,part);
                    pins.Push(Folder(p,true));
                }
            }
            catch { Dispose(); throw; }
        }
        public void Dispose() { while(pins.Count>0) pins.Pop().Dispose(); }
    }
    internal struct Snapshot
    {
        internal uint Volume, Links, Flags;
        internal ulong Index;
        internal long Length, Allocated, Created, Written, Changed;
        internal bool Same(Snapshot s) =>
            Index==s.Index && Volume==s.Volume && Links==1 && s.Links==1 && Created==s.Created &&
            Length==s.Length && Allocated==s.Allocated && Written==s.Written && Changed==s.Changed && Flags==s.Flags;
    }
    internal static Snapshot Identify(SafeFileHandle h)
    {
        Info i; Basic b; Standard s;
        if(!GetFileInformationByHandle(h,out i) || !GetBasic(h,0,out b,Marshal.SizeOf(typeof(Basic))) ||
            !GetStandard(h,1,out s,Marshal.SizeOf(typeof(Standard)))) throw Error();
        var id=((ulong)i.IdHigh<<32)|i.IdLow;
        if(id==0 || s.Links==0 || i.Links!=s.Links || s.Directory!=0 || s.Pending!=0 || Omit(i.Flags|b.Flags) ||
            s.Size<0 || s.Allocated<0 || s.Size!=(((long)i.High<<32)|i.Low)) throw new IOException("Особый или изменённый файл.");
        return new Snapshot { Volume=i.Volume, Index=id, Links=s.Links, Length=s.Size, Allocated=s.Allocated,
            Created=b.Created, Written=b.Written, Changed=b.Changed, Flags=b.Flags };
    }
    internal static Snapshot Inspect(string path)
    {
        using(var h=Open(path,Attributes,7,false,false)) return Identify(h);
    }
    internal static FileStream ForHash(Item f)
    {
        var h=Open(f.Path,Read,1,false,true);
        try
        {
            if(!f.Stamp.Same(Identify(h))) throw new IOException("Файл изменился.");
            return new FileStream(h,FileAccess.Read,65536,false);
        }
        catch { h.Dispose(); throw; }
    }
    // У загруженного установщика может быть системная метка происхождения.
    // Остальные именованные потоки блокируют удаление.
    static bool StreamsAllowed(SafeFileHandle h,bool manual)
    {
        var buf=new byte[1024];
        if(!GetStreams(h,7,buf,buf.Length)) return false;
        bool main=false, zone=false;
        for(int offset=0;offset<=buf.Length-24;)
        {
            int next=BitConverter.ToInt32(buf,offset), len=BitConverter.ToInt32(buf,offset+4);
            if(len<=0 || len>buf.Length-offset-24 || len%2!=0) return false;
            var name=Encoding.Unicode.GetString(buf,offset+24,len);
            if(name=="::$DATA" && !main) main=true;
            else if(manual && name==":Zone.Identifier:$DATA" && !zone && BitConverter.ToInt64(buf,offset+8)<=16384) zone=true;
            else return false;
            if(next==0)return main;
            if(next<24+len||next>buf.Length-offset)return false;
            offset+=next;
        }
        return false;
    }
    internal sealed class DirectoryStamp
    {
        public string Path {get;}
        internal readonly uint Volume,Flags;
        internal readonly ulong Index;
        internal readonly long Created,Written,Changed;
        internal DirectoryStamp(string path,SafeFileHandle handle)
        {
            Info i; Basic b; Standard s;
            if(!GetFileInformationByHandle(handle,out i)||!GetBasic(handle,0,out b,Marshal.SizeOf(typeof(Basic)))||
                !GetStandard(handle,1,out s,Marshal.SizeOf(typeof(Standard))))throw Error();
            Path=path;Volume=i.Volume;Index=((ulong)i.IdHigh<<32)|i.IdLow;Created=b.Created;Flags=b.Flags;
            Written=b.Written;Changed=b.Changed;
            if(Index==0||s.Directory==0||s.Pending!=0||(i.Flags&16)==0||Omit(i.Flags|b.Flags)||(b.Flags&1)!=0)
                throw new IOException("Защищённая, занятая или перенаправленная папка.");
            // У обычной папки нет потоков данных. Именованные потоки оставляем на месте.
            var data=new byte[1024];
            if(GetStreams(handle,7,data,data.Length)){
                if(BitConverter.ToInt32(data,4)!=0)throw new IOException("В папке есть дополнительные потоки данных.");
            }else if(Marshal.GetLastWin32Error()!=38)throw Error();
        }
        internal bool Same(DirectoryStamp other)=>Volume==other.Volume&&Index==other.Index&&
            Created==other.Created&&Flags==other.Flags&&string.Equals(Path,other.Path,StringComparison.Ordinal);
    }
    internal static DirectoryStamp InspectDirectory(string path)
    {
        using(var chain=new Chain(Parent(path)))
        using(var h=Folder(path,true))return new DirectoryStamp(path,h);
    }
    internal static void RemoveEmptyVerified(DirectoryStamp expected,System.Threading.CancellationToken cancel,bool unchanged=false)
    {
        string path=expected.Path;
        if(path.Length<=3||!Local(path))throw new IOException("Недопустимый путь папки.");
        using(var chain=new Chain(Parent(path)))
        using(var h=Open(path,Attributes|Delete,0,true,true)){
            var actual=new DirectoryStamp(path,h);
            if(!expected.Same(actual)||unchanged&&(expected.Written!=actual.Written||expected.Changed!=actual.Changed))
                throw new IOException("Папка была заменена или изменилась.");
            cancel.ThrowIfCancellationRequested();
            // NTFS откажет, если внутри остался хотя бы один объект. Рекурсивного удаления нет.
            byte flag=1;
            if(!SetFileInformationByHandle(h,4,ref flag,1))throw Error();
        }
    }
    internal static void RemoveVerified(Item f,System.Threading.CancellationToken cancel)
    {
        if(!f.Allowed || f.Stamp.Links!=1 || (f.Stamp.Flags&1)!=0) throw new IOException("Защищённый файл.");
        using(var chain=new Chain(Parent(f.Path)))
        using(var h=Open(f.Path,Attributes|Delete|(f.Rule.Kind==Kind.Duplicate?Read:0u),0,false,true))
        using(var data=f.Rule.Kind==Kind.Duplicate?new FileStream(h,FileAccess.Read,65536,false):null)
        {
            if(!StreamsAllowed(h,f.Rule.Manual))
                throw new IOException("Обнаружены дополнительные потоки данных или проверка недоступна.");
            if(!f.Stamp.Same(Identify(h))) throw new IOException("Объект изменился с момента поиска.");
            if(data!=null && (RetainedCopy.Digest(data,cancel)!=f.Rule.Digest || !f.Stamp.Same(Identify(h))))
                throw new IOException("Содержимое дубликата изменилось.");
            cancel.ThrowIfCancellationRequested();
            byte flag=1;
            if(!SetFileInformationByHandle(h,4,ref flag,1)) throw Error();
        }
    }
}
