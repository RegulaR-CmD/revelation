using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

internal sealed class Finding
{
    public string Title{get;}
    public string Path{get;}
    public string Why{get;}
    public string Name=>Leaf(Path);
    public string Size=>Format.Size(Bytes);
    internal readonly long Bytes;
    internal readonly string Subject;
    internal string Heading=>Title+" - "+(Subject??Name);
    internal Finding(string title,string path,string why,long bytes,string subject=null)
    {Title=title;Path=path;Why=why;Bytes=bytes;Subject=subject;}
}
internal sealed class Coverage
{
    internal readonly DateTime At=DateTime.UtcNow;
    internal readonly Dictionary<string,long> Sizes=new Dictionary<string,long>(Rules.CI);
    internal readonly HashSet<string> SystemFolders=new HashSet<string>(Rules.CI);
    internal readonly List<string> Manifests=new List<string>();
    internal readonly List<Finding> Notes=new List<Finding>(),Omissions=new List<Finding>();
    internal readonly Dictionary<string,int> Counts=new Dictionary<string,int>();
    internal long WalkMs,InspectTicks,HashMs,GroupMs,ReadBytes,Potential;
    internal long SampleTicks,FullTicks,SampleBytes,Unclassified;
    internal readonly List<Finding> UnmatchedFolders=new List<Finding>();
    internal int CacheHits,Inspections,PotentialFiles,Parallelism;
    internal bool Changed;
    internal void Skip(string path,string reason)
    {
        lock(Counts){
            int n;Counts.TryGetValue(reason,out n);Counts[reason]=n+1;
            if(n<100)Omissions.Add(new Finding(reason,path,"Исключено из анализа и удаления.",0));
        }
    }
    internal void Note(string title,string path,string why,long size,string subject=null)
    {lock(Notes)Notes.Add(new Finding(title,path,why,size,subject));}
    internal void Save(string p,long size,bool system=false)
    {lock(Sizes){Sizes[p]=size;if(system)SystemFolders.Add(p);}}
    internal IEnumerable<Finding> Children(string path)
    {
        long left;
        if(!Sizes.TryGetValue(path,out left))yield break;
        foreach(var pair in Sizes){
            if(pair.Value<=0 || Rules.CI.Equals(pair.Key,path)||!Rules.CI.Equals(Parent(pair.Key),path))continue;
            left-=pair.Value;
            yield return new Finding(Leaf(pair.Key),pair.Key,"Включая подпапки",pair.Value);
        }
        if(left>0)yield return new Finding("Файлы в этой папке",path,"Без подпапок",left);
    }
    internal void MeasureCoverage(Scan scan,CancellationToken cancel)
    {
        var classified=new HashSet<string>(Rules.CI);
        Unclassified=Sizes[scan.Rules.Scope];
        foreach(var g in scan.Groups){
            Unclassified-=g.Bytes;
            foreach(var file in g.Files){
                cancel.ThrowIfCancellationRequested();
                if(scan.Rules.Options.Fast)continue;
                var p=Parent(file.Path);
                while(classified.Add(p)&&!Rules.CI.Equals(p,scan.Rules.Scope))p=Parent(p);
            }
        }
        if(scan.Rules.Options.Fast)return;
        // Верхний каталог каждой ветки без совпадений, чтобы размеры не пересекались.
        classified.Add(scan.Rules.Scope);
        foreach(var pair in Sizes){
            cancel.ThrowIfCancellationRequested();
            if(pair.Value<10485760||classified.Contains(pair.Key)||!classified.Contains(Parent(pair.Key)))continue;
            UnmatchedFolders.Add(new Finding("Нет совпадений с правилами",pair.Key,
                "В просмотренной части папки нет кандидатов на очистку. Проверьте распределение места на карте.",pair.Value));
        }
    }
    static string Elapsed(long ticks)=>(ticks*1000d/Stopwatch.Frequency).ToString("0.#")+" мс";
    internal string Metrics=>"Обход "+WalkMs+" мс   ·   Сравнение "+HashMs+" мс   ·   Группировка и анализ "+GroupMs+" мс\n"+
        "Проверка метаданных "+Inspections.ToString("N0")+" раз ("+(InspectTicks*1000d/Stopwatch.Frequency).ToString("0.#")+" мс суммарно)   ·   Потоков до "+Parallelism+"\n"+
        (PotentialFiles==0?"Нет наборов для сравнения содержимого.":
        "Файлов равного размера  "+PotentialFiles.ToString("N0")+" ("+Format.Size(Potential)+")   ·   Хешей из памяти  "+CacheHits.ToString("N0")+"\n"+
        "Первые 64 КиБ   "+Format.Size(SampleBytes)+" за "+Elapsed(SampleTicks)+"   ·   Целиком   "+Format.Size(ReadBytes-SampleBytes)+" за "+Elapsed(FullTicks));
}
internal static class Inventory
{
    static readonly HashSet<string> suspects=new HashSet<string>(new[]{"Cache","GPUCache","ShaderCache","ShaderCacheDX","Code Cache",
        "Temp","Tmp","CrashReports","Thumbnails","Logs","Log","Staging","webcache","DerivedDataCache","Cache_Data","Code Cache","TempState","cache2"},Rules.CI);
    static readonly HashSet<string> managed=new HashSet<string>(new[]{"Docker","DockerDesktop","wsl","containers","VirtualBox VMs","Podman",
        "PackageDownloads","NuGetFallbackFolder","shadercache","depotcache","appcache","pnpm-store","gradle",".gradle","package-cache"},Rules.CI);
    internal static bool Managed(string p)=>managed.Contains(Leaf(p));
    internal static bool VirtualDisk(string ext)=>ext==".vhdx"||ext==".vhd"||ext==".vmdk"||ext==".vdi"||ext==".qcow2";
    internal static bool PossibleReview(string name)=>suspects.Contains(name)||Version(name);
    internal static bool InsideManaged(string p)
    {
        for(var part=p;part.Length>3;part=Parent(part))if(Managed(part))return true;
        return false;
    }
    static string Key(string value)=>new string(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    internal static HashSet<string> Applications()
    {
        var names=new HashSet<string>(Rules.CI);
        foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine})
        foreach(string root in new[]{@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"})
        try{
            using(var baseKey=hive.OpenSubKey(root)){
                if(baseKey==null)continue;
                foreach(string id in baseKey.GetSubKeyNames()){
                    try{
                        using(var child=baseKey.OpenSubKey(id)){
                            if(child==null)continue;
                            foreach(string entry in new[]{"DisplayName","InstallLocation"}){
                                var value=child.GetValue(entry,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                                if(string.IsNullOrEmpty(value))continue;
                                var key=Key(entry=="InstallLocation"?Leaf(value.TrimEnd('\\')):value);
                                if(key.Length>2)names.Add(key);
                            }
                        }
                    }catch(Exception e)when(Format.Expected(e)){}
                }
            }
        }catch(Exception e)when(Format.Expected(e)){}
        return names;
    }
    internal static bool Version(string n)
    {
        System.Version v;
        if(n.StartsWith("app-",StringComparison.OrdinalIgnoreCase))n=n.Substring(4);
        return System.Version.TryParse(n.TrimStart('v','V'),out v);
    }
    static string OwnerOf(string folder)
    {
        string parent=Parent(folder);
        if(Rules.CI.Equals(Leaf(parent),"Versions"))parent=Parent(parent);
        return parent.Length==3?parent.Substring(0,2):Leaf(parent);
    }
    internal static void Analyze(Scan scan,IEnumerable<Item> candidates,CancellationToken cancel)
    {
        var report=scan.Report;var rules=scan.Rules;
        var installed=new Lazy<HashSet<string>>(Applications);
        var known=new HashSet<string>(candidates.Where(f=>f.Rule.Kind==Kind.Cache).Select(f=>f.Rule.Root),Rules.CI);
        var versions=new Dictionary<string,List<string>>(Rules.CI);
        foreach(var pair in report.Sizes){
            cancel.ThrowIfCancellationRequested();
            string p=pair.Key,name=Leaf(p);
            if(pair.Value==0||report.SystemFolders.Contains(p))continue;
            if(Managed(p))report.Note("Управляемое хранилище",p,"Удаление файлов хранилища может повредить проекты, контейнеры или установки. Проверьте резервные копии.",pair.Value);
            if(Version(name)){
                string parent=Parent(p);List<string> list;
                if(!versions.TryGetValue(parent,out list))versions[parent]=list=new List<string>();
                list.Add(p);
            }
            if(Managed(p)||!suspects.Contains(name)||rules.KnownTemp(p)||known.Contains(p)||known.Contains(Parent(p)))continue;
            string owner=rules.AppFolder(p);
            var appKey=owner==null?"":Key(owner);
            bool missed=appKey.Length>2 && installed.Value.Count>0 && !installed.Value.Any(n=>n.Contains(appKey)||appKey.Contains(n));
            string kind=missed?"Возможный остаток":"Похож на служебный каталог";
            string why=missed?"В локальном списке установленных программ не найдено совпадение имени. Это может быть переносимое приложение или общий каталог.":
                "Название характерно для кэша, журналов или временных данных. Назначение не подтверждено.";
            report.Note(kind,p,why,pair.Value,owner??OwnerOf(p));
        }
        foreach(var list in versions.Values.Where(x=>x.Count>1))
            foreach(var p in list)report.Note("Параллельные версии",p,"Версий в одной папке  "+list.Count+". Активная версия и необходимость отката неизвестны.",report.Sizes[p],OwnerOf(p));
    }
}
