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
var dir=Path.GetFullPath(@"..\work");
var folder=Path.Combine(dir,"bin-"+Guid.NewGuid().ToString("N"));
if(Path.GetFileName(dir)!="work" || Directory.Exists(folder) || !File.Exists(Path.Combine(dir,"RecycleTest.csx")))throw new Exception();
Directory.CreateDirectory(folder);
var p=Path.Combine(folder,"Revelation-SYNTHETIC-"+Guid.NewGuid().ToString("N")+".part");
using(var s=new FileStream(p,FileMode.CreateNew,FileAccess.Write))using(var w=new StreamWriter(s))w.Write("Revelation test fixture only");
var scan=new Scan(new Rules(folder),false,CancellationToken.None);
scan.Run();
var file=scan.Groups.Single().Files.Single();
if(file.Path!=p||file.Rule.Kind!=Kind.Fragment||!File.Exists(p)||file.Stamp.Index!=Native.Inspect(p).Index) throw new Exception("Test file mismatch");
file.Selected=true;
var guard=new WindowsBin.Guard(file,CancellationToken.None);
if(guard.PreDeleteItem(0,null)>=0)throw new Exception("No permanent fallback allowed");
var result=new Outcome();
Cleaning.Run(scan.Rules,new[]{file},true,true,new Meter(),CancellationToken.None,result,true).GetAwaiter().GetResult();
foreach(string line in result.Lines)Console.WriteLine(line);
Console.WriteLine("Recycled: "+result.Deleted+" exists: "+File.Exists(p));
if(result.Deleted!=1||File.Exists(p))throw new Exception("Shell transfer not confirmed");
