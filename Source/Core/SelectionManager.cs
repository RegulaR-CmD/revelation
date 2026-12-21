using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

internal sealed class Selection
{
    internal readonly Item[] All;
    internal readonly long Allocated, Logical;
    internal readonly int Manual;
    internal Selection(IEnumerable<Item> items)
    {
        All=items.Where(f=>f.Selected && f.Allowed).OrderByDescending(f=>f.Manual).ToArray();
        Allocated=All.Sum(f=>f.Stamp.Allocated); Logical=All.Sum(f=>f.Stamp.Length);
        Manual=All.Count(f=>f.Manual);
    }
}
internal sealed class Outcome
{
    internal long Before,After;
    internal bool Stopped,Measured=true;
    internal readonly HashSet<Item> Removed=new HashSet<Item>();
    internal readonly HashSet<string> RemovedFolders=new HashSet<string>(Rules.CI);
    internal int Deleted=>Removed.Count;
    internal readonly List<string> Lines=new List<string>();
}

internal sealed class SelectionManager
{
    readonly HashSet<Item> chosen=new HashSet<Item>();
    internal int Count=>chosen.Count;
    internal int Directories {get;private set;}
    internal long Logical,Allocated;
    internal int Manual;
    internal SelectionManager(IEnumerable<Group> groups)
    {
        foreach(var g in groups){
            g.Picks=this;
            if(g.Chosen!=0)foreach(var f in g.Files)if(f.Selected)Update(f,1);
        }
    }
    internal void Update(Item f,int delta)
    {
        if(!(delta>0?chosen.Add(f):chosen.Remove(f)))return;
        Logical+=delta*f.Stamp.Length;Allocated+=delta*f.Stamp.Allocated;
        if(f.Manual)Manual+=delta;
        if(f.IsDirectory)Directories+=delta;
    }
    internal void Clear(Func<Item,bool> where=null)
    {
        foreach(var f in chosen.ToArray())if(where==null||where(f))f.Selected=false;
    }
    internal Item[] Confirm(IEnumerable<Group> groups)
    {
        var exact=new Selection(groups.SelectMany(g=>g.Files));
        if(!chosen.SetEquals(exact.All)||exact.Logical!=Logical||exact.Allocated!=Allocated||exact.Manual!=Manual)
            throw new InvalidOperationException("Состав изменился. Обновите результаты.");
        return exact.All;
    }
}
internal sealed class ResultFilter
{
    string previous="";
    List<Group> matches;
    CancellationTokenSource pending;
    internal void Stop(){pending?.Cancel();pending=null;}
    internal void Reset(){Stop();previous="";matches=null;}
    internal List<Group> Current(List<Group> all,string text)
    {
        if(text.Length==0){previous="";return matches=all;}
        if(matches!=null && previous==text)return matches;
        return Remember(text,Source(all,text).Where(g=>g.Matches(text)).ToList());
    }
    List<Group> Source(List<Group> all,string text)=>matches!=null && Group.Has(text,previous)?matches:all;
    List<Group> Remember(string text,List<Group> rows){previous=text;return matches=rows;}
    internal async Task<bool> Find(List<Group> all,string text)
    {
        Stop();
        if(text.Length==0 || text==previous || all.Sum(g=>(long)g.Files.Count)<=3000){
            Current(all,text);return true;
        }
        using(var cts=new CancellationTokenSource()){
            pending=cts;
            var input=Source(all,text);
            try{
                var found=await Task.Run(()=>{
                    var list=new List<Group>();
                    foreach(var g in input){
                        cts.Token.ThrowIfCancellationRequested();
                        if(g.Matches(text,cts.Token))list.Add(g);
                    }
                    return list;
                });
                if(cts.IsCancellationRequested)return false;
                Remember(text,found);return true;
            } catch(OperationCanceledException){return false;}
            finally{if(pending==cts)pending=null;}
        }
    }
}
