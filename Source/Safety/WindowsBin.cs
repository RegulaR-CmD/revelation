using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

// Работа с корзиной отдельно от необратимого удаления. Ошибка оболочки останавливает операцию.
public static class WindowsBin
{
    internal static bool Supports(Item f)=>f.Rule.Kind!=Kind.Duplicate && !f.Rule.IsBuild && f.Path.Length<260;
    [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem
    {
        void BindToHandler(IntPtr bc,ref Guid handler,ref Guid iid,out IntPtr target);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint sigdn,[MarshalAs(UnmanagedType.LPWStr)]out string value);
        void GetAttributes(uint mask,out uint result);
        void Compare(IShellItem other,uint hint,out int order);
    }
    [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(IProgressSink sink,out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage(IntPtr str);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr values);
        void SetOwnerWindow(IntPtr hwnd);
        void ApplyPropertiesToItem(IntPtr item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IntPtr item,IntPtr name,IntPtr sink);
        void RenameItems(IntPtr items,IntPtr name);
        void MoveItem(IntPtr item,IntPtr folder,IntPtr name,IntPtr sink);
        void MoveItems(IntPtr items,IntPtr folder);
        void CopyItem(IntPtr item,IntPtr folder,IntPtr name,IntPtr sink);
        void CopyItems(IntPtr items,IntPtr folder);
        void DeleteItem(IShellItem item,IProgressSink sink);
        void DeleteItems(IntPtr items);
        void NewItem(IntPtr folder,uint flags,IntPtr name,IntPtr template,IntPtr sink);
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)]out bool aborted);
    }
    [ComVisible(true),Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IProgressSink
    {
        void StartOperations();
        void FinishOperations(int hr);
        void PreRenameItem(uint flags,IntPtr item,IntPtr name);
        void PostRenameItem(uint flags,IntPtr item,IntPtr name,int hr,IntPtr result);
        void PreMoveItem(uint flags,IntPtr item,IntPtr dest,IntPtr name);
        void PostMoveItem(uint flags,IntPtr item,IntPtr dest,IntPtr name,int hr,IntPtr result);
        void PreCopyItem(uint flags,IntPtr item,IntPtr dest,IntPtr name);
        void PostCopyItem(uint flags,IntPtr item,IntPtr dest,IntPtr name,int hr,IntPtr result);
        [PreserveSig]int PreDeleteItem(uint flags,IShellItem item);
        void PostDeleteItem(uint flags,IShellItem item,int hr,IntPtr result);
        void PreNewItem(uint flags,IntPtr dest,IntPtr name);
        void PostNewItem(uint flags,IntPtr dest,IntPtr name,IntPtr template,uint attributes,int hr,IntPtr result);
        void UpdateProgress(uint total,uint done);
        void ResetTimer();
        void PauseTimer();
        void ResumeTimer();
    }
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class Guard:IProgressSink
    {
        readonly Item file;
        readonly CancellationToken token;
        internal bool Approved,Done;
        internal Guard(Item f,CancellationToken cancel){file=f;token=cancel;}
        public void StartOperations(){}
        public void FinishOperations(int hr){}
        public void PreRenameItem(uint flags,IntPtr item,IntPtr name){}
        public void PostRenameItem(uint flags,IntPtr item,IntPtr name,int hr,IntPtr result){}
        public void PreMoveItem(uint flags,IntPtr item,IntPtr dest,IntPtr name){}
        public void PostMoveItem(uint flags,IntPtr item,IntPtr dest,IntPtr name,int hr,IntPtr result){}
        public void PreCopyItem(uint flags,IntPtr item,IntPtr dest,IntPtr name){}
        public void PostCopyItem(uint flags,IntPtr item,IntPtr dest,IntPtr name,int hr,IntPtr result){}
        public void PreNewItem(uint flags,IntPtr dest,IntPtr name){}
        public void PostNewItem(uint flags,IntPtr dest,IntPtr name,IntPtr template,uint attributes,int hr,IntPtr result){}
        public void UpdateProgress(uint total,uint done){}
        public void ResetTimer(){}
        public void PauseTimer(){}
        public void ResumeTimer(){}
        public int PreDeleteItem(uint flags,IShellItem item)
        {
            const int abort=unchecked((int)0x80004004);
            if(Approved||token.IsCancellationRequested||(flags&0x80)==0)return abort;
            try{
                string name;
                item.GetDisplayName(0x80058000,out name);
                if(!Rules.CI.Equals(name,file.Path))return abort;
                VerifyForBin(file);
                token.ThrowIfCancellationRequested();
                Approved=true;return 0;
            }catch{return abort;}
        }
        public void PostDeleteItem(uint flags,IShellItem item,int hr,IntPtr result){Done=Approved&&hr>=0&&result!=IntPtr.Zero;}
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
    static extern void SHCreateItemFromParsingName(string path,IntPtr binding,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IShellItem item);
    internal static void Send(Item f,CancellationToken token)
    {
        if(!Supports(f))throw new IOException("Этот объект нельзя переместить в корзину.");
        using(var chain=new Chain(Parent(f.Path))){
            VerifyForBin(f);
            var id=typeof(IShellItem).GUID;
            IShellItem item=null;IFileOperation operation=null;
            try{
                token.ThrowIfCancellationRequested();
                SHCreateItemFromParsingName(f.Path,IntPtr.Zero,ref id,out item);
                operation=(IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"),true));
                var guard=new Guard(f,token);
                operation.SetOperationFlags(0x00080000|0x00100000|0x0040|0x0400|0x0010|0x0004);
                operation.DeleteItem(item,guard);
                operation.PerformOperations();
                bool aborted;operation.GetAnyOperationsAborted(out aborted);
                if(aborted||!guard.Done||File.Exists(f.Path))throw new IOException("Windows не подтвердила перемещение в корзину.");
            }catch(COMException ex){throw new IOException("Корзина недоступна. "+ex.Message,ex);}
            finally{
                if(operation!=null)Marshal.ReleaseComObject(operation);
                if(item!=null)Marshal.ReleaseComObject(item);
            }
        }
    }
}
internal static partial class Native
{
    internal static void VerifyForBin(Item f)
    {
        if(!f.Allowed||!f.Selected)throw new IOException("Файл защищён или не выбран.");
        using(var h=Open(f.Path,Attributes|Delete,0,false,true)){
            if(!f.Stamp.Same(Identify(h))||!StreamsAllowed(h,f.Rule.Manual))
                throw new IOException("Изменены атрибуты или потоки файла.");
        }
    }
}
