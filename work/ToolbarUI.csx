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
static void TestToolbar(){
 var work=Path.GetFullPath(@"..\work");
 var scope=Path.Combine(work,"panel-"+Guid.NewGuid().ToString("N"));
 var downloads=Path.Combine(scope,"Downloads");
 if(!Directory.Exists(work)||Path.GetFileName(work)!="work"||Directory.Exists(scope)||!File.Exists(Path.Combine(work,"ToolbarUI.csx")))throw new Exception("Test scope");
 Directory.CreateDirectory(downloads);
 var paths=new[]{"setup.exe","Report.part","example.incomplete","test.dmp","ExampleSetup.exe"}.Select(n=>Path.Combine(downloads,n)).ToArray();
 foreach(var p in paths)using(var stream=new FileStream(p,FileMode.CreateNew,FileAccess.Write))using(var writer=new StreamWriter(stream))writer.Write("test-data");
 var app=App.Init(Path.Combine(scope,"preferences"));
 SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
 var view=new MainView();
 Window w=view.Win;
 w.ShowActivated=false; w.ShowInTaskbar=false; app.MainWindow=w;
 Button btn(string s)=>App.Find<Button>(w,s);
 TextBlock label(string s)=>App.Find<TextBlock>(w,s);
 CheckBox check(string s)=>App.Find<CheckBox>(w,s);
 var query=App.Find<TextBox>(w,"Query");
 var footer=App.Find<Border>(w,"Footer");
 var rows=App.Find<ListBox>(w,"Rows");
 void Pump(int ms=40){
     var frame=new DispatcherFrame();
     var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
     t.Tick+=(o,e)=>{t.Stop();frame.Continue=false;};
     t.Start();Dispatcher.PushFrame(frame);w.UpdateLayout();
 }
 void Press(ButtonBase b){
    if(!b.IsEnabled||!b.IsVisible)throw new Exception(b.Name+" is disabled or invisible");
    b.GetType().GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(b,null);
 }
 void Click(string s){Press(btn(s));Pump();}
 void Assert(bool passed,string name){if(!passed)throw new Exception("FAIL "+name);Console.WriteLine("OK "+name);}
 void Mode(bool light){
    Press(App.Find<RadioButton>(w,light?"LightMode":"DarkMode"));Pump(80);
    Assert(Appearance.IsLight==light && Appearance.ReadPreference()==light,"switched theme + remembered");
 }
 void Save(string name){
    Pump();var v=(FrameworkElement)w.Content;
    var bmp=new RenderTargetBitmap((int)v.ActualWidth,(int)v.ActualHeight,96,96,PixelFormats.Pbgra32);
    bmp.Render(v);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
    using(var file=File.Create(Path.Combine(work,"panel-"+name+".png")))png.Save(file);
 }
 void SetScope(string folder){
    typeof(MainView).GetMethod("SetScope",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(view,new object[]{folder});Pump();
    Assert(view.Scope==folder,"changed current scope");
 }
 void WaitForScan(){
    for(int n=0;n<150&&!rows.IsVisible;n++)Pump();
    Assert(footer.IsVisible && rows.IsVisible && btn("Search").IsVisible && !btn("Start").IsVisible,"results mode with toolbar and footer");
 }
 void ApplyExact(params string[] approved){
    bool checkedList=false;
    void ConfirmSynthetic(){
        var panel=Sheet.Top(w);
        var dialog=panel.Root;
        Assert(w.OwnedWindows.Count==0&&Application.Current.Windows.Count==1,"confirmation inside same window");
        var shown=App.Find<ListBox>(dialog,"Rows").Items.Cast<Item>().ToArray();
        if(view.Scope!=scope || shown.Length==0 || !shown.Select(f=>f.Path).OrderBy(s=>s).SequenceEqual(approved.OrderBy(s=>s)) ||
           shown.Any(f=>!paths.Contains(f.Path)||Path.GetDirectoryName(f.Path)!=downloads)){panel.Close();return;}
        var apply=App.Find<Button>(dialog,"Apply");
        if(apply.IsEnabled || !App.Find<Border>(dialog,"Warning").IsVisible){panel.Close();return;}
        Press(App.Find<CheckBox>(dialog,"Risk"));
        if(!apply.IsEnabled){panel.Close();return;}
        checkedList=true;Press(apply);
    }
    Press(btn("Preview"));Pump();ConfirmSynthetic();
    Assert(checkedList,"only the exact newly created test path(s) + manual warning");
    bool finished=false;
    var frame=new DispatcherFrame();
    var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(90)};
    var limit=DateTime.UtcNow.AddSeconds(15);
    t.Tick+=(o,e)=>{
       var log=Sheet.Top(w);
       if(log!=null){
           var body=((DockPanel)log.Root).Children.OfType<TextBox>().Single().Text;
           finished=approved.All(p=>body.Contains(p)) && body.Contains("Удалено");
           log.Close();frame.Continue=false;
       }
       if(DateTime.UtcNow>limit)frame.Continue=false;
    };
    t.Start();Dispatcher.PushFrame(frame);t.Stop();Pump();
    Assert(finished && !btn("Preview").IsEnabled && w.IsVisible,"visible result window, log and cleared marks");
    WaitForScan();
 }
 w.Show();Pump();
 Assert(!footer.IsVisible&&!query.IsVisible&&!btn("Search").IsVisible,"welcome screen");
 Click("Choose");Assert(view.Locations.IsOpen,"start menu");
 Click("Choose");Assert(!view.Locations.IsOpen,"close start menu");
 SetScope(scope);Press(check("Dup"));Pump();
 Click("Start");WaitForScan();
 Assert(rows.Items.Count==3 && check("ResultDup").IsChecked==true && btn("Tab3").IsVisible,"initial scan + duplicate setting");
 Assert(label("UsageTitle").Text.Contains("%") && label("UsedSpace").Text.Contains(" из "),"disk usage");
 Assert(w.FindName("New")==null,"no old button");
 Save("dark");
 Click("ResultChoose");Assert(view.Locations.IsOpen && view.Locations.PlacementTarget==btn("ResultChoose"),"toolbar menu");
 Click("ResultChoose");Assert(!view.Locations.IsOpen,"repeat click collapses");
 Mode(true);Save("light");
 w.Width=830;w.Height=535;Pump();Save("small");
 Assert(btn("ResultChoose").ActualWidth>180 && btn("Search").ActualWidth>70,"narrow layout");
 w.Width=1040;w.Height=685;Mode(false);
 Press(check("ResultDup"));Pump();Assert(check("Dup").IsChecked==false && btn("Tab3").IsVisible,"independent current scan and next scan settings");
 SetScope(downloads);Assert(label("PreviousScope").IsVisible && label("PreviousScope").Text.Contains(scope) && rows.Items.Count==3,"old results labelled until search");
 Save("pending");
 SetScope(scope);Assert(!label("PreviousScope").IsVisible,"same folder");
 Click("Search");WaitForScan();Assert(rows.Items.Count==3 && !btn("Tab3").IsVisible,"new search respects new settings");
 var prior=rows.Items[0];
 Press(btn("Search"));
 Assert(!footer.IsVisible&&btn("Stop").IsVisible,"no footer during search");
 Press(btn("Stop"));WaitForScan();
 Assert(rows.Items[0]==prior && label("Stats").Text.Contains("остановлен"),"cancel rescan retains the previous results");
 Click("Search");WaitForScan();
 query.Text="Незаверш";
 for(int i=0;i<100&&rows.Items.Count!=1;i++)Pump();
 Assert(rows.Items.Count==1,"search finished with just one group. Found "+string.Join(" | ",rows.Items.Cast<Group>().Select(g=>g.Title)));
 var group=rows.Items.Cast<Group>().Single();
 Assert(group.Files.Count==2 && group.Files.All(f=>paths.Contains(f.Path)),"filter to test downloads");
 Click("TogglePaths");group.Filter="Downloads";
 foreach(var f in group.Files)f.Selected=true;
 view.Refresh();Pump();Click("Tab4");
 Click("Search");Sheet.Top(w).Close();Pump();
 Assert(query.Text=="Незаверш" && group.Mark==true && btn("Preview").IsEnabled,"reject reset keeps pending selection");
 using(var hold=new FileStream(paths[2],FileMode.Open,FileAccess.Read,FileShare.None)){
    ApplyExact(paths[1],paths[2]);
 }
 var left=rows.Items.Cast<Group>().Single();
 Assert(!File.Exists(paths[1]) && paths.Where(p=>p!=paths[1]).All(File.Exists),"deleted only test fragment and skipped locked fixture");
 Assert(left.Expanded && left.Filter=="Downloads" && left.Files.Single().Path==paths[2] && !left.Files[0].Selected && left.Bytes==9 && query.Text=="Незаверш","list, bytes and filters after partial clean");
 Save("after");
 left.Files[0].Selected=true;view.Refresh();Pump();
 ApplyExact(paths[2]);
 Assert(rows.Items.Count==0 && !File.Exists(paths[2]) && query.Text=="Незаверш","second confirmed deletion within same scan");
 Click("ClearQuery");Assert(rows.Items.Count==2,"other results remain");
 SetScope(downloads);Click("Search");WaitForScan();
 Assert(!label("PreviousScope").IsVisible && rows.Items.Count==2 && paths.Where((p,i)=>i!=1 && i!=2).All(File.Exists),"new folder search without returning home");
 var isolated=Path.Combine(scope,"empty");Directory.CreateDirectory(isolated);
 SetScope(isolated);Click("Search");WaitForScan();
 Assert(!btn("Preview").IsEnabled && rows.Items.Count==0,"empty results still reusable");
 // Small duplicate fixture, no real deletions. Only simulate outcomes on references.
 foreach(var n in new[]{"a.dat","b.dat","c.dat"})File.WriteAllText(Path.Combine(isolated,n),new string('b',131072));
 var scan=new Scan(new Rules(isolated),true,CancellationToken.None);
 typeof(Scan).GetField("MinDuplicate",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(scan,65536L);
 scan.Run();
 var d=scan.Groups.Single();Assert(d.IsDuplicate && d.Files.Count==3,"three synthetic duplicates");
 d.Expanded=true;d.Files[0].Selected=true;
 var partial=new Outcome();partial.Removed.Add(d.Files[0]);scan.ApplyOutcome(partial);
 d=scan.Groups.Single();Assert(d.Expanded && d.Files.Count==2 && d.Files.All(f=>f.Copies.Length==2&&!f.Selected) && d.Reason.Contains(Format.Size(131072)),"two copies recalculated");
 d.Files[0].Selected=true;Assert(!d.Files[1].CanSelect,"last copy protected");
 var last=new Outcome();last.Removed.Add(d.Files[0]);scan.ApplyOutcome(last);
 Assert(scan.Groups.Count==0 && Directory.GetFiles(isolated).Length==3,"lone duplicate hidden, no duplicate file deleted");
 w.Close();
}
int status=1;
var thread=new Thread(()=>{try{ TestToolbar();status=0;}catch(Exception e){Console.WriteLine(e);}});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();thread.Join();
return status;
