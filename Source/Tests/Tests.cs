using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Diagnostics;
using static Revelation.Native;

namespace Revelation;

internal static partial class Tests
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateHardLinkW(string path,string existing,IntPtr unused);
    static void Assert(bool ok,string what) {if(!ok) throw new Exception("FAIL "+what); Console.WriteLine("OK "+what);}
    static readonly string work=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
    static readonly string folder=Join(work,"fixture-"+Guid.NewGuid().ToString("N"));
    static string P(string p)=>Join(folder,p);
    static readonly HashSet<string> ours=new HashSet<string>(StringComparer.Ordinal);
    const string LocalDir=@"AppData\Local\";
    const string Temp=LocalDir+@"Temp\";
    const string Cache=LocalDir+@"pip\Cache\";
    static string Seed(string rel,string content="test-only")
    {
        string p=P(rel);
        Directory.CreateDirectory(Parent(p));
        using(var file=new FileStream(p,FileMode.CreateNew,FileAccess.Write))
        using(var writer=new StreamWriter(file))writer.Write(content);
        ours.Add(p);
        return p;
    }
    internal static Scan Fixture(bool dup)
    {
        if(Leaf(work)!="work" || Directory.Exists(folder) || !Directory.Exists(Join(Parent(work),"Source"))) throw new Exception("Use project work folder");
        Directory.CreateDirectory(folder);
        Seed(Temp+"delete.tmp");Seed(Temp+"changed.tmp");Seed(Temp+"busy.tmp");Seed(Temp+"added-link.tmp");
        Seed(Temp+"unmarked.tmp");Seed(Temp+"stream.tmp");Seed(Temp+"replace.tmp");
        Seed(Temp+"new.log");File.SetLastWriteTimeUtc(Seed(Temp+"previous.log"),DateTime.UtcNow.AddDays(-40));
        Seed(Temp+"personal.docx");
        Seed(Cache+"content.body",new string('x',24000));Seed(Cache+"source.py");
        Seed(LocalDir+@"CrashDumps\sample.dmp");Seed(LocalDir+@"NVIDIA\DXCache\a.bin","abc");
        Seed(LocalDir+@"Google\Chrome\User Data\Profile 3\Cache\Cache_Data\f_001");
        Seed(LocalDir+@"Google\Chrome\User Data\Profile 3\Login Data");
        using(var zone=new FileStreamWithAds(Seed(@"Downloads\setup.exe")+":Zone.Identifier")){}Seed(@"Downloads\movie.part");Seed(@"Documents\app\Cargo.toml");
        Seed(@"Documents\app\target\debug\beta.exe");Seed(@"Documents\app\target\debug\main.rs");Seed(@"Documents\wrong\target\test.exe");
        Seed(@"Documents\app\target\debug\save.sav");Seed(@"Documents\app\src\main.rs"); Seed(@"Saved Games\dumps\sample.dmp");
        string hard=Seed(Cache+"shared1");
        Assert(CreateHardLinkW(P(Cache+"shared2"),hard,IntPtr.Zero),"test hardlink");
        var rules=new Rules(folder,folder);
        if(dup)
        {
            foreach(string s in new[]{"a","b","c"})
            {
                using(var file=new FileStream(Seed(@"Downloads\"+s+".dat"),FileMode.Open,FileAccess.Write))
                {
                    file.SetLength(1024*1024);
                    file.Seek(-1,SeekOrigin.End);file.WriteByte((byte)(s=="c"?1:2));
                }
            }
        }
        var scan=dup?new Scan(rules,CancellationToken.None,1024*1024):new Scan(rules,false,CancellationToken.None);
        scan.Run(); return scan;
    }
    static void Check()
    {
        Scan scan=Fixture(true);
        var all=scan.Groups.SelectMany(g=>g.Files).ToList();
        foreach(var g in scan.Groups)Console.WriteLine(g.Title+" "+g.Files.Count+" "+g.Label);
        Assert(scan.Stats.Hard==2 && !all.Any(f=>f.Path.Contains("shared")),"no hardlink counting");
        Assert(all.Count(f=>f.Rule.Kind==Kind.Duplicate)==2 && !all.Any(f=>f.Path.EndsWith("c.dat")),"full hash, separate copies, different final byte");
        Assert(!all.Any(f=>f.Selected),"no selection on start");
        Assert(all.Count(f=>f.Allowed)==17 && all.Count(f=>f.Manual)==5 && all.Count==17,"classification and protected data");
        Assert(all.All(f=>scan.Rules.StillAllowed(f,f.Rule.IsBuild?scan.Rules.RecheckBuild(f.Rule):null)),"rule verification");
        Assert(!all.Any(f=>f.Path.EndsWith("new.log")) && all.Any(f=>f.Path.EndsWith("previous.log")),"log age threshold");
        foreach(var f in all)f.Selected=!f.Path.EndsWith("unmarked.tmp");
        Assert(all.All(f=>ours.Contains(f.Path) && f.Path.StartsWith(folder+@"\",StringComparison.Ordinal)), "test paths exclusively");
        var dup=all.Where(f=>f.Rule.Kind==Kind.Duplicate).ToArray();
        bool deny=false;
        try{Cleaning.Execute(scan.Rules,dup,true,true,new Meter(),CancellationToken.None);}catch(InvalidOperationException){deny=true;}
        Assert(deny && dup.All(d=>File.Exists(d.Path)),"cannot remove every copy");
        dup[0].Selected=false;
        using(var holdCopy=new FileStream(dup[0].Path,FileMode.Open,FileAccess.Read,FileShare.None))
        {
            var guarded=Cleaning.Execute(scan.Rules,new[]{dup[1]},true,true,new Meter(),CancellationToken.None);
            Assert(guarded.Deleted==0 && File.Exists(dup[1].Path),"unavailable keeper prevents deletion");
        }
        var choice=new Selection(all);
        Assert(choice.Manual==4 && choice.All.Length==15,"manual deletion available");
        Assert(choice.All.All(f=>ours.Contains(f.Path) && f.Path.StartsWith(folder+@"\",StringComparison.Ordinal)), "test paths exclusively");
        bool blocked=false;
        try {Cleaning.Execute(scan.Rules,choice.All,false,true,new Meter(),CancellationToken.None);} catch(InvalidOperationException){blocked=true;}
        Assert(blocked && choice.All.All(f=>File.Exists(f.Path)),"no confirmation");
        blocked=false;
        try {Cleaning.Execute(scan.Rules,choice.All,true,false,new Meter(),CancellationToken.None);} catch(InvalidOperationException){blocked=true;}
        Assert(blocked && choice.All.All(f=>File.Exists(f.Path)),"missing risk acknowledgment rejected");
        var cancelled=new CancellationToken(true);
        var x=Cleaning.Execute(scan.Rules,choice.All,true,true,new Meter(),cancelled);
        Assert(x.Stopped && x.Deleted==0,"cancel cleanup");
        try{new Scan(scan.Rules,false,cancelled).Run();throw new Exception("cancel missing");}catch(OperationCanceledException){Console.WriteLine("OK cancel scan");}
        var path=P(Temp+"changed.tmp");
        var old=File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path,"same-size");File.SetLastWriteTimeUtc(path,old);
        Assert(CreateHardLinkW(P(Temp+"late"),P(Temp+"added-link.tmp"),IntPtr.Zero),"late link");
        using(var ads=new FileStreamWithAds(P(Temp+"stream.tmp")+":test")){}
        File.Move(P(Temp+"replace.tmp"),P(Temp+"original.tmp"));Seed(Temp+"replace.tmp");
        Seed(Temp+"after-scan.tmp");
        using(var hold=new FileStream(P(Temp+"busy.tmp"),FileMode.Open,FileAccess.Read,FileShare.None))
        {
            var log=Cleaning.Execute(scan.Rules,choice.All,true,true,new Meter(),CancellationToken.None);
            foreach(var line in log.Lines)Console.WriteLine(line.Replace(folder,"TEST"));
            Assert(log.Deleted==10 && log.Measured && log.Lines.Count==15,"confirmed exact count, measured disk delta");
            scan.ApplyOutcome(log);
            var remaining=scan.Groups.SelectMany(g=>g.Files).ToList();
            Assert(remaining.Count==6 && remaining.All(f=>!f.Selected && !log.Removed.Contains(f) && File.Exists(f.Path)),"skipped and unselected files stay unchecked");
            Assert(!scan.Groups.Any(g=>g.IsDuplicate) && scan.Groups.All(g=>g.Bytes==g.Files.Sum(f=>f.Stamp.Length)),"last copy hidden and remaining totals updated");
        }
        foreach(string n in new[]{"changed","busy","added-link","stream","replace","unmarked","after-scan"})
            Assert(File.Exists(P(Temp+n+".tmp")),"preserved "+n);
        Assert(File.Exists(dup[0].Path) && !File.Exists(dup[1].Path),"one verified copy retained");
        Assert(!File.Exists(P(@"Downloads\setup.exe")) && !File.Exists(P(@"Downloads\movie.part")) && !File.Exists(P(@"Documents\app\target\debug\beta.exe")),"selected installer, fragment and generated build file removed");
        Assert(File.Exists(P(@"Documents\app\target\debug\main.rs")) && File.Exists(P(@"Documents\app\target\debug\save.sav")),"source code and save preserved");
        CheckSharedTitles();
    }
    static void CheckSharedTitles()
    {
        const string root=@"titles\";
        foreach(string project in new[]{"first","second"})
        {
            Seed(root+project+@"\Cargo.toml");
            Seed(root+project+@"\target\app.bin");
        }
        for(int i=0;i<5;i++)
            Seed(root+i+(i<2?@"\copy.bin":@"\COPY.bin"),new string(i<2?'a':'b',131072));
        var scan=new Scan(new Rules(P("titles"),folder),CancellationToken.None,65536);
        scan.Run();
        Assert(scan.Groups.Count==2,"shared titles grouped across roots and casing");
        var builds=scan.Groups.Single(g=>!g.IsDuplicate);
        Assert(builds.Files.Count==2 && builds.Files.Select(f=>f.Rule.Root).Distinct().Count()==2,"group keeps individual build roots");
        var copies=scan.Groups.Single(g=>g.IsDuplicate);
        var pair=copies.Files.First(f=>f.Copies.Length==2).Copies;
        var triple=copies.Files.First(f=>f.Copies.Length==3).Copies;
        pair[0].Selected=true;
        Assert(!pair[1].CanSelect && triple.All(f=>f.CanSelect),"independent keepers under one title");
        var simulated=new Outcome();
        simulated.Removed.Add(pair[0]);simulated.Removed.Add(triple[0]);
        scan.ApplyOutcome(simulated);
        var remaining=scan.Groups.Single(g=>g.IsDuplicate);
        Assert(remaining.Files.SequenceEqual(triple.Skip(1)) && remaining.Files.All(f=>f.Copies.Length==2 && !f.Selected),"recalculate each hash after partial cleanup");
    }
    sealed class FileStreamWithAds:IDisposable
    {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr sec,uint mode,uint attrs,IntPtr template);
        readonly Microsoft.Win32.SafeHandles.SafeFileHandle h;
        internal FileStreamWithAds(string path){h=CreateFileW(path,0x40000000,0,IntPtr.Zero,1,128,IntPtr.Zero);if(h.IsInvalid)throw new IOException("Cannot create test stream");}
        public void Dispose(){h.Dispose();}
    }
    [STAThread] public static int Main(string[] args)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        try
        {
            if(args.Length==0){Check();return 0;}
            if(args[0]=="scan")
            {
                var sw=Stopwatch.StartNew();
                var s=new Scan(new Rules(Rules.Home),false,CancellationToken.None);
                using(var tick=new Timer(_=>Console.WriteLine(sw.Elapsed+" "+s.Stats.Summary),null,5000,10000))s.Run();
                Console.WriteLine(sw.Elapsed+" "+s.Stats.Summary);
                Console.WriteLine("Groups "+s.Groups.Count+" files "+s.Groups.Sum(g=>g.Files.Count)+" eligible "+s.Groups.Sum(g=>g.Files.Count(f=>f.Allowed)));
                return 0;
            }
            if(args[0]=="link")
            {
                var root=Join(work,"link-test");
                var s=new Scan(new Rules(root,root),false,CancellationToken.None);s.Run();
                Assert(s.Stats.Links>0 && s.Groups.Count==0,"junction excluded");
                try{using(var h=new Chain(Join(root,"junction")))throw new Exception("junction opened");}
                catch(IOException){Console.WriteLine("OK junction guard");}
                return 0;
            }
            if(args[0]=="ui"){ Ui(); return 0; }
            return 1;
        }
        catch(Exception e){Console.WriteLine(e);return 1;}
    }
    static partial void Ui();
}
