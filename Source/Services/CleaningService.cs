using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

// План привязан к показанному набору файлов. После подтверждения новые пути не добавляются.
internal sealed class FolderPlan
{
    internal sealed class Target
    {
        internal readonly DirectoryStamp Stamp;
        public string Path=>Stamp.Path;
        internal readonly Rule Rule;
        internal readonly List<Item> Files=new List<Item>();
        internal readonly List<Target> Children=new List<Target>();
        internal bool Complete=true,HasFiles,FilesRemoved;
        internal Target Guard;
        internal Item Pick;
        internal Target(DirectoryStamp stamp,Rule rule){Stamp=stamp;Rule=rule;}
        internal void Collect(List<Target> rows,Target ancestor=null)
        {
            // Изначально пустые ветки нужны только для удаления их полностью выбранного родителя.
            if(Complete)Guard=HasFiles?this:ancestor;
            foreach(var child in Children)child.Collect(rows,Guard);
            if(Guard!=null)rows.Add(this);
        }
    }
    readonly Rules rules;
    readonly Item[] selection;
    readonly List<Target> entries=new List<Target>();
    internal IReadOnlyList<Target> Entries=>entries.AsReadOnly();
    internal int Count=>entries.Count;
    FolderPlan(Rules rules,Item[] files){this.rules=rules;selection=files.ToArray();}
    static bool Eligible(Rules rules,Item f)
    {
        var r=f.AppDirectory;
        return r!=null&&(r.Kind==Kind.Cache||r.IsBuild)&&!f.IsSystem&&f.Rule.Kind!=Kind.Duplicate&&
            r.Root.Length>3&&Rules.Under(r.Root,rules.Scope)&&Rules.Under(Parent(f.Path),r.Root);
    }
    internal static bool Available(Rules rules,Item[] files)=>files.Any(f=>Eligible(rules,f));
    internal static FolderPlan Selected(Rules rules,Item[] items)
    {
        if(!items.Any(f=>f.IsDirectory))return null;
        var plan=new FolderPlan(rules,items);
        plan.IncludeSelected();
        return plan;
    }
    // Уже пустая подпапка может одновременно входить в план очистки кэша.
    // В таком случае используем её исходное состояние и показываем путь один раз.
    void IncludeSelected()
    {
        var targets=entries.ToDictionary(n=>n.Path,StringComparer.Ordinal);
        foreach(var f in selection.Where(f=>f.IsDirectory)){
            if(!targets.TryGetValue(f.Path,out var node)){
                node=new Target(f.Directory,f.Rule);
                entries.Add(node);
            }
            node.Pick=f;
        }
    }
    internal static FolderPlan Prepare(Rules rules,Item[] files,CancellationToken cancel)
    {
        var plan=new FolderPlan(rules,files);
        var chosen=files.Where(f=>!f.IsDirectory).ToDictionary(f=>f.Path,StringComparer.Ordinal);
        var roots=files.Where(f=>Eligible(rules,f)).Select(f=>f.AppDirectory).GroupBy(r=>r.Root,Rules.CI)
            .Select(g=>g.First()).OrderBy(r=>r.Root.Length);
        var handled=new HashSet<string>(Rules.CI);
        foreach(var rule in roots){
            cancel.ThrowIfCancellationRequested();
            bool covered=false;
            for(string p=rule.Root;p.Length>3;p=Parent(p))if(handled.Contains(p)){covered=true;break;}
            if(covered)continue;
            try{
                if(!rules.AppDirectoryAllowed(rule))continue;
                using(var chain=new Chain(Parent(rule.Root))){
                    var tree=plan.Read(rule.Root,rule,chosen,cancel,0);
                    if(tree!=null){tree.Collect(plan.entries);handled.Add(rule.Root);}
                }
            }catch(Exception e)when(Format.Expected(e)){ /* Недоступный корень остаётся на месте. */ }
        }
        plan.IncludeSelected();
        return plan;
    }
    Target Read(string path,Rule rule,Dictionary<string,Item> chosen,CancellationToken token,int depth)
    {
        token.ThrowIfCancellationRequested();
        if(depth>192||rules.Options.Excludes(path)||rules.MachineContext(path)!=null)return null;
        try{
            using(var h=Folder(path,true)){
                var node=new Target(new DirectoryStamp(path,h),rule);
                var children=new List<string>();
                foreach(var e in Records(path)){
                    token.ThrowIfCancellationRequested();
                    if(!ValidPart(e.Name)||Omit(e.Flags)){node.Complete=false;continue;}
                    string child=Join(path,e.Name);
                    if(e.IsFolder){
                        if(rules.CanEnter(child,e.Name))children.Add(child);
                        else node.Complete=false;
                    }else if(chosen.TryGetValue(child,out var file)&&file.Selected&&file.Allowed&&
                        file.Stamp.Index==e.Id&&file.Stamp.Length==e.Length&&file.Stamp.Written==e.Time){
                        node.Files.Add(file);node.HasFiles=true;
                    }else node.Complete=false;
                }
                foreach(var child in children){
                    var branch=Read(child,rule,chosen,token,depth+1);
                    if(branch==null){node.Complete=false;continue;}
                    node.Children.Add(branch);
                    node.Complete&=branch.Complete;
                    node.HasFiles|=branch.HasFiles;
                }
                return node;
            }
        }catch(Exception e)when(Format.Expected(e)){return null;}
    }
    internal void Validate(Rules original,Item[] files)
    {
        if(original!=rules||!selection.SequenceEqual(files))
            throw new InvalidOperationException("Список файлов изменился. Подтвердите папки заново.");
    }
    internal void Remove(Outcome log,Meter meter,CancellationToken token)
    {
        meter.Phase="Проверка пустых папок";
        // Порядок обхода снизу вверх. Если файл пропущен, его ветка сохраняется.
        foreach(var node in entries){
            if(token.IsCancellationRequested){log.Stopped=true;return;}
            node.FilesRemoved=node.Files.All(log.Removed.Contains)&&node.Children.All(c=>c.FilesRemoved);
        }
        Rule last=null;
        bool allowed=false;
        foreach(var node in entries){
            if(token.IsCancellationRequested){log.Stopped=true;return;}
            meter.Current=node.Path;
            try{
                if(node.Pick!=null){
                    if(!node.Pick.Selected||!rules.EmptyDirectoryAllowed(node.Path))
                        throw new IOException("Папка исключена из обработки.");
                    RemoveEmptyVerified(node.Pick.Directory,token,true);
                }else{
                    if(last!=node.Rule){
                        last=node.Rule;allowed=false;
                        allowed=rules.AppDirectoryAllowed(last);
                    }
                    if(!allowed||rules.Options.Excludes(node.Path)||!Rules.Under(node.Path,last.Root))
                        throw new IOException("Правило папки больше не действует.");
                    if(!node.Guard.FilesRemoved)throw new IOException("Не все выбранные файлы обработаны.");
                    RemoveEmptyVerified(node.Stamp,token);
                }
                log.RemovedFolders.Add(node.Path);
                log.Lines.Add("Удалена пустая папка   "+node.Path);
            }
            catch(OperationCanceledException){log.Stopped=true;return;}
            catch(Exception e)when(Format.Expected(e)){log.Lines.Add("Папка оставлена   "+node.Path+"   —   "+e.Message);}
            meter.Done++;
        }
    }
}

