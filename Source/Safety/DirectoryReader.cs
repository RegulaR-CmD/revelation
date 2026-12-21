using System;
using System.IO;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
#if PACKAGED
namespace Revelation;
#endif

internal static partial class Native
{
    internal struct Record
    {
        internal string Name;
        internal long Length,Time;
        internal ulong Id;
        internal uint Flags;
        internal bool IsFolder=>(Flags&16)!=0;
    }
    [DllImport("kernel32.dll",EntryPoint="GetFileInformationByHandleEx",SetLastError=true)]
    static extern bool DirectoryPage(SafeFileHandle h,int kind,IntPtr data,int bytes);

    // FILE_ID_BOTH_DIR_INFO содержит идентификатор даже без отдельного открытия каждого файла.
    internal static IEnumerable<Record> Records(string path)
    {
        const int page=65536, nameOffset=104;
        using(var handle=Open(path,1|Attributes,3,true,true))
        {
            IntPtr mem=Marshal.AllocHGlobal(page);
            try{
                while(true){
                    if(!DirectoryPage(handle,10,mem,page)){
                        int err=Marshal.GetLastWin32Error();
                        if(err==18||err==2)yield break;
                        throw new Win32Exception(err);
                    }
                    int pos=0;
                    while(true){
                        var start=IntPtr.Add(mem,pos);
                        int next=Marshal.ReadInt32(start), len=Marshal.ReadInt32(start,60);
                        if(len<2 || len%2!=0 || len>510 || pos+nameOffset+len>page)
                            throw new IOException("Повреждённая запись каталога.");
                        var name=Marshal.PtrToStringUni(IntPtr.Add(start,nameOffset),len/2);
                        if(name!="." && name!="..")
                            yield return new Record{Name=name,Time=Marshal.ReadInt64(start,24),Length=Marshal.ReadInt64(start,40),
                                Flags=unchecked((uint)Marshal.ReadInt32(start,56)),Id=unchecked((ulong)Marshal.ReadInt64(start,96))};
                        if(next==0)break;
                        if(next<nameOffset+len || next>page-pos-nameOffset)throw new IOException("Ошибка длины записи.");
                        pos+=next;
                    }
                }
            }finally{Marshal.FreeHGlobal(mem);}
        }
    }
}
