using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Security.Cryptography;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

internal sealed class Meter
{
    internal int Visited, Folders, Skipped, Hard, Links, Hashed, HashTotal, Done, Total;
    internal volatile string Current="", Phase="Поиск файлов";
    internal string Summary => "Проверено файлов  "+Visited.ToString("N0")+"     ·     Пропущено ссылок  "+Links.ToString("N0")+
        "     ·     Жёстких ссылок  "+Hard.ToString("N0")+"     ·     Прочих пропусков  "+Skipped.ToString("N0");
}
internal sealed partial class Scan
{
    internal readonly Meter Stats=new Meter();
    internal readonly Rules Rules;
    internal readonly Coverage Report=new Coverage();
    internal List<Group> Groups {get;private set;} =new List<Group>();
    internal List<Group> EmptyGroups {get;private set;} =new List<Group>();
    List<Item> emptyDirectories=new List<Item>();
    internal bool WithDuplicates{get;}
    readonly CancellationToken token;
    readonly object sync=new object();
    Dictionary<ulong,Item> found=new Dictionary<ulong,Item>();
    HashSet<ulong> excluded=new HashSet<ulong>(),seen=new HashSet<ulong>();
    Dictionary<long,List<Candidate>> bySize=new Dictionary<long,List<Candidate>>();
    Dictionary<string,List<Candidate>> reviewCandidates=new Dictionary<string,List<Candidate>>(Rules.CI);
    readonly long MinDuplicate;
#if TEST
    internal Scan(Rules rules,CancellationToken cancel,int sampleLimit):this(rules,true,cancel){ MinDuplicate=sampleLimit; }
#endif
    internal Scan(Rules rules,bool dup,CancellationToken cancel)
    {
        Rules=rules;WithDuplicates=dup;token=cancel;
        MinDuplicate=Math.Max(1,rules.Options.MinMb)*1024L*1024;
        Report.Parallelism=Math.Min(4,Math.Max(1,rules.Options.Workers));
    }
    internal void Run()
    {
        var clock=Stopwatch.StartNew();
        Stats.Phase=Rules.Options.Fast?"Быстрый поиск":"Поиск и анализ папок";
        using(var chain=new Chain(Rules.Scope)){
            Rule root=Rules.MachineContext(Rules.Scope);
            if(root==null)for(var p=Rules.Scope;p.Length>3;p=Parent(p)){root=Rules.CacheAt(p);if(root!=null)break;}
            Walk(Rules.Scope,root,0,true,Inventory.InsideManaged(Rules.Scope));
        }
        seen=null;
        Report.WalkMs=clock.ElapsedMilliseconds;
        clock.Restart();
        if(WithDuplicates)Duplicates();
        bySize=null;
        Report.HashMs=clock.ElapsedMilliseconds;
        clock.Restart();token.ThrowIfCancellationRequested();
        Stats.Phase="Подготовка списка";
        var verified=found.Values.Where(f=>f.Rule!=null&&!excluded.Contains(f.Stamp.Index));
        if(!Rules.Options.Fast){
            Inventory.Analyze(this,verified,token);
            PrepareFindings(token);
        }
        // У каждого файла одна группа, независимо от числа совпавших признаков.
        Groups=verified.OrderBy(f=>f.Path,Rules.CI).GroupBy(f=>f.DisplayRule.Title,Rules.CI)
            .Select(g=>new Group(g)).OrderByDescending(g=>g.Bytes).ToList();
        EmptyGroups=emptyDirectories.OrderBy(f=>f.Path,Rules.CI).GroupBy(f=>f.Name,Rules.CI)
            .Select(g=>new Group(g)).ToList();
        emptyDirectories=null;
        found=null;excluded=null;reviewCandidates=null;
        Report.MeasureCoverage(this,token);
        token.ThrowIfCancellationRequested();
        Report.GroupMs=clock.ElapsedMilliseconds;
    }
    void Skip(string path,string reason)
    {
        Interlocked.Increment(ref Stats.Skipped);Report.Skip(path,reason);
    }
    Item Verify(Candidate c,Rule match)
    {
        long started=Stopwatch.GetTimestamp();
        try{
            var stamp=Inspect(c.Path);
            if(stamp.Links!=1 || stamp.Index!=c.Id || stamp.Length!=c.Length || stamp.Written!=c.Time){
                lock(sync)excluded.Add(c.Id);
                if(stamp.Links!=1){Interlocked.Increment(ref Stats.Hard);Report.Skip(c.Path,"Жёсткие ссылки");}
                else Skip(c.Path,"Изменено во время поиска");
                return null;
            }
            var item=new Item(c.Path,stamp,match);
            lock(sync)found.Add(stamp.Index,item);
            return item;
        }catch(Exception e)when(Format.Expected(e)){Skip(c.Path,"Нет доступа к файлу");return null;}
        finally{
            Interlocked.Increment(ref Report.Inspections);
            Interlocked.Add(ref Report.InspectTicks,Stopwatch.GetTimestamp()-started);
        }
    }
    long Walk(string p,Rule category,int depth,bool canSplit,bool managed,bool reviewBranch=false,
        Microsoft.Win32.SafeHandles.SafeFileHandle opened=null)
    {
        token.ThrowIfCancellationRequested();
        if(depth>192){Skip(p,"Превышена глубина обхода");return 0;}
        Interlocked.Increment(ref Stats.Folders);Stats.Current=p;
        bool deep=!Rules.Options.Fast;
        bool system=category!=null&&category.IsSystem;
        bool dupHere=WithDuplicates && Rules.DuplicateScope(p,category);
        var dirs=new List<string>();
        List<Item> rotated=null;
        var markers=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total=0;
        managed=managed||Inventory.Managed(p);
        reviewBranch=deep&&!system&&(reviewBranch||managed||Inventory.PossibleReview(Leaf(p)));
        List<Candidate> pending=null;
        // Считаем все записи до фильтров, даже скрытые, исключённые, ссылки и файлы нулевой длины.
        bool empty=true;
        foreach(var e in Records(p)){
            empty=false;
            token.ThrowIfCancellationRequested();
            if((e.Flags&0x400)!=0){Interlocked.Increment(ref Stats.Links);Report.Skip(Join(p,e.Name),"Ссылки и перенаправления");continue;}
            if(!ValidPart(e.Name) || (e.IsFolder?BadFolder(e.Flags):Omit(e.Flags))){
                Skip(Join(p,e.Name),"Особые объекты");continue;
            }
            if(e.IsFolder){
                string sub=Join(p,e.Name);
                if(!Rules.CanEnter(sub,e.Name)){Report.Skip(sub,Rules.Options.Excludes(sub)?"Ваши исключения":"Защищённые каталоги");continue;}
                if(!system&&Rules.MachineAt(sub)==null&&!Rules.QuickPath(sub,depth+1)){Report.Skip(sub,"Вне быстрого режима");continue;}
                dirs.Add(e.Name);
                if(category==null)markers.Add(e.Name);
                continue;
            }
            Interlocked.Increment(ref Stats.Visited);
            if(system&&Rules.Transit(category)&&(category.Area==MachineArea.Route||!Rules.CI.Equals(e.Name,"MEMORY.DMP")))continue;
            if(category==null && (e.Name.EndsWith("proj",StringComparison.OrdinalIgnoreCase) || e.Name.Equals("package.json",StringComparison.OrdinalIgnoreCase)
                || e.Name.Equals("Cargo.toml",StringComparison.OrdinalIgnoreCase) || e.Name.StartsWith("build.gradle",StringComparison.OrdinalIgnoreCase)
                || e.Name.Equals("CMakeLists.txt",StringComparison.OrdinalIgnoreCase)))markers.Add(e.Name);
            if(e.Id==0||e.Length<0)continue;
            string ext=Rules.Ext(e.Name);
            bool disk=Inventory.VirtualDisk(ext);
            if(e.Length==0&&!reviewBranch&&!(deep&&!system&&disk))continue;
            lock(sync){
                if(!seen.Add(e.Id)){
                    excluded.Add(e.Id);Interlocked.Increment(ref Stats.Hard);
                    Report.Skip(Join(p,e.Name),"Жёсткие ссылки");continue;
                }
            }
            total+=e.Length;
            if(!system&&deep && Rules.CI.Equals(e.Name,"project.assets.json") && Rules.CI.Equals(Leaf(p),"obj")){
                lock(Report.Manifests)Report.Manifests.Add(Join(p,e.Name));
            }
            if(ext==".log")markers.Add(e.Name);
            if(disk){
                if(!deep||system)continue;
                Report.Note("Виртуальный диск",Join(p,e.Name),"Удаление образа уничтожит данные виртуального диска. Остановите среду и проверьте резервную копию.",e.Length);
            }
            if(managed&&!reviewBranch&&!disk)continue;
            Rule match=managed||disk||e.Length==0?null:Rules.Classify(p,e.Name,e.Time,category,ext);
            bool hashable=!managed&&!disk&&dupHere && e.Length>=MinDuplicate && !Item.Protected(e.Name);
            bool review=(reviewBranch||disk)&&match==null&&(e.Flags&1)==0;
            if(match==null&&!hashable&&!review)continue;
            var c=new Candidate{Path=Join(p,e.Name),Id=e.Id,Length=e.Length,Time=e.Time};
            if(review){
                if(pending==null)pending=new List<Candidate>();
                pending.Add(c);
            }
            if(match!=null){
                var item=Verify(c,match);
                if(item==null)continue;
                if(category!=null&&category!=match&&(category.Kind==Kind.Cache||category.IsBuild))item.DirectoryRule=category;
                if(match.Kind==Kind.Rotated){
                    if(rotated==null)rotated=new List<Item>();
                    rotated.Add(item);
                }
            }
            if(hashable){
                lock(sync){
                    List<Candidate> set;
                    if(!bySize.TryGetValue(c.Length,out set))bySize.Add(c.Length,set=new List<Candidate>());
                    set.Add(c);
                }
            }
        }
        if(empty&&opened!=null&&!system&&!managed&&Rules.EmptyDirectoryAllowed(p)){
            try{
                var dir=new DirectoryStamp(p,opened);
                lock(sync)emptyDirectories.Add(new Item(dir));
            }catch(Exception e)when(Format.Expected(e)){Skip(p,"Особая или недоступная папка");}
        }
        if(pending!=null)lock(sync)reviewCandidates[p]=pending;
        if(rotated!=null)
            foreach(var item in rotated)item.Context=Rules.JournalContext(p,item.Name,markers);
        bool parallel=canSplit && dirs.Count>=2 && Report.Parallelism>1;
        Action<string> visit=name=>{
            token.ThrowIfCancellationRequested();
            string sub=Join(p,name);
            try{
                using(var h=Folder(sub)){
                    var next=Rules.MachineAt(sub)??category??Rules.CacheAt(sub)??Rules.Build(sub,markers);
                    long size=Walk(sub,next,depth+1,canSplit&&!parallel,managed,reviewBranch,h);
                    Interlocked.Add(ref total,size);
                }
            }catch(Exception ex)when(Format.Expected(ex)){Skip(sub,"Нет доступа к папке");}
        };
        if(parallel)Parallel.ForEach(dirs,new ParallelOptions{MaxDegreeOfParallelism=Report.Parallelism,CancellationToken=token},visit);
        else foreach(var name in dirs)visit(name);
        if(total>0 || depth==0 || pending!=null)Report.Save(p,total,system);
        return total;
    }
    void PrepareFindings(CancellationToken cancel)
    {
        if(Report.Notes.Count==0)return;
        Stats.Phase="Проверка неоднозначных файлов";
        var entries=new Dictionary<string,Finding>(Rules.CI);
        foreach(var note in Report.Notes){
            cancel.ThrowIfCancellationRequested();
            entries[note.Path]=note;
        }
        // Точный путь файла приоритетнее папки, вложенная папка приоритетнее родительской.
        var cache=new Dictionary<string,Finding>(Rules.CI);
        Finding Resolve(string folder){
            if(entries.TryGetValue(folder,out var entry)||cache.TryGetValue(folder,out entry))return entry;
            if(folder.Length<=3||Rules.CI.Equals(folder,Rules.Scope))return null;
            return cache[folder]=Resolve(Parent(folder));
        }
        foreach(var file in found.Values){
            cancel.ThrowIfCancellationRequested();
            if(file.Rule==null||file.IsSystem||file.Rule.Kind==Kind.Duplicate||!file.Allowed)continue;
            var entry=Resolve(Parent(file.Path));
            if(entry!=null)file.Review=Rules.ReviewRule(entry);
        }
        foreach(var pair in reviewCandidates){
            cancel.ThrowIfCancellationRequested();
            var folder=Resolve(pair.Key);
            if(folder==null&&!pair.Value.Any(c=>entries.ContainsKey(c.Path)))continue;
            Stats.Current=pair.Key;
            try{
                using(var guard=new Chain(pair.Key)){
                    foreach(var c in pair.Value){
                        cancel.ThrowIfCancellationRequested();
                        if(found.ContainsKey(c.Id)||excluded.Contains(c.Id)||Rules.Options.Excludes(c.Path))continue;
                        var entry=entries.TryGetValue(c.Path,out var exact)?exact:folder;
                        if(entry==null)continue;
                        Verify(c,Rules.ReviewRule(entry));
                    }
                }
            }catch(Exception e)when(Format.Expected(e)){Skip(pair.Key,"Не удалось проверить папку");}
        }
    }
    // Сохраняем порядок и состояние групп. Пропущенные файлы остаются без отметок.
    internal void ApplyOutcome(Outcome outcome)
    {
        Groups=Remaining(Groups,outcome);
        EmptyGroups=Remaining(EmptyGroups,outcome);
        if(outcome.Deleted>0||outcome.RemovedFolders.Count>0)Report.Changed=true;
    }
    static List<Group> Remaining(List<Group> source,Outcome outcome)
    {
        bool Removed(Item f)=>outcome.Removed.Contains(f)||f.IsDirectory&&outcome.RemovedFolders.Contains(f.Path);
        var remaining=new List<Group>(source.Count);
        foreach(var g in source)
        {
            foreach(var f in g.Files)f.Selected=false;
            if(!g.Files.Any(Removed)){remaining.Add(g);continue;}
            var files=g.Files.Where(f=>!Removed(f)).ToList();
            if(g.IsDuplicate)
            {
                // Защита последней копии действует отдельно для каждого SHA-256.
                var sets=files.GroupBy(f=>f.Rule.Digest).ToList();
                files.Clear();
                foreach(var set in sets)
                {
                    var copies=set.ToArray();
                    if(copies.Length<2)continue;
                    SetCopies(set.Key,copies,g.Title);
                    files.AddRange(copies);
                }
            }
            if(files.Count==0)continue;
            remaining.Add(new Group(files){Filter=g.Filter,Expanded=g.Expanded});
        }
        return remaining;
    }
}