internal static class Cleaning
{
    internal static Task Run(Rules rules,Item[] files,bool consent,bool risk,Meter meter,CancellationToken token,Outcome log,bool recycle,FolderPlan folders=null)
    {
        if(!recycle)return Task.Run(()=>Execute(rules,files,consent,risk,meter,token,log,false,folders));
        var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{
            try{Execute(rules,files,consent,risk,meter,token,log,true,folders);done.SetResult(true);}
            catch(Exception e){done.SetException(e);}
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();return done.Task;
    }
    internal static Outcome Execute(Rules rules,Item[] shown,bool confirmed,bool riskAccepted,Meter m,CancellationToken token,Outcome log=null,bool recycle=false,FolderPlan folders=null)
    {
        if(!confirmed || shown.Length==0 || shown.Any(f=>!f.Selected || !f.Allowed || (f.Manual&&!riskAccepted)) ||
           shown.Select(f=>f.Stamp.Index).Distinct().Count()!=shown.Length)
            throw new InvalidOperationException("Список или предупреждение не подтверждены.");
        if(shown.Any(f=>f.Rule.Kind==Kind.Duplicate && (f.Copies==null || f.Copies.All(c=>c.Selected))))
            throw new InvalidOperationException("Нужно оставить хотя бы одну копию каждого файла.");

        var files=shown.Where(f=>!f.IsDirectory).ToArray();
        if(folders==null&&files.Length!=shown.Length)throw new InvalidOperationException("Подтвердите список папок.");
        if(recycle && (files.Length==0||files.Any(f=>!WindowsBin.Supports(f))))throw new InvalidOperationException("Состав изменился. Повторите выбор.");
        folders?.Validate(rules,shown);
        if(log==null)log=new Outcome();
        log.Before=Format.Free(rules.Scope);
        m.Total=files.Length+(folders?.Count??0);
        Rule lastBuild=null, checkedBuild=null;
        foreach(Item f in files)
        {
            if(token.IsCancellationRequested){log.Stopped=true;break;}
            m.Current=f.Path;
            m.Phase=f.Rule.Kind==Kind.Duplicate?"Проверка копий":"Очистка";
            try
            {
                if(f.Rule.IsBuild && lastBuild!=f.Rule)
                {
                    checkedBuild=rules.RecheckBuild(f.Rule);
                    lastBuild=f.Rule;
                }
                if(!rules.StillAllowed(f,checkedBuild)) throw new IOException("Не прошла повторная проверка правила.");
                using(var keeper=RetainedCopy.Open(f,token))
                {
                    token.ThrowIfCancellationRequested();
                    if(recycle)WindowsBin.Send(f,token);else RemoveVerified(f,token);
                    log.Removed.Add(f);
                }
                log.Lines.Add((recycle?"В корзине   ":"Удалено   ")+f.Path);
            }
            catch(OperationCanceledException){log.Stopped=true;break;}
            catch(Exception e) when(Format.Expected(e)){log.Lines.Add("Пропущено   "+f.Path+"   —   "+e.Message);}
            m.Done++;
        }
        if(!log.Stopped)folders?.Remove(log,m,token);
        try {log.After=Format.Free(rules.Scope);}
        catch(Exception e) when(Format.Expected(e)) {log.Measured=false;}
        return log;
    }
}
