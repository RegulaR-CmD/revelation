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
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

using System.Windows.Threading;
using System.Reflection;
using System.Windows.Controls.Primitives;
static void Measure(){
 var root=Path.GetFullPath(@"..\work");
 var app=App.Init(Path.Combine(root,"bench-preferences"));
 SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
 var view=new MainView();var w=view.Win;w.ShowActivated=false;w.ShowInTaskbar=false;
 app.MainWindow=w;
 void Pump(){
    var frame=new DispatcherFrame();
    w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));
    Dispatcher.PushFrame(frame);
 }
 var scan=new Scan(new Rules(root),false,CancellationToken.None);
 System.Collections.Generic.IEnumerable<T> Controls<T>(DependencyObject v) where T:DependencyObject{
    int n=System.Windows.Media.VisualTreeHelper.GetChildrenCount(v);
    for(int i=0;i<n;i++){
      var item=System.Windows.Media.VisualTreeHelper.GetChild(v,i);
      if(item is T child)yield return child;foreach(var c in Controls<T>(item))yield return c;
    }
 }
 var rows=App.Find<ListBox>(w,"Rows");
 void Step(string name,Action a){
    var sw=Stopwatch.StartNew();a();double ui=sw.Elapsed.TotalMilliseconds;
    w.UpdateLayout();double layout=sw.Elapsed.TotalMilliseconds;Pump();
    int passes=0;
    while(scan.Groups.Any(g=>g.Sorting)&&passes++<500){Thread.Sleep(2);Pump();}
    Pump();
    if(scan.Groups.Any(g=>g.Sorting))throw new Exception("sorting timed out");
    Console.WriteLine(name+" event "+ui.ToString("F1")+" ms, with layout "+layout.ToString("F1")+" ms, idle "+sw.ElapsedMilliseconds+" ms");
    if(name.StartsWith("Expand")){
        Console.WriteLine(string.Join(" / ",Controls<ListBox>(rows).Select(l=>(l.DataContext as Group)?.Title+" #"+Controls<ListBoxItem>(l).Count()+" h="+l.ActualHeight+" on="+l.IsVisible)));
    }
 }
 for(int k=0;k<100;k++){
    string p=Path.Combine(root,"synthetic",k.ToString());
    var rule=new Rule(p,"Cache "+(99-k),"Testing in-memory rows","",k%3!=0,Kind.Cache);
    var items=Enumerable.Range(0,1000).Select(i=>new Item(Path.Combine(p,"testitem-"+((i*37)%1000)+".bin"),new Native.Snapshot{Links=1,Length=1024+1000-k+i,Allocated=4096,Index=(ulong)(1+i+k*1000)},rule));
    scan.Groups.Add(new Group(items));
 }
 void Press(string n){var b=App.Find<Button>(w,n);typeof(Button).GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(b,null);}
 void Order(int index){
    typeof(MainView).GetMethod("SetOrder",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(view,new object[]{index});
 }
 w.Show();Pump();view.Present(scan);w.UpdateLayout();Pump();
 for(int n=0;n<3;n++){
   Step("Name",()=>Order(1));
   Step("Expand",()=>Press("TogglePaths"));
   Step("Size",()=>Order(0));
   Step("Collapse",()=>Press("TogglePaths"));
   Step("Expand default",()=>Press("TogglePaths"));
   Step("Collapse default",()=>Press("TogglePaths"));
 }
 Press("TogglePaths");Pump();
 rows.ScrollIntoView(rows.Items[99]);Pump();w.UpdateLayout();Pump();
 var last=rows.Items[99] as Group;
 if(last.Deferred || last.VisibleFiles==null || last.VisibleFiles.Count!=1000)throw new Exception("deferred row not visible");
 Console.WriteLine("OK last expanded group after scroll");
 var sample=new Scan(new Rules(root),false,CancellationToken.None);
 var mixed=new Group(scan.Groups[0].Files.Select((f,i)=>new Item(f.Path,f.Stamp,new Rule(root,"App","test","",i%2==0,Kind.Cache))));
 sample.Groups.Add(mixed);view.Present(sample);mixed.Expanded=true;Pump();
 var chosen=mixed.Files[0];chosen.Selected=true;
 void Check(int mode,Func<Item,int> key=null){
    Order(mode);Pump();
    for(int tries=0;tries<200&&mixed.Sorting;tries++){Thread.Sleep(3);Pump();}
    var actual=mixed.VisibleFiles;
    if(actual==null||actual.Count==0||!chosen.Selected)throw new Exception("lost state");
    var other=actual.Skip(1);
    if(!actual.Zip(other,(a,b)=>{
       int cmp=key==null?StringComparer.CurrentCultureIgnoreCase.Compare(a.Name,b.Name):key(a).CompareTo(key(b));
       return mode==0||mode==2||mode==4?cmp>=0:cmp<=0;
    }).All(x=>x))throw new Exception("wrong order in group "+mode);
    Console.WriteLine("OK order in group "+mode);
 }
 Check(1);Check(4);Check(2,x=>x.Manual?1:0);Check(5,x=>x.Manual?1:0);
 Check(3,x=>(int)x.Stamp.Length);Check(0,x=>(int)x.Stamp.Length);
 Order(1);Order(2);Order(4);Check(4);
 mixed.Filter="testitem-8";Check(1);
 if(mixed.VisibleFiles.Count!=111)throw new Exception("wrong filtered count");
 Console.WriteLine("OK sort changes, filtering and selection preserved");
 w.Close();
}
int status=1;
var t=new Thread(()=>{try{Measure();status=0;}catch(Exception e){Console.WriteLine(e);}});
t.SetApartmentState(ApartmentState.STA);t.Start();t.Join();
return status;
