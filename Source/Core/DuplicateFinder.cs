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

internal sealed partial class Scan
{
    sealed class Candidate
    {
        internal string Path;
        internal ulong Id;
        internal long Length,Time;
    }
    sealed class Memo
    {
        internal Snapshot Stamp;
        internal string Prefix,Full;
    }
    // Кэш существует только внутри сеанса. Очистка его не использует.
    static readonly Dictionary<string,Memo> cache=new Dictionary<string,Memo>(StringComparer.OrdinalIgnoreCase);
    readonly byte[] buffer=new byte[1024*1024];
    string Hash(Item f,bool sample)
    {
        token.ThrowIfCancellationRequested();
        Stats.Current=f.Path;
        long start=Stopwatch.GetTimestamp(),before=Report.ReadBytes;
        try{
            using(var guard=new Chain(Parent(f.Path)))
            using(var stream=ForHash(f)){
                if(Rules.Options.ReuseHashes){
                    lock(cache){
                        Memo m;
                        if(cache.TryGetValue(f.Path,out m)&&m.Stamp.Same(f.Stamp)){
                            string saved=sample?m.Prefix:m.Full;
                            if(saved!=null){Report.CacheHits++;return saved;}
                        }
                    }
                }
                using(var sha=SHA256.Create()){
                    long left=sample?Math.Min(65536L,f.Stamp.Length):f.Stamp.Length;
                    while(left>0){
                        token.ThrowIfCancellationRequested();
                        int n=stream.Read(buffer,0,(int)Math.Min(left,buffer.Length));
                        if(n==0)throw new EndOfStreamException();
                        sha.TransformBlock(buffer,0,n,null,0);
                        left-=n;Report.ReadBytes+=n;
                    }
                    sha.TransformFinalBlock(Array.Empty<byte>(),0,0);
                    if(!f.Stamp.Same(Inspect(f.Path)))throw new IOException("Изменённый файл.");
                    string value=BitConverter.ToString(sha.Hash).Replace("-","");
                    if(Rules.Options.ReuseHashes){
                        lock(cache){
                            Memo m;
                            if(cache.Count>=50000)cache.Clear();
                            if(!cache.TryGetValue(f.Path,out m)||!m.Stamp.Same(f.Stamp))cache[f.Path]=m=new Memo{Stamp=f.Stamp};
                            if(sample)m.Prefix=value;else m.Full=value;
                        }
                    }
                    return value;
                }
            }
        }catch(Exception e)when(Format.Expected(e)){Skip(f.Path,"Не удалось сравнить");return null;}
        finally{
            long elapsed=Stopwatch.GetTimestamp()-start;
            if(sample){Report.SampleTicks+=elapsed;Report.SampleBytes+=Report.ReadBytes-before;}
            else Report.FullTicks+=elapsed;
            Stats.Hashed++;
        }
    }
    void Duplicates()
    {
        Stats.Phase="Сравнение содержимого";
        var sizes=bySize.Where(p=>p.Value.Count>1).Select(p=>p.Key).OrderByDescending(x=>x).ToArray();
        Report.PotentialFiles=sizes.Sum(size=>bySize[size].Count);
        Report.Potential=sizes.Sum(size=>size*bySize[size].Count);
        Stats.Phase="Сравнение содержимого  ·  "+Report.PotentialFiles.ToString("N0")+" файлов  ·  "+Format.Size(Report.Potential);
        Stats.HashTotal=2*Report.PotentialFiles;
        foreach(long size in sizes){
            token.ThrowIfCancellationRequested();
            var items=new List<Item>();
            var candidates=bySize[size];
            bySize.Remove(size);
            int next=Stats.Hashed+candidates.Count*2;
            foreach(var c in candidates){
                token.ThrowIfCancellationRequested();
                if(excluded.Contains(c.Id))continue;
                Item f;
                if(!found.TryGetValue(c.Id,out f)){
                    try{using(var chain=new Chain(Parent(c.Path)))f=Verify(c,null);}
                    catch(Exception ex)when(Format.Expected(ex)){Skip(c.Path,"Изменился путь");continue;}
                }
                if(f!=null)items.Add(f);
            }
            foreach(var prefix in items.GroupBy(f=>Hash(f,true)).Where(g=>g.Key!=null&&g.Count()>1))
                foreach(var full in prefix.GroupBy(f=>Hash(f,false)).Where(g=>g.Key!=null&&g.Count()>1))
                    SetCopies(full.Key,full.OrderBy(f=>f.Path,Rules.CI).ToArray());
            foreach(var f in items)if(f.Rule==null)found.Remove(f.Stamp.Index);
            Stats.Hashed=next;
        }
    }
    static void SetCopies(string digest,Item[] copies,string title=null)
    {
        var rule=new Rule("",title??("Совпадение · "+Leaf(copies[0].Path)),
            "Совпал SHA-256. Сверх одной копии — "+Format.Size((copies.Length-1)*copies[0].Stamp.Length)+
            ". Выберите лишние файлы и оставьте хотя бы одну копию.","\uE8C8",false,Kind.Duplicate,digest);
        foreach(var f in copies){ f.Rule=rule; f.Copies=copies; }
    }

}
