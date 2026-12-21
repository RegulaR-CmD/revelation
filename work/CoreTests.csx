#r "System.Xaml"
#r "System.Xml"
#r "System.Drawing"
#r "System.Windows.Forms"
#r "WindowsBase"
#r "PresentationCore"
#r "PresentationFramework"
#load "../Source/Safety/FileInspector.cs"
#load "../Source/Safety/DirectoryReader.cs"
#load "../Source/Services/DiskService.cs"
#load "../Source/Services/LocalState.cs"
#load "../Source/Core/Results.cs"
#load "../Source/Core/SelectionManager.cs"
#load "../Source/Core/Coverage.cs"
#load "../Source/Rules/SystemRules.cs"
#load "../Source/Rules/Rules.cs"
#load "../Source/Rules/Paths.cs"
#load "../Source/Rules/ApplicationRules.cs"
#load "../Source/Rules/BrowserRules.cs"
#load "../Source/Rules/DeveloperRules.cs"
#load "../Source/Core/Scanner.cs"
#load "../Source/Core/DuplicateFinder.cs"
#load "../Source/Safety/RetainedCopy.cs"
#load "../Source/Safety/WindowsBin.cs"
#load "../Source/Services/CleaningService.cs"
using System.Threading;
using System.IO;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Diagnostics;
[DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
static extern bool CreateHardLinkW(string path,string existing,IntPtr zero);
var work=Path.GetFullPath(@"..\work");
var root=Path.Combine(work,"core-"+Guid.NewGuid().ToString("N"));
if(Path.GetFileName(work)!="work" || Directory.Exists(root)||!File.Exists(Path.Combine(work,"CoreTests.csx")))throw new Exception();
Directory.CreateDirectory(root);
var made=new HashSet<string>();
string Seed(string rel,int n=64){
    var p=Path.GetFullPath(Path.Combine(root,rel));Directory.CreateDirectory(Path.GetDirectoryName(p));
    using(var s=new FileStream(p,FileMode.CreateNew,FileAccess.Write)){s.SetLength(n);s.WriteByte(3);}
    made.Add(p);return p;
}
void Check(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);Console.WriteLine("OK "+name);}
var targets=Enumerable.Range(0,2000).Select(i=>Seed("batch"+(i%12)+"/entry"+i+".part")).ToArray();
var shared=Seed("hard/original.part");
Check(CreateHardLinkW(Path.Combine(root,"hard","second.part"),shared,IntPtr.Zero),"hard link fixture");
Seed("Docker/build/project.part");
Seed("Docker/project/Cargo.toml");Seed("Docker/project/target/debug/game.exe");
Seed("Saved Games/state.part");
Seed("exclude/excluded.part");
var a=Seed("dups/a.bin",10485760);var b=Seed("dups/b.bin",10485760);var c=Seed("dups/c.bin",10485760);
using(var file=new FileStream(c,FileMode.Open,FileAccess.Write)){file.Seek(-1,SeekOrigin.End);file.WriteByte(5);}
Scan Run(int threads,bool dup){
    var t=Stopwatch.StartNew();
    var opt=new ScanOptions{Workers=threads,MinMb=10,Excluded=new[]{Path.Combine(root,"exclude")}};
    var scan=new Scan(new Rules(root,opt),dup,CancellationToken.None);scan.Run();
    Console.WriteLine("threads "+threads+" dup "+dup+" elapsed "+t.ElapsedMilliseconds+" ms | "+scan.Report.Metrics);
    return scan;
}
var single=Run(1,false);var duo=Run(2,false);var four=Run(4,false);
string[] Paths(Scan data)=>data.Groups.SelectMany(g=>g.Files).Select(f=>f.Path).OrderBy(p=>p).ToArray();
Console.WriteLine("Matches "+Paths(single).Length+" hardlinks "+single.Stats.Hard+" extra "+string.Join(", ",Paths(single).Except(targets).Take(4)));
Check(single.Groups.Where(g=>!g.IsAmbiguous).SelectMany(g=>g.Files).Select(f=>f.Path).OrderBy(x=>x).SequenceEqual(targets.OrderBy(x=>x))&&single.Stats.Hard==2,"no hardlinks, exclusions or excluded folders");
var managed=single.Groups.Single(g=>g.IsAmbiguous);
Check(managed.Files.Count==3&&managed.Files.All(f=>!f.Selected&&f.Manual&&f.Path.StartsWith(Path.Combine(root,"Docker"))&&single.Rules.StillAllowed(f)),"managed folder exclusively under manual review");
Check(single.Report.Counts["Жёсткие ссылки"]==2&&single.Report.UnmatchedFolders.Single().Bytes==31457280,"coverage and unclassified branch");
Check(Paths(single).SequenceEqual(Paths(duo))&&Paths(single).SequenceEqual(Paths(four))&&single.Report.Sizes[root]==four.Report.Sizes[root],"equivalent paths and sizes for 1, 2 and 4 workers");
var cold=Run(2,true);var warm=Run(2,true);
Check(cold.Report.ReadBytes>30000000 && warm.Report.ReadBytes==0 && warm.Report.CacheHits==6,"session digest cache and shortlisting");
Check(cold.Report.SampleBytes==3*65536&&cold.Report.ReadBytes-cold.Report.SampleBytes==31457280&&cold.Report.FullTicks>0&&cold.Report.SampleTicks>0,"separate sample and full metrics");
var matches=warm.Groups.Single(g=>g.IsDuplicate).Files;
Check(matches.Count==2 && matches.All(f=>f.Path==a||f.Path==b),"full content, distinct final byte");
using(var s=new FileStream(a,FileMode.Open,FileAccess.Write)){s.Seek(-1,SeekOrigin.End);s.WriteByte(7);}
var changed=Run(2,true);
Check(!changed.Groups.Any(g=>g.IsDuplicate) && changed.Report.ReadBytes>0,"cache invalidation");
var chosen=matches.Single(f=>f.Path==b);chosen.Selected=true;
var denied=Cleaning.Execute(warm.Rules,new[]{chosen},true,true,new Meter(),CancellationToken.None);
Check(denied.Deleted==0 && File.Exists(b),"changed keeper stops deletion");
var list=changed.Groups.SelectMany(g=>g.Files).Where(f=>f.Path==targets[0]||f.Path==targets[1]).ToArray();
Check(list.Length==2&&list.All(f=>made.Contains(f.Path)),"only synthetic objects selected");
foreach(var f in list)f.Selected=true;
bool refused=false;try{Cleaning.Execute(changed.Rules,list,false,true,new Meter(),CancellationToken.None);}catch(InvalidOperationException){refused=true;}
Check(refused,"no cleanup without consent");
File.AppendAllText(targets[0],"test-data");
using(var hold=new FileStream(targets[1],FileMode.Open,FileAccess.Read,FileShare.None)){
 var skipped=Cleaning.Execute(changed.Rules,list,true,true,new Meter(),CancellationToken.None);
 Check(skipped.Deleted==0&&skipped.Lines.Count==2,"changed and busy fixtures skipped");
}
Check(made.All(File.Exists),"fixture files intact");
