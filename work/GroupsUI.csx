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
 var scope=Path.Combine(work,"groups-"+Guid.NewGuid().ToString("N").Substring(0,12));
 if(!Directory.Exists(work)||Path.GetFileName(work)!="work"||Directory.Exists(scope)||!File.Exists(Path.Combine(work,"GroupsUI.csx")))throw new Exception("Test scope");
 var paths=new List<string>();
 string Seed(string name,char c,int length){
    string p=Path.Combine(scope,name);
    Directory.CreateDirectory(Path.GetDirectoryName(p));
    using(var file=new FileStream(p,FileMode.CreateNew,FileAccess.Write))
    using(var writer=new StreamWriter(file))writer.Write(new string(c,length));
    paths.Add(p);return p;
 }
 void Assert(bool value,string label){if(!value)throw new Exception("FAIL "+label);Console.WriteLine("OK "+label);}
 foreach(var name in new[]{"Alpha","Beta","Gamma"}){
   Seed(name+@"\Cargo.toml",'x',10);
   Seed(name+@"\target\debug\same.bin",'a',name.Length*1024);
   Seed(name+@"\package.json",'x',10);
   Seed(name+(name=="Beta"?@"\.NEXT":@"\.next")+@"\build.bin",'x',4096);
 }
 for(int i=0;i<5;i++)Seed(@"Data\"+(i+1)+(i<2?@"\mirror.bin":@"\MIRROR.bin"),i<2?'a':'b',131072);
 var app=App.Init(Path.Combine(scope,"preferences"));
 SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
 var scan=new Scan(new Rules(scope),true,CancellationToken.None);
 typeof(Scan).GetField("MinDuplicate",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(scan,65536L);
 scan.Run();
 Console.WriteLine("Scan "+scan.Stats.Summary);
 foreach(var g in scan.Groups)Console.WriteLine(g.Title+" "+g.Files.Count);
 Assert(scan.Groups.Count==3 && scan.Groups.Select(g=>g.Title).Distinct(Rules.CI).Count()==3,"each title once including different casing and paths");
 var rust=scan.Groups.Single(g=>g.Title=="Rust · target");
 Assert(rust.Files.Count==3 && rust.Bytes==14336 && rust.Files.Select(f=>f.Rule.Root).Distinct().Count()==3 && rust.Files.All(f=>scan.Rules.StillAllowed(f,scan.Rules.RecheckBuild(f.Rule))),"three build roots, correct size and original rules");
 Assert(scan.Groups.Single(g=>g.Title.StartsWith("Веб")).Files.Count==3,"case insensitive groups");
 var copies=scan.Groups.Single(g=>g.IsDuplicate);
 Assert(copies.Files.Count==5 && copies.Files.Select(f=>f.Rule.Digest).Distinct().Count()==2 && copies.Reason.Contains(Format.Size(393216)),"two independent duplicate sets with one header and correct extra space");
 Assert(copies.Files.All(f=>f.Note.Contains("Набор") && f.Copies.All(other=>other.Rule.Digest==f.Rule.Digest)),"original hashes retained and subsets labelled");
 var examples=rust.Files.Select((f,i)=>{
    var snap=f.Stamp;
    if(i==2)snap.Flags|=1;
    return new Item(f.Path,snap,new Rule(f.Rule.Root,"Смешанная группа","Тест","",i!=1));
 }).ToArray();
 var mixed=new Group(examples);
 Assert(mixed.Manual && mixed.Label=="Проверить" && examples[1].Detail=="Проверить" && !examples[2].CanSelect && examples[2].Detail=="Защищён","mixed risk and protection");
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
 void Save(string name){
    Pump();var v=(FrameworkElement)w.Content;
    var bmp=new RenderTargetBitmap((int)v.ActualWidth,(int)v.ActualHeight,96,96,PixelFormats.Pbgra32);
    bmp.Render(v);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
    using(var file=File.Create(Path.Combine(work,"grouped-"+name+".png")))png.Save(file);
 }
 w.Show();Pump();view.Scope=scope;view.Drive();view.Present(scan);Pump();
 Assert(rows.Items.Count==3 && !App.Find<Button>(w,"Preview").IsEnabled,"three groups and no preselection");
 Save("overview");
 Btn("Tab2");Click(ButtonFor(rust,"Files"));
 Assert(rust.VisibleFiles.Count==3 && w.OwnedWindows.Count==0 && Children<CheckBox>(rows).Count(c=>(string)c.Tag=="PickFile" && c.IsVisible)==3,"single inline list with all three projects");
 Save("rust");
 var filter=Children<TextBox>(rows).Single(t=>t.DataContext==rust && (string)t.Tag=="FilterFiles");
 filter.Text="Beta";Pump();
 var toggle=(Button)ButtonFor(rust,"ToggleAll");
 var pos=toggle.TranslatePoint(new Point(),w);var width=toggle.ActualWidth;
 Assert(toggle.Content.ToString()=="Выбрать всё","toggle starts with select all");
 Click(toggle);
 Assert(rust.Mark==true&&rust.Chosen==3&&toggle.Content.ToString()=="Убрать всё","toggle selects whole group with active filter");
 Assert(width==toggle.ActualWidth&&pos==toggle.TranslatePoint(new Point(),w),"same toggle position and size");
 Click(Children<CheckBox>(rows).Single(c=>c.IsVisible&&(string)c.Tag=="PickFile"));
 Assert(rust.Chosen==2&&toggle.Content.ToString()=="Выбрать всё","deselecting a file flips the toggle");
 Click(toggle);Click(toggle);
 Assert(rust.Chosen==0&&toggle.Content.ToString()=="Выбрать всё","toggle removes all selections");
 Click(Children<CheckBox>(rows).Single(c=>c.IsVisible&&(string)c.Tag=="PickFile"));
 Assert(rust.Files.Count(f=>f.Selected)==1 && rust.Mark==null && new Selection(rust.Files).Logical==4096,"filter and select only one folder");
 var partial=new Outcome();partial.Removed.Add(rust.Files.Single(f=>f.Selected));
 scan.ApplyOutcome(partial);view.Refresh();Pump();
 rust=scan.Groups.Single(g=>g.Title=="Rust · target");
 Assert(rust.Bytes==10240 && rust.Files.Count==2 && rust.Filter=="Beta" && rust.Expanded && rust.Mark==false,"partial outcome preserves panel, filter and totals");
 Btn("Reset");Btn("Tab3");
 Click(ButtonFor(copies,"Files"));Pump();
 Assert(rows.Items.Count==1 && Children<TextBlock>(rows).Count(t=>t.Text.StartsWith("Набор ") && t.IsVisible)>=4,"set labels shown inside one dropdown");
 Save("copies");
 var small=copies.Files.First(f=>f.Copies.Length==2).Copies;
 var big=copies.Files.First(f=>f.Copies.Length==3).Copies;
 small[0].Selected=true;big[0].Selected=true;view.Refresh();Pump();
 Assert(!small[1].CanSelect && big[1].CanSelect && big[2].CanSelect,"one independent keeper per set");
 var removed=new Outcome();removed.Removed.Add(small[0]);removed.Removed.Add(big[0]);
 scan.ApplyOutcome(removed);view.Refresh();Pump();
 copies=scan.Groups.Single(g=>g.IsDuplicate);
 Assert(copies.Files.Count==2 && copies.Files.All(f=>f.Copies.Length==2 && f.Rule.Digest==big[1].Rule.Digest && f.Detail=="" && !f.Selected) && copies.Reason.Contains(Format.Size(131072)),"singletons hidden, unrelated set retains correct peers, details and size");
 copies.Files[0].Selected=true;
 Assert(!copies.Files[1].CanSelect,"last remaining copy disabled");
 var final=new Outcome();final.Removed.Add(copies.Files[0]);scan.ApplyOutcome(final);
 Assert(!scan.Groups.Any(g=>g.IsDuplicate),"no singleton offered as a duplicate");
 scan.Groups.Clear();scan.Groups.Add(mixed);view.Present(scan);Pump();Btn("Tab1");
 Assert(rows.Items.Count==0,"mixed group not listed as safe");
 Btn("Tab2");Click(ButtonFor(mixed,"Files"));
 Click(App.Find<RadioButton>(w,"LightMode"));Click(ButtonFor(mixed,"Group"));
 Assert(mixed.Mark==true && examples[0].Selected && examples[1].Selected && !examples[2].Selected && new Selection(mixed.Files).Manual==1,"bulk selects eligible items only, manual risk counted");
 Save("mixed");
 Click(ButtonFor(mixed,"Group"));
 Assert(mixed.Mark==false && !examples.Any(f=>f.Selected),"group deselect works with protected members");
 Assert(paths.All(File.Exists),"no files removed, all outcomes simulated");
 w.Close();
}
int status=1;
var thread=new Thread(()=>{try{CheckGroups();status=0;}catch(Exception e){Console.WriteLine(e);}});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();thread.Join();
return status;
