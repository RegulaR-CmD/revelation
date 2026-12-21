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
#load "../Source/UI/Appearance.cs"
#load "../Source/UI/Navigation.cs"
#load "../Source/UI/FolderView.cs"
#load "../Source/UI/Dialogs.cs"
#load "../Source/UI/MainView.cs"
#load "../Source/UI/Settings.cs"
#load "../Source/UI/AnalysisView.cs"
#load "../Source/Services/StorageInspector.cs"
#load "../Source/App.cs"
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using System.Reflection;
using System.Collections.Generic;

static IEnumerable<T> Children<T>(DependencyObject node) where T:DependencyObject {
 for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){
   var child=VisualTreeHelper.GetChild(node,i);
   if(child is T value)yield return value;
   foreach(var sub in Children<T>(child))yield return sub;
 }
}
static void CheckGroups(){
 var work=Path.GetFullPath(@"..\work");
 var scope=Path.Combine(work,"system-"+Guid.NewGuid().ToString("N"));
 if(!Directory.Exists(work)||Path.GetFileName(work)!="work"||Directory.Exists(scope)||!File.Exists(Path.Combine(work,"SystemUI.csx")))throw new Exception("Test scope");
 var paths=new List<string>();
 string Seed(string name,char c,int length){
    string p=Path.Combine(scope,name);
    Directory.CreateDirectory(Path.GetDirectoryName(p));
    using(var file=new FileStream(p,FileMode.CreateNew,FileAccess.Write))
    using(var writer=new StreamWriter(file))writer.Write(new string(c,length));
    paths.Add(p);return p;
 }
 void Assert(bool value,string label){if(!value)throw new Exception("FAIL "+label);Console.WriteLine("OK "+label);}

 var expected=new[]{@"Windows\Installer\alpha.msi",@"Windows\Installer\beta.MSP",@"Windows\Temp\file.tmp",
    @"Windows\SoftwareDistribution\Download\update.cab",@"Windows\SoftwareDistribution\Download\update.esd",
    @"ProgramData\Package Cache\Group\install.exe",@"ProgramData\Microsoft\VisualStudio\Packages\vs.msi",
    @"AMD\Drivers\setup.exe",@"Windows\MEMORY.DMP",@"Windows\Logs\old.log",@"Windows\Minidump\crash.dmp",
    @"ProgramData\Microsoft\Windows\WER\ReportQueue\report.wer"};
 var ignored=new[]{@"Windows\Installer\notapackage.part",@"Windows\System32\setup.exe",@"Windows\System32\bad.part",
    @"Windows\Temp\save.sav",@"ProgramData\Private\private.part",@"ProgramData\Package Cache\Skip\excluded.msi",
    @"Windows\Logs\current.log",@"Windows\Temp\download.partial",@"Windows\WinSxS\tester.msi",@"Windows\Installer\cache.dll",
    @"Windows\Temp\app.exe",@"ProgramData\Package Cache\Group\uninstall.exe",@"Windows\else.dmp"};
 var normal=new[]{@"Downloads\other.part",@"Game\Assets\A.foo",@"Game\Packages\P.foo",@"Game\ProjectSettings\S.foo",
    @"Game\Library\artifact.bin",@"Unity\Caches\bee\build.bin",@"UnityHub\Code Cache\a.bin",@"UnityHub\GPUCache\b.bin"};
 string Here(string file)=>Path.Combine(scope,file);
 foreach(var file in expected.Concat(ignored).Concat(normal)){
    var p=Seed(file,'h',8192-paths.Count*8);
    if(p.EndsWith("old.log"))File.SetLastWriteTimeUtc(p,DateTime.UtcNow.AddDays(-40));
 }
 var app=App.Init(Here("preferences"));
 SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
 var disabled=new Rules(scope);
 var off=new Scan(disabled,false,CancellationToken.None);off.Run();
 Assert(!off.Groups.Any(g=>g.IsSystem)&&!off.Groups.SelectMany(g=>g.Files).Any(f=>ignored.Concat(expected).Select(Here).Contains(f.Path)),"system scope off by default");
 Scan Search(bool quick){
    var opts=new ScanOptions{IncludeSystem=true,Fast=quick,Excluded=new[]{Here(@"ProgramData\Package Cache\Skip")}};
    var rules=new Rules(scope,opts);
    var flags=BindingFlags.NonPublic|BindingFlags.Instance;
    typeof(Rules).GetMethod("RegisterMachine",flags).Invoke(rules,new object[]{Here("Windows"),Here("ProgramData"),scope});
    void Cache(string suffix,string title)=>typeof(Rules).GetMethod("Cache",flags).Invoke(rules,new object[]{scope,suffix,title,"Риск",false});
    Cache(@"Unity\Caches\bee","Unity · Bee");Cache(@"UnityHub\Code Cache","UnityHub · Code Cache");Cache(@"UnityHub\GPUCache","UnityHub · GPUCache");
    var result=new Scan(rules,true,CancellationToken.None);result.Run();return result;
 }
 var scan=Search(false);
 foreach(var s in new[]{scan,Search(true)}){
    var matches=s.Groups.SelectMany(g=>g.Files).ToArray();
    var system=matches.Where(f=>f.IsSystem).ToArray();
    var diff=new HashSet<string>(system.Select(f=>f.Path),Rules.CI);diff.SymmetricExceptWith(expected.Select(Here));
    Assert(diff.Count==0&&system.Length==expected.Length,"system matches and count ("+s.Rules.Options.Fast+") "+string.Join(", ",diff));
    Assert(!matches.Any(f=>ignored.Select(Here).Contains(f.Path)),"no fallback, protected branches and exclusions");
    Assert(!s.Groups.Any(g=>g.IsAmbiguous&&g.Files.Any(p=>p.Path.StartsWith(Here("Windows"))||p.Path.StartsWith(Here("ProgramData")))),"system areas never become generic findings");
    Assert(system.All(f=>!f.Selected&&f.Manual&&!disabled.StillAllowed(f)),"no implicit selection or cross-scan permission");
    Assert(system.All(f=>f.Allowed==(f.Rule.Area!=MachineArea.Update)&&s.Rules.StillAllowed(f)==f.Allowed),"package eligibility rechecked and Windows Update read only");
 }
 var view=new MainView();Window w=view.Win;w.ShowActivated=false;w.ShowInTaskbar=false;app.MainWindow=w;
 var rows=App.Find<ListBox>(w,"Rows");
 void Pump(int ms=60){
   var frame=new DispatcherFrame();
   var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
   t.Tick+=(o,e)=>{t.Stop();frame.Continue=false;};
   t.Start();Dispatcher.PushFrame(frame);w.UpdateLayout();
 }
 void Click(ButtonBase b){
   if(!b.IsVisible||!b.IsEnabled)throw new Exception("Unavailable element "+b.Name);
   b.GetType().GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(b,null);Pump();
 }
 void Btn(string n){Click(App.Find<Button>(w,n));}
 ButtonBase ButtonFor(Group g,string tag)=>Children<ButtonBase>(rows).Single(b=>b.DataContext==g && (string)b.Tag==tag);
 void Save(string name,FrameworkElement target=null){
    Pump();var v=(FrameworkElement)w.Content;
    var bmp=new RenderTargetBitmap((int)v.ActualWidth,(int)v.ActualHeight,96,96,PixelFormats.Pbgra32);
    bmp.Render(v);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
    using(var file=File.Create(Path.Combine(work,"system-"+name+".png")))png.Save(file);
 }

 w.Show();Pump();view.Scope=scope;view.Drive();view.Present(scan);Pump();
 Group[] Shown()=>rows.Items.Cast<Group>().ToArray();
 Assert(Shown().Length>0&&Shown().All(g=>!g.IsSystem),"ordinary results isolated");
 Btn("Tab2");Assert(Shown().All(g=>!g.IsSystem),"review excludes system");
 Btn("Tab5");
 Assert(Shown().Length==scan.Groups.Count(g=>g.IsSystem)&&Shown().All(g=>g.IsSystem&&g.Label=="Системное"),"separate system tab");
 Save("tab");
 var installer=Shown().Single(g=>g.Title=="Windows · Installer");
 rows.ScrollIntoView(installer);Pump();Click(ButtonFor(installer,"Files"));Click(ButtonFor(installer,"ToggleAll"));
 Assert(installer.Chosen==2&&installer.ToggleLabel=="Убрать всё","system group toggle");
 Save("selected");Btn("Tab4");
 Assert(Shown().Single()==installer,"selected shows exactly one group");
 Btn("Preview");var confirm=Sheet.Top(w).Root;
 var apply=App.Find<Button>(confirm,"Apply");var risk=App.Find<CheckBox>(confirm,"Risk");
 Assert(!apply.IsEnabled&&risk.IsVisible&&risk.IsChecked!=true&&App.Find<ListBox>(confirm,"Rows").Items.Cast<Item>().SequenceEqual(installer.Files),"system exact list, single risk flag");
 Save("review");Click(risk);Assert(apply.IsEnabled,"standard risk enables confirmation");
 Click(App.Find<Button>(confirm,"Cancel"));
 Assert(Sheet.Top(w)==null&&installer.Chosen==2,"cancel returns without changes");
 Btn("Tab5");
 void CheckText(){
    Assert(Children<TextBlock>(rows).Where(b=>b.Text=="Windows · Installer"||b.Text=="alpha.msi").Count(b=>b.Foreground==Appearance.BrushFor("Ink"))==2,"system titles and file names use normal text");
    Btn("Options");var settings=Sheet.Top(w);
    Assert(App.Find<CheckBox>(settings.Root,"IncludeSystem").Foreground==Appearance.BrushFor("Ink"),"system toggle uses normal text");
    settings.Close();Pump();
 }
 CheckText();Click(App.Find<RadioButton>(w,"LightMode"));Save("light");CheckText();
 Btn("Analysis");var modal=Sheet.Top(w).Root;
 Click((Button)App.Find<WrapPanel>(modal,"Navigation").Children[1]);Pump(180);
 var data=App.Find<ListBox>(modal,"DataRows");
 var apps=data.Items.Cast<AnalysisView.Row>().Where(r=>r.Title.StartsWith("Unity")).ToArray();
 Assert(apps.Length==2&&apps.Single(r=>r.Title=="Unity").Detail.Contains("Unity · Bee")&&apps.Single(r=>r.Title=="Unity").Detail.Contains("Unity · Library"),"Unity grouped across project and cache");
 Assert(apps.Single(r=>r.Title=="UnityHub").Detail.Contains("UnityHub · Code Cache")&&apps.Single(r=>r.Title=="UnityHub").Detail.Contains("UnityHub · GPUCache"),"UnityHub separate");
 Save("unity");Click(App.Find<Button>(modal,"Done"));
 Assert(Sheet.Top(w)==null&&app.Windows.Count==1&&paths.All(File.Exists),"back arrow and all synthetic files intact");
 w.Close();
}
int status=1;
var thread=new Thread(()=>{try{CheckGroups();status=0;}catch(Exception e){Console.WriteLine(e);}});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();thread.Join();
return status;
