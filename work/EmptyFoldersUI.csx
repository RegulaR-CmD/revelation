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

static void Check(bool ok,string label){
    if(!ok)throw new Exception("FAIL "+label);Console.WriteLine("OK "+label);
}
static void Refused(Action action,string label){
    try{action();}catch(Exception e)when(Format.Expected(e)||e is InvalidOperationException||e is OperationCanceledException){
        Console.WriteLine("OK "+label+" ("+e.Message+")");return;
    }
    throw new Exception("Unexpected action: "+label);
}
static void Test(){
 var work=Path.GetFullPath(@"..\work");
 var root=Path.Combine(work,"empty-tests-"+Guid.NewGuid().ToString("N"));
 if(!File.Exists(Path.Combine(work,"EmptyFoldersUI.csx"))||!File.Exists("Run.csx")||Directory.Exists(root))throw new Exception("Test scope");
 using(var chain=new Native.Chain(work))Directory.CreateDirectory(root);
 string New(string relative){
    var path=Path.Combine(root,relative);
    Directory.CreateDirectory(path);return path;
 }
 var scope=New("Scan");
 var parent=New(@"Scan\Alpha");
 var one=New(@"Scan\Alpha\Child\Empty");
 var two=New(@"Scan\Beta\Empty");
 var only=New(@"Scan\Beta\Single");
 var other=New(@"Scan\Beta\Other");
 var first=Path.Combine(root,@"Scan\Alpha\Child\alpha.part");
 var second=Path.Combine(root,@"Scan\Beta\beta.part");
 File.WriteAllText(first,"test alpha");File.WriteAllText(second,"test beta");
 var denied=New(@"Scan\Skipped\Excluded");
 var blank=New(@"Scan\Zero");
 File.WriteAllBytes(Path.Combine(blank,"zero.bin"),new byte[0]);
 var hidden=New(@"Scan\Hidden");
 var hiddenFile=Path.Combine(hidden,"hidden.bin");File.WriteAllText(hiddenFile,"hidden");File.SetAttributes(hiddenFile,FileAttributes.Hidden);
 New(@"Scan\Protected\.git");New(@"Scan\.git\Empty");
 var app=App.Init(New("Profile"));
 LocalState.SaveExclusions(new[]{denied});
 Scan Search(){
    if(!Rules.Under(scope,root))throw new Exception("Only isolated test scope");
    var scan=new Scan(new Rules(scope,new ScanOptions{Excluded=LocalState.Exclusions()}),false,CancellationToken.None);
    scan.Run();return scan;
 }
 var scanA=Search();
 var dirs=scanA.EmptyGroups.SelectMany(g=>g.Files).ToList();
 Check(dirs.Count==4&&dirs.All(f=>f.IsDirectory&&f.Manual&&f.Allowed&&!f.Selected)&&
    dirs.Select(f=>f.Path).OrderBy(p=>p).SequenceEqual(new[]{one,two,only,other}.OrderBy(p=>p)),
    "true empties only, zero length, hidden, protected, excluded and nonempty parents skipped");
 Check(scanA.Groups.Count==1&&scanA.EmptyGroups.Count==3,"separate groups, same directory name grouped");
 SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
 var view=new MainView();var w=view.Win;app.MainWindow=w;
 w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;w.Show();
 void Pump(int ms=55){
    var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
    timer.Tick+=(o,e)=>{timer.Stop();frame.Continue=false;};
    timer.Start();Dispatcher.PushFrame(frame);w.UpdateLayout();
 }
 void Wait(Func<bool> ready){
    for(int n=0;n<140&&!ready();n++)Pump();
    if(!ready())throw new Exception("UI timeout");
 }
 IEnumerable<T> Children<T>(DependencyObject v)where T:DependencyObject{
    for(int i=0;i<VisualTreeHelper.GetChildrenCount(v);i++){
        var c=VisualTreeHelper.GetChild(v,i);
        if(c is T t)yield return t;
        foreach(var item in Children<T>(c))yield return item;
    }
 }
 void Click(ButtonBase b){
    if(!b.IsVisible||!b.IsEnabled)throw new Exception("Unavailable "+b.Name);
    b.GetType().GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(b,null);Pump();
 }
 var rows=App.Find<ListBox>(w,"Rows");
 void Press(string name)=>Click(App.Find<Button>(w,name));
 FrameworkElement panel()=>Sheet.Top(w).Root;
 T Field<T>(string id)where T:class=>App.Find<T>(panel(),id);
 void Choose(string name)=>Click(Field<ButtonBase>(name));
 ButtonBase Part(object data,string tag)=>Children<ButtonBase>(rows).First(b=>b.DataContext==data&&(b.Tag as string)==tag&&b.IsVisible);
 void Context(object data){
    var source=Part(data,"OpenFolder");
    var mouse=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Right)
        {RoutedEvent=System.Windows.Input.Mouse.PreviewMouseDownEvent};
    source.RaiseEvent(mouse);Pump();
    var menu=InlineMenu.Active(w);
    Check(menu!=null&&menu.IsOpen&&mouse.Handled,"right click on "+data.GetType().Name+" opens inline menu");
    Click(Children<Button>(menu.Child).Single(b=>b.Content.ToString()=="Добавить в исключения"));
    Wait(()=>Sheet.Top(w)!=null);
    Check(app.Windows.Count==1&&InlineMenu.Active(w)==null,"picker stays in same window");
 }
 void AwaitPick(string path){
    Wait(()=>Field<Button>("Select").IsVisible&&Field<Button>("Select").IsEnabled);
    Check(Field<Button>("Select").Content.ToString()=="Добавить"&&Field<TextBox>("Address").Text==path&&Field<ScrollViewer>("TrailScroll").IsVisible,"picker at exact directory");
 }
 view.Scope=scope;view.Drive();view.Present(scanA);Pump(120);
 Check(rows.Items.Count==1&&!App.Find<Button>(w,"Preview").IsEnabled,"empty folders absent from all files, no preselection");
 var files=scanA.Groups.Single();
 Context(files);
 Check(Field<ListBox>("Contents").Items.Count==2&&!Field<Button>("Select").IsVisible,"multiple group locations require a choice");
 var place=Children<Button>(Field<ListBox>("Contents")).First(b=>b.DataContext is FolderView.Entry x&&x.Path==Native.Parent(first));
 Click(place);AwaitPick(Native.Parent(first));Choose("Cancel");
 Check(LocalState.Exclusions().Length==1,"cancel untouched");
 Click(Part(files,"Files"));var alpha=files.Files.Single(f=>f.Path==first);
 Context(alpha);AwaitPick(Native.Parent(first));
 Click(Field<StackPanel>("Trail").Children.OfType<Button>().Single(b=>(string)b.Tag==parent));AwaitPick(parent);
 Choose("Select");Wait(()=>Sheet.Top(w)==null);
 Check(LocalState.Exclusions().Contains(parent)&&File.Exists(first)&&rows.Items.Count==1&&
    ((Group)rows.Items[0]).Files.Single().Path==second,"breadcrumb ancestor saved and results updated");
 Press("Tab7");
 Check(rows.Items.Count==3&&!scanA.EmptyGroups.SelectMany(g=>g.Files).Any(f=>f.Path==one),"excluded subtree gone from empty groups");
 var each=scanA.EmptyGroups.Single(g=>g.Root==other);Context(each);AwaitPick(other);Choose("Cancel");
 Click(Part(each,"Files"));Context(each.Files.Single());AwaitPick(other);Choose("Select");
 Wait(()=>Sheet.Top(w)==null);
 Check(rows.Items.Count==2&&LocalState.Exclusions().Contains(other)&&Directory.Exists(other),"exclude empty folder itself and stay in tab");
 var scanB=Search();view.Present(scanB);Pump();
 Check(scanB.EmptyGroups.Count==2&&scanB.Groups.Single().Files.Count==1,"repeat scan observes persisted exclusions");
 Press("Tab7");
 var query=App.Find<TextBox>(w,"Query");query.Text="Single";Pump(350);
 Check(rows.Items.Count==1&&((Group)rows.Items[0]).Title=="Single","folder query");
 Press("ClearQuery");
 foreach(var g in scanB.EmptyGroups)Click(Part(g,"Group"));
 Press("Tab4");
 Check(rows.Items.Count==2&&App.Find<TextBlock>(w,"Total").Text.Contains("папок"),"selected tab and folder counter");
 Press("Preview");
 Check(Field<ListBox>("FolderRows").IsVisible&&Field<ListBox>("FolderRows").Items.Count==2&&
    !Field<ListBox>("Rows").IsVisible&&!Field<CheckBox>("Recycle").IsVisible&&!Field<Button>("Apply").IsEnabled,"exact folder list and warning");
 Choose("Cancel");Check(Directory.Exists(only)&&Directory.Exists(two),"cancel has no effect");
 Press("Preview");
 var exact=Field<ListBox>("FolderRows").Items.Cast<FolderPlan.Target>().Select(t=>t.Path).ToArray();
 if(exact.Length!=2||!exact.Contains(only)||!exact.Contains(two)||!exact.All(p=>Rules.Under(p,scope)))throw new Exception("Unexpected confirmation paths");
 var added=Path.Combine(two,"late.txt");File.WriteAllText(added,"do not delete");
 Choose("Risk");Choose("Apply");
 Wait(()=>Sheet.Top(w)!=null);
 Check(Directory.Exists(two)&&File.Exists(added)&&!Directory.Exists(only)&&Directory.Exists(other)&&File.Exists(first)&&File.Exists(second),"only approved empty folder removed, new file protected");
 Sheet.Top(w).Close();Pump();Press("Tab7");
 Check(rows.Items.Count==1&&!App.Find<Button>(w,"Preview").IsEnabled,"post-cleanup list and selection");
 var cache=New(@"Scan\Project\__pycache__");var inner=New(@"Scan\Project\__pycache__\Inner");
 var pyc=Path.Combine(cache,"test.pyc");File.WriteAllText(pyc,"mock cache");
 var scanC=Search();
 var mix=scanC.Groups.Concat(scanC.EmptyGroups).SelectMany(g=>g.Files).Where(f=>f.Path==pyc||f.Path==inner).ToArray();
 foreach(var f in mix)f.Selected=true;
 var plan=FolderPlan.Prepare(scanC.Rules,mix,CancellationToken.None);
 Check(mix.Length==2&&plan.Count==2&&plan.Entries.Select(t=>t.Path).SequenceEqual(new[]{inner,cache}),"mixed pick deduplicated and nested first");
 Refused(()=>Cleaning.Execute(scanC.Rules,mix,true,true,new Meter(),CancellationToken.None),"mixed pick requires approved folder plan");
 Refused(()=>Cleaning.Execute(scanC.Rules,mix,true,false,new Meter(),CancellationToken.None,folders:plan),"mixed pick requires warning");
 var done=Cleaning.Execute(scanC.Rules,mix,true,true,new Meter(),CancellationToken.None,folders:plan);
 Check(done.Deleted==1&&done.RemovedFolders.Count==2&&!Directory.Exists(cache)&&Directory.Exists(Native.Parent(cache)),"mixed pick cleanup");
 w.Close();
}
int status=1;
var thread=new Thread(()=>{try{Test();status=0;}catch(Exception e){Console.WriteLine(e);}});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();thread.Join();
return status;
