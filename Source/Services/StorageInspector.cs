using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Win32;
using System.Text.RegularExpressions;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

// Отдельный запрос пользователя. Чтение локальных метаданных без запуска менеджеров.
internal sealed class StorageInspector
{
    readonly Scan scan;
    readonly CancellationToken cancel;
    readonly List<Finding> rows=new List<Finding>();
    readonly HashSet<ulong> ids=new HashSet<ulong>();
    readonly HashSet<string> versions=new HashSet<string>(Rules.CI);
    int projects,failed;
    internal StorageInspector(Scan s,CancellationToken token){scan=s;cancel=token;}
    bool Within(string p)=>!string.IsNullOrWhiteSpace(p)&&Rules.Under(p,scan.Rules.Scope)&&!scan.Rules.Options.Excludes(p)&&Local(p)&&Rules.CI.Equals(Path.GetFullPath(p),p);
    void VirtualDisk(string p,string title)
    {
        cancel.ThrowIfCancellationRequested();
        try{
            if(!Within(p))return;
            using(var chain=new Chain(Parent(p))){
                foreach(var e in Records(Parent(p))){
                    if(!Rules.CI.Equals(e.Name,Leaf(p))||e.IsFolder||BadFolder(e.Flags)||e.Id==0||!ids.Add(e.Id))continue;
                    rows.Add(new Finding(title,p,"Логическая длина контейнера. Используйте управление хранилищем в самой среде.",e.Length));
                }
            }
        }catch(Exception e)when(Format.Expected(e)||e is ArgumentException||e is NotSupportedException){}
    }
    void Disks()
    {
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach(var file in new[]{@"Docker\wsl\data\ext4.vhdx",@"Docker\wsl\disk\docker_data.vhdx",@"Docker\wsl\distro\ext4.vhdx"})
            VirtualDisk(Join(local,file),"Docker Desktop");
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss")){
                if(key==null)return;
                foreach(string id in key.GetSubKeyNames()){
                    using(var sub=key.OpenSubKey(id)){
                        string path=sub?.GetValue("BasePath",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                        if(string.IsNullOrEmpty(path))continue;
                        if(path.StartsWith(@"\\?\"))path=path.Substring(4);
                        VirtualDisk(Join(path,"ext4.vhdx"),"WSL · "+(sub.GetValue("DistributionName") as string??"дистрибутив"));
                    }
                }
            }
        }catch(Exception e)when(Format.Expected(e)){}
    }
    static readonly Regex package=new Regex(@"^\s*""([A-Za-z0-9._-]+/[A-Za-z0-9.+_-]+)""\s*:\s*\{",RegexOptions.CultureInvariant);
    void References()
    {
        foreach(string path in scan.Report.Manifests){
            cancel.ThrowIfCancellationRequested();
            try{
                if(!Within(path))continue;
                using(var guard=new Chain(Parent(path))){
                    var snap=Inspect(path);
                    if(snap.Links!=1||snap.Length>16*1024*1024){failed++;continue;}
                    using(var stream=ForHash(new Item(path,snap,null)))
                    using(var reader=new StreamReader(stream)){
                        string line;
                        while((line=reader.ReadLine())!=null){
                            cancel.ThrowIfCancellationRequested();
                            var match=package.Match(line);if(match.Success)versions.Add(match.Groups[1].Value);
                        }
                        projects++;
                    }
                }
            }catch(Exception e)when(Format.Expected(e)){failed++;}
        }
    }
    long Total(string dir,int depth)
    {
        if(depth>32||!Within(dir))return 0;
        long total=0;
        using(var handle=Folder(dir,true)){
            foreach(var e in Records(dir)){
                cancel.ThrowIfCancellationRequested();
                if(!ValidPart(e.Name)||BadFolder(e.Flags))continue;
                if(e.IsFolder)total+=Total(Join(dir,e.Name),depth+1);
                else if(!Omit(e.Flags)&&e.Id!=0&&ids.Add(e.Id))total+=e.Length;
            }
        }
        return total;
    }
    void Packages(string root)
    {
        if(!Within(root))return;
        try{
            using(var guard=new Chain(root)){
                foreach(var name in Records(root)){
                    cancel.ThrowIfCancellationRequested();
                    if(!name.IsFolder||BadFolder(name.Flags)||!ValidPart(name.Name))continue;
                    var folder=Join(root,name.Name);
                    if(!Within(folder))continue;
                    try{
                        using(var pin=Folder(folder,true)){
                            foreach(var v in Records(folder)){
                                if(!v.IsFolder||BadFolder(v.Flags)||!ValidPart(v.Name))continue;
                                var path=Join(folder,v.Name);
                                if(!Within(path))continue;
                                long bytes=Total(path,0);
                                if(bytes==0)continue;
                                bool used=versions.Contains(name.Name+"/"+v.Name);
                                string why=used?"Найдена ссылка на эту версию.":projects==0?"Нет доступных данных о проектах.":"Среди проверенных проектов ссылка не найдена. Это не доказывает, что пакет не используется.";
                                rows.Add(new Finding("NuGet · "+name.Name+" "+v.Name,path,why+" Проверено файлов project.assets.json  "+projects+". Другие проекты и глобальные инструменты не учтены.",bytes));
                            }
                        }
                    }catch(Exception ex)when(Format.Expected(ex)){failed++;}
                }
            }
        }catch(Exception e)when(Format.Expected(e)){failed++;}
    }
    internal List<Finding> Read()
    {
        References();Disks();
        Packages(Join(Rules.Home,@".nuget\packages"));
        foreach(var path in scan.Report.Notes.Where(x=>x.Title=="Виртуальный диск")){
            if(!rows.Any(n=>Rules.CI.Equals(n.Path,path.Path)))rows.Add(path);
        }
        rows.Add(new Finding("Область проверки",scan.Rules.Scope,"Только файлы внутри выбранной области. Индексов NuGet прочитано  "+projects+
            ". Недоступно или пропущено  "+failed+". Хранилища проверены без подключения к службам. Размеры не прибавляются к карте повторно.",0));
        return rows;
    }
}
