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
 var scope=Path.Combine(work,"analysis-"+Guid.NewGuid().ToString("N").Substring(0,12));
 if(!Directory.Exists(work)||Path.GetFileName(work)!="work"||Directory.Exists(scope)||!File.Exists(Path.Combine(work,"AnalysisUI.csx")))throw new Exception("Test scope");
 var paths=new List<string>();
 string Seed(string name,char c,int length){
    string p=Path.Combine(scope,name);
    Directory.CreateDirectory(Path.GetDirectoryName(p));
    using(var file=new FileStream(p,FileMode.CreateNew,FileAccess.Write))
    using(var writer=new StreamWriter(file))writer.Write(new string(c,length));
    paths.Add(p);return p;
 }
 void Assert(bool value,string label){if(!value)throw new Exception("FAIL "+label);Console.WriteLine("OK "+label);}

 var files=new[]{@"Downloads\a.part",@"Downloads\b.part",@"Alpha\logs\alpha.log.2.gz",@"Alpha\logs\alpha.log",@"Tool\Cache\store.bin",@"Tool\app-1.0\app.bin",@"Tool\app-2.0\app.bin",@"Documents\archive.bin",@"SDK\local\build\content.bin",@"Games\ShaderCache\game.bin",@"Virtual\example.vhdx",@"Secure\private.part",@"Search\Asset\records.dmp",@"Demo\demo.csproj",@"Demo\obj\project.assets.json"};
 for(int i=0;i<files.Length;i++){
    var path=Seed(files[i],(char)('a'+i),1024*(i+1));
    if(i==2||i==3)File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddDays(-55));
 }
 var app=App.Init(Path.Combine(scope,"preferences"));
 SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
 var opts=new ScanOptions{Workers=4,Excluded=new[]{Path.Combine(scope,"Secure")}};
 LocalState.SaveExclusions(opts.Excluded);LocalState.SaveExclusions(opts.Excluded);
 Assert(LocalState.Exclusions().SequenceEqual(opts.Excluded),"persistent exclusions round trip");
 Scan ScanIt(bool quick=false){
   var op=opts.Copy();op.Fast=quick;
   var result=new Scan(new Rules(scope,op),false,CancellationToken.None);
   result.Run();return result;
 }
 var first=ScanIt();
 Assert(first.Report.Manifests.Count==1,"project metadata collected");
 Assert(first.Groups.Any(g=>g.Files.Any(f=>f.Rule.Kind==Kind.Rotated && f.Manual)),"archived logs");
 Assert(first.Groups.SelectMany(g=>g.Files).Single(f=>f.Rule.Kind==Kind.Rotated).Explanation.Contains("Рядом найден журнал alpha.log"),"rotation linked to main log");
 Assert(!first.Groups.Any(g=>g.Files.Any(f=>f.Name=="private.part"))&&first.Report.Omissions.Any(x=>x.Title=="Ваши исключения"),"private folder excluded");
 Assert(first.Report.Notes.Any(n=>n.Title.StartsWith("Параллельные"))&&first.Report.Notes.Any(n=>n.Title.StartsWith("Похож")),"version and unknown cache findings");
 Assert(first.Report.Sizes[scope]==(120-12)*1024,"mapped size exact");
 Assert(ScanIt(true).Report.Sizes[scope]<first.Report.Sizes[scope],"quick scan bounds");
 var more=Seed(@"Downloads\Deep\Nest\additional.part",'a',17000);
 Seed(@"UnrealEngine\5.3\old version.bin",'u',180000);
 Seed(@"UnrealEngine\5.4\current.bin",'u',240000);
 Seed(@"UnrealEngine\5.4\SaveGame.bin",'s',16);
 Seed(@"UnrealEngine\5.4\notes.docx",'s',16);
 Seed(@"UnrealEngine\5.4\code.cs",'s',16);
 Seed(@"Tool\app-2.0\crash.dmp",'q',1200);
 var scan=ScanIt();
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
    using(var file=File.Create(Path.Combine(work,"analysis-"+name+".png")))png.Save(file);
 }

 void Dialog(string name,Action<FrameworkElement> inspect){
    Btn(name);var sheet=Sheet.Top(w);
    Assert(sheet!=null&&app.Windows.Count==1&&w.OwnedWindows.Count==0,name+" is inline");
    inspect(sheet.Root);
    if(sheet.IsOpen)sheet.Close();
    Pump();
 }
 w.Show();Pump();view.Scope=scope;view.Drive();Save("welcome");
 Dialog("Mode",modal=>{
    Click(App.Find<Button>(modal,"Add"));Pump(160);
    var picker=Sheet.Top(w);Assert(app.Windows.Count==1&&App.Find<ListBox>(picker.Root,"Contents").Items.Count>0,"folder picker inside settings");
    Click(App.Find<Button>(picker.Root,"Cancel"));
    Click(App.Find<Button>(modal,"Fast"));
    Click(App.Find<Button>(modal,"Size10"));
    Click(App.Find<Button>(modal,"Workers4"));
    Save("settings",modal);Click(App.Find<Button>(modal,"Save"));
 });
 Assert(App.Find<CheckBox>(w,"Dup").IsChecked==true && App.Find<Button>(w,"Mode").Content.ToString().Contains("Быстрый"),"options applied");
 view.Present(scan);Pump();
 Btn("Tab6");
 var notes=rows.Items.Cast<Group>().ToArray();
 var versions=notes.Single(x=>x.Title=="Параллельные версии - UnrealEngine");
 Assert(notes.Length==scan.Groups.Count(x=>x.IsAmbiguous)&&notes.All(x=>x.Manual&&x.Label=="Неоднозначные"&&x.Mark==false),"separate findings and every finding marked for review");
 Assert(versions.Bytes==420048&&versions.ManualCount==5&&App.Find<Button>(w,"Tab6").Content.ToString().StartsWith("Неоднозначные"),"two versions under one application");
 Assert(versions.Files.Count==5&&versions.Files.All(f=>f.Allowed&&f.Manual&&f.Rule.Kind==Kind.Ambiguous&&scan.Rules.StillAllowed(f)),"all file types in the review group are selectable and rechecked");
 Assert(notes.Any(x=>x.Title=="Похож на служебный каталог - Tool")&&notes.Any(x=>x.Title=="Виртуальный диск - example.vhdx"),"feature and object grouping");
 Assert(notes.Where(x=>x.Title.StartsWith("Виртуальный")||x.Title.StartsWith("Управляемое")).Count(x=>x.CanMark&&x.Files.All(f=>scan.Rules.StillAllowed(f)))==2,"managed files and virtual disks need manual review");
 Click(ButtonFor(versions,"Files"));Save("findings");
 string currentPath=Path.Combine(scope,@"UnrealEngine\5.3");
 Click(ButtonFor(versions,"OpenFolder"));
 var places=Sheet.Top(w).Root;var folders=App.Find<ListBox>(places,"Contents");
 Assert(folders.Items.Count==2&&app.Windows.Count==1,"group button lists all locations inline");
 App.Find<TextBox>(places,"Address").Text="5.4";Pump();Assert(folders.Items.Count==1,"filter locations");
 Click(Children<Button>(folders).Single(b=>(string)b.Tag=="Visit"));Pump(190);
 Assert(App.Find<ListBox>(Sheet.Top(w).Root,"Contents").Items.Count==4,"group folder opens the selected path");
 Click(App.Find<Button>(Sheet.Top(w).Root,"Cancel"));Click(App.Find<Button>(places,"Cancel"));
 ButtonBase FileButton(Item file,string tag)=>Children<ButtonBase>(rows).Single(b=>b.DataContext==file&&(string)b.Tag==tag);
 var oldFile=versions.Files.Single(f=>f.Name=="old version.bin");
 Click(FileButton(oldFile,"OpenFolder"));Pump(160);
 Assert(((FolderView.Entry)App.Find<ListBox>(Sheet.Top(w).Root,"Contents").SelectedItem).Path==oldFile.Path,"file folder highlights that file");
 Click(App.Find<Button>(Sheet.Top(w).Root,"Cancel"));
 Click(FileButton(oldFile,"PickFile"));Assert(versions.Chosen==1&&oldFile.Selected,"single file selection");
 Click(ButtonFor(versions,"ToggleAll"));Assert(versions.Chosen==5&&versions.ToggleLabel=="Убрать всё","toggle selects whole ambiguous group");
 Click(ButtonFor(versions,"ToggleAll"));Assert(versions.Chosen==0,"toggle clears ambiguous group");
 App.Find<TextBox>(w,"Query").Text=@"UnrealEngine\5.4";Pump(260);
 Assert(rows.Items.Count==1&&rows.Items[0]==versions,"findings path search");
 Btn("ClearQuery");Btn("TogglePaths");
 Assert(notes.All(x=>x.Expanded),"all finding groups expandable");
 Btn("TogglePaths");Btn("Tab0");
 Assert(rows.Items.Contains(versions)&&rows.Items.Count==scan.Groups.Count,"all includes ambiguous groups once");
 Btn("Tab2");Assert(!rows.Items.Cast<Group>().Any(x=>x.IsAmbiguous),"separate tab from usual review");
 Btn("Tab6");
 var tool=notes.Single(x=>x.Title=="Параллельные версии - Tool");
 var candidate=tool.Files.Single(f=>f.Name=="crash.dmp");
 Assert(candidate.Manual&&candidate.Owner==tool&&tool.Files.Count==3,"ordinary and new candidates share a single group");
 rows.ScrollIntoView(tool);Pump();
 Click(ButtonFor(tool,"Files"));Click(ButtonFor(tool,"ToggleAll"));Save("findingpick");
 Assert(tool.Mark==true&&candidate.Owner.Chosen==3&&candidate.Selected,"finding and ordinary file share one choice");
 Btn("Tab4");Assert(rows.Items.Count==1&&rows.Items.Contains(candidate.Owner),"each selected file in one primary group");
 Btn("Preview");var confirm=Sheet.Top(w).Root;
 Assert(App.Find<ListBox>(confirm,"Rows").Items.Count==3&&App.Find<ListBox>(confirm,"Rows").Items.Cast<Item>().Distinct().Count()==3&&App.Find<CheckBox>(confirm,"Risk").IsVisible&&!App.Find<Button>(confirm,"Apply").IsEnabled,"finding needs exact files and risk confirmation");
 var previewFolder=Children<Button>(App.Find<ListBox>(confirm,"Rows")).First(b=>(string)b.Tag=="OpenFolder");
 Click(previewFolder);Pump(150);Assert(Sheet.Top(w).Root!=confirm&&app.Windows.Count==1,"confirm list folder opens inline");
 Click(App.Find<Button>(Sheet.Top(w).Root,"Cancel"));
 Click(App.Find<Button>(confirm,"Cancel"));
 Btn("Tab6");rows.ScrollIntoView(tool);Pump();Click(ButtonFor(tool,"ToggleAll"));
 Assert(!candidate.Selected&&candidate.Owner.Chosen==0,"unselect finding clears primary group");
 Btn("Tab0");
 var inspect=new AnalysisView(w,scan);
 System.Diagnostics.ProcessStartInfo info=null;
 inspect.OpenDirectory(Path.Combine(scope,@"UnrealEngine\5.3"),x=>info=x);
 Assert(info!=null&&!info.UseShellExecute&&info.FileName.EndsWith(@"\explorer.exe")&&info.Arguments=="\""+currentPath+"\"","Explorer receives exact quoted local folder without shell");
 bool denied=false;
 try{inspect.OpenDirectory(work,x=>{throw new Exception("outside scope");});}catch(IOException){denied=true;}
 Assert(denied,"Explorer rejects outside map");
 var g=scan.Groups.Single(x=>x.Files.Any(f=>f.Name=="a.part"));
 Click(ButtonFor(g,"Files"));Click(ButtonFor(g,"Group"));
 g.Filter="additional";Pump();
 Assert(g.Shown==1 && g.Chosen==3 && App.Find<DockPanel>(w,"HiddenBar").IsVisible,"inner filter counts hidden selections");
 Save("hidden");
 Btn("ClearHidden");Assert(g.Chosen==1 && g.Files.Single(f=>f.Selected).Path==more,"clear only hidden marks");
 var preview=new Confirmation(w,g.Files.Where(f=>f.Selected).ToArray(),"Выбранные файлы","Тест",scan.Rules);
 _=preview.Show();Pump();
 var recycle=App.Find<CheckBox>(preview.Root,"Recycle");Click(recycle);
 Assert(App.Find<Button>(preview.Root,"Apply").Content.ToString().Contains("корзину")&&!App.Find<Button>(preview.Root,"Apply").IsEnabled,"recycle choice still requires explicit risk");
 Save("review",preview.Root);preview.Page.Close();Pump();
 Btn("Reset");
 Btn("Sort");
 var menu=InlineMenu.Active(w);
 Button Opt(int i)=>Children<Button>(menu.Child).Single(b=>(string)b.Tag=="Sort"+i);
 double width=menu.Child.ActualWidth;
 Group[] Shown()=>rows.Items.Cast<Group>().ToArray();
 void Directions(int i,Func<Group[],bool> ok){
     Click(Opt(i));var arr=Shown();
     Assert(ok(arr)&&menu.IsOpen&&width==menu.Child.ActualWidth,"sort direction "+App.Find<Button>(w,"Sort").Content);
 }
 Directions(0,a=>a.SequenceEqual(a.OrderBy(x=>x.Bytes)));
 Directions(0,a=>a.SequenceEqual(a.OrderByDescending(x=>x.Bytes)));
 Directions(1,a=>a.SequenceEqual(a.OrderBy(x=>x.Title,StringComparer.CurrentCultureIgnoreCase)));
 Save("sort");
 Directions(1,a=>a.SequenceEqual(a.OrderByDescending(x=>x.Title,StringComparer.CurrentCultureIgnoreCase)));
 Directions(2,a=>a.SequenceEqual(a.OrderByDescending(x=>x.ManualCount)));
 Directions(2,a=>a.SequenceEqual(a.OrderBy(x=>x.ManualCount)));
 Btn("Sort");Assert(!menu.IsOpen,"sort closes on second press");
 Btn("Sort");Click(Opt(0));Btn("Sort");
 Assert(app.Windows.Count==1&&Sheet.Top(w)==null,"no external windows");
 Dialog("Analysis",modal=>{
     var pages=App.Find<WrapPanel>(modal,"Navigation").Children.Cast<Button>().ToList();
     var map=App.Find<Canvas>(modal,"Map");
     Assert(map.Children.Count>3,"map has proportional areas");Save("map",modal);
     Click((Button)map.Children[0]);Assert(App.Find<Button>(modal,"Up").IsEnabled,"folder drilldown");
     Click(App.Find<Button>(modal,"Up"));
     for(int i=1;i<pages.Count;i++){
       Click(pages[i]);Save("tab"+i,modal);
       if(i==1){
          var data=App.Find<ListBox>(modal,"DataRows");
          var cmd=App.Find<WrapPanel>(modal,"Commands");
          AnalysisView.Row FindRow(string title)=>data.Items.Cast<AnalysisView.Row>().Single(r=>r.Title==title);
          void RowButton(AnalysisView.Row item,string tag="See"){
              data.ScrollIntoView(item);Pump();
              Click(Children<Button>(data).Single(b=>b.DataContext==item && (string)b.Tag==tag));
          }
          var name="Незавершённые загрузки";
          RowButton(FindRow(name)); Save("places",modal);
          Assert(data.Items.Count==2&&FindRow("Nest").Detail==Path.GetDirectoryName(more),"all application locations listed");
          RowButton(FindRow("Nest"),"Folder");Pump(200);
          var folder=Sheet.Top(w);
          Assert(App.Find<ListBox>(folder.Root,"Contents").Items.Count==1&&app.Windows.Count==1,"view folder inline");
          Save("folder");Click(App.Find<Button>(folder.Root,"Cancel"));
          RowButton(FindRow("Nest"));Save("crumbs",modal);
          var trail=App.Find<StackPanel>(modal,"Trail");
          Click(trail.Children.OfType<Button>().Single(b=>(string)b.Tag==Path.Combine(scope,"Downloads")));
          Assert((string)App.Find<TextBlock>(modal,"Current").ToolTip==Path.Combine(scope,"Downloads"),"breadcrumb opens exact ancestor");
          Click((Button)cmd.Children[0]);Assert(data.Items.Count==2,"return to folder list");
          Click((Button)cmd.Children[0]);Pump(90);
          Assert(FindRow(name)!=null,"return to apps");
       }
       if(i==2){
          var start=(Button)App.Find<WrapPanel>(modal,"Commands").Children[0];
          Click(start);Pump(650);
       }
       if(i==3)Assert(pages.Count==4&&pages[i].Content.ToString()=="Охват"&&!pages.Any(b=>b.Content.ToString()=="Находки"),"only four analysis pages");
     }
 });
 Click(App.Find<RadioButton>(w,"LightMode"));
 Assert(Appearance.ReadPreference(),"light theme saved in fixture");
 Dialog("Analysis",modal=>{Save("light",modal);Click(App.Find<Button>(modal,"Done"));});
 Assert(Sheet.Top(w)==null&&rows.IsVisible,"back arrow returns to results");
 Click(App.Find<RadioButton>(w,"DarkMode"));
 Assert(!Appearance.ReadPreference()&&File.ReadAllText(Path.Combine(scope,@"preferences\appearance.ini"))=="Theme=Dark","dark theme saved in fixture");
 tool.Expanded=true;
 var simulated=new Outcome();simulated.Removed.Add(candidate);scan.ApplyOutcome(simulated);
 var toolAfter=scan.Groups.Single(x=>x.Title==tool.Title);
 Assert(toolAfter.Bytes==tool.Bytes-candidate.Stamp.Length&&toolAfter.Files.Count==2&&toolAfter.Expanded,"simulated outcome recalculates both views");
 Assert(paths.All(File.Exists),"no fixture removed");w.Close();
}
int status=1;
var thread=new Thread(()=>{try{CheckGroups();status=0;}catch(Exception e){Console.WriteLine(e);}});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();thread.Join();
return status;
