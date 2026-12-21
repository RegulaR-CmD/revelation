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
static void Test(){
 var work=Path.GetFullPath(@"..\work");
 var root=Path.Combine(work,"exclusions-tests-"+Guid.NewGuid().ToString("N"));
 if(!File.Exists(Path.Combine(work,"ExclusionsUI.csx"))||!File.Exists("Run.csx")||Directory.Exists(root))throw new Exception("Test scope");
 using(var chain=new Native.Chain(work))Directory.CreateDirectory(root);
 string New(string relative){
    var path=Path.Combine(root,relative);
    Directory.CreateDirectory(path);return path;
 }
 var scope=New("Scan");
 var parent=New(@"Scan\Alpha");
 New(@"Scan\Alpha\Child\Empty");
 New(@"Scan\Beta\Empty");
 var emptyTree=New(@"Scan\Unused");
 New(@"Scan\Unused\Inner");
 var first=Path.Combine(root,@"Scan\Alpha\Child\alpha.part");
 var second=Path.Combine(root,@"Scan\Beta\beta.part");
 File.WriteAllText(first,"test alpha");File.WriteAllText(second,"test beta");
 var denied=New(@"Scan\Skipped\Excluded");
 var app=App.Init(New("Profile"));
 LocalState.SaveExclusions(new[]{denied});
 Scan Search(){
    if(!Rules.Under(scope,root))throw new Exception("Only isolated test scope");
    var scan=new Scan(new Rules(scope,new ScanOptions{Excluded=LocalState.Exclusions()}),false,CancellationToken.None);
    scan.Run();return scan;
 }
 var scanA=Search();
 Check(scanA.Groups.Count==1&&scanA.Groups[0].Files.Count==2,"results contain only files");
 var noFiles=new Scan(new Rules(emptyTree),false,CancellationToken.None);
 noFiles.Run();Check(noFiles.Groups.Count==0,"empty directory tree produces no results");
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
 var scanB=Search();view.Present(scanB);Pump();
 Check(scanB.Groups.Count==1&&scanB.Groups[0].Files.Single().Path==second,"repeat scan observes persisted exclusions");
 Check(w.FindName("Tab7")==null&&Children<Button>(w).All(b=>b.Content?.ToString()?.StartsWith("Пустые папки")!=true),"no standalone directory tab");
 var remaining=scanB.Groups.Single();Context(remaining);AwaitPick(Native.Parent(second));Choose("Cancel");
 Check(LocalState.Exclusions().Length==2&&File.Exists(first)&&File.Exists(second),"final selection cancelled, files untouched");
 view.Present(noFiles);Pump();
 Check(rows.Items.Count==0&&!App.Find<Button>(w,"Preview").IsEnabled&&Directory.Exists(emptyTree),"empty folders never become choices");
 w.Close();
}
int status=1;
var thread=new Thread(()=>{try{Test();status=0;}catch(Exception e){Console.WriteLine(e);}});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();thread.Join();
return status;
