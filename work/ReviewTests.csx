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
// Изолированная проверка очистки. В перечень могут попасть только созданные этим запуском файлы.
var work=Path.GetFullPath(@"..\work");
var root=Path.Combine(work,"review-"+Guid.NewGuid().ToString("N"));
if(Path.GetFileName(work)!="work"||Directory.Exists(root)||!File.Exists(Path.Combine(work,"ReviewTests.csx")))throw new Exception("Test scope");
using(var guard=new Native.Chain(work))Directory.CreateDirectory(root);
var made=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
string Seed(string rel,int n=64){
    var p=Path.GetFullPath(Path.Combine(root,rel));
    if(!p.StartsWith(root+@"\",StringComparison.Ordinal))throw new Exception("Outside fixture");
    Directory.CreateDirectory(Path.GetDirectoryName(p));
    using(var guard=new Native.Chain(Path.GetDirectoryName(p)))
    using(var stream=new FileStream(p,FileMode.CreateNew,FileAccess.Write))stream.SetLength(n);
    made.Add(p);return p;
}
void Check(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);Console.WriteLine("OK "+name);}
var version=Seed(@"Demo\5.3\old.unknown");
var noExt=Seed(@"Demo\5.3\NoExtension");
var config=Seed(@"Demo\5.4\nested\options.json");
var source=Seed(@"Demo\5.4\source.cs");
var empty=Seed(@"Demo\5.4\empty",0);
var changed=Seed(@"Demo\5.4\changed.bin");
var busy=Seed(@"Demo\5.4\busy.tmp");
var excluded=Seed(@"Demo\5.4\Ignore\excluded.bin");
var disk=Seed(@"Docker\wsl\fake.vhdx");
var store=Seed(@"Docker\state.db");
var other=Seed(@"Personal\source.cs");
var normal=Seed(@"Downloads\paused.part");
var rules=new Rules(root,new ScanOptions{Excluded=new[]{Path.GetDirectoryName(excluded)}});
var scan=new Scan(rules,false,CancellationToken.None);scan.Run();
var all=scan.Groups.SelectMany(g=>g.Files).ToList();
Check(made.Count==all.Count+2&&all.All(f=>made.Contains(f.Path)&&!f.Selected)&&all.Select(f=>f.Path).Distinct().Count()==all.Count,"unique scoped files, no preselection, exclusions intact");
Check(!all.Any(f=>f.Path==other||f.Path==excluded)&&all.Single(f=>f.Path==normal).Owner.Label=="Проверить","ordinary rules unchanged outside review areas");
var group=scan.Groups.Single(g=>g.Title=="Параллельные версии - Demo");
Check(group.Files.Count==7&&group.ManualCount==7&&group.Label=="Неоднозначные"&&group.Files.All(f=>f.Allowed&&rules.StillAllowed(f)),"one group with mixed extensions, no extension and empty file");
var choice=new SelectionManager(scan.Groups);
foreach(var f in group.Files)f.Selected=true;
var exact=choice.Confirm(scan.Groups);
Check(exact.Length==7&&choice.Manual==7&&exact.All(f=>made.Contains(f.Path)),"manual count equals exact choice");
bool Blocked(bool confirmed,bool risk){
    try{Cleaning.Execute(rules,exact,confirmed,risk,new Meter(),CancellationToken.None);return false;}
    catch(InvalidOperationException){return true;}
}
Check(Blocked(false,true)&&Blocked(true,false)&&made.All(File.Exists),"no action without exact confirmation and risk");
File.AppendAllText(changed,"different");
var after=Seed(@"Demo\5.4\added-after-scan.bin");
Outcome outcome;
using(var hold=new FileStream(busy,FileMode.Open,FileAccess.Read,FileShare.None))
    outcome=Cleaning.Execute(rules,exact,true,true,new Meter(),CancellationToken.None);
Check(outcome.Deleted==5&&new[]{version,noExt,config,source,empty}.All(p=>!File.Exists(p)),"only five selected unchanged synthetic files removed");
Check(new[]{changed,busy,after,other,excluded,normal,disk,store}.All(File.Exists),"changed, busy, new, excluded and unselected files left alone");
scan.ApplyOutcome(outcome);
Check(scan.Groups.Single(g=>g.Title==group.Title).Files.Count==2&&scan.Groups.All(g=>g.Chosen==0),"partial outcome leaves two unmarked items");
var single=scan.Groups.SelectMany(g=>g.Files).Single(f=>f.Path==disk);
Check(single.IsAmbiguous&&single.Allowed&&single.Manual&&rules.StillAllowed(single)&&made.Contains(single.Path),"individual synthetic image eligible under manual review");
single.Selected=true;
var result=Cleaning.Execute(rules,new[]{single},true,true,new Meter(),CancellationToken.None);
scan.ApplyOutcome(result);
Check(result.Deleted==1&&!File.Exists(disk)&&File.Exists(store)&&!scan.Groups.SelectMany(g=>g.Files).Any(x=>x.Path==disk),"one synthetic image removed, neighboring storage intact");
