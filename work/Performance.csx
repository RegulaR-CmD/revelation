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

static double TimeOf(Action action) {
 for(int i=0;i<3;i++)action();
 var samples=new double[15];
 var sw=new Stopwatch();
 for(int i=0;i<samples.Length;i++){sw.Restart();action();sw.Stop();samples[i]=sw.Elapsed.TotalMilliseconds;}
 Array.Sort(samples);
 return samples[7];
}
static void Measure(){
 var root=Path.GetFullPath(@"..\work");
 var app=App.Init(Path.Combine(root,"bench-preferences"));
 var view=new MainView();
 app.MainWindow=view.Win;
 Console.WriteLine("OK loaded app and resources. No window shown, no file scan.");
 var query=App.Find<TextBox>(view.Win,"Query");
 foreach(int n in new[]{1000,10000,100000}){
    var scan=new Scan(new Rules(root),false,CancellationToken.None);
    for(int k=0;k<100;k++){
       string p=Path.Combine(root,"synthetic",k.ToString());
       var rule=new Rule(p,"Cache "+k,"Testing in-memory rows","",true,Kind.Cache);
       var items=Enumerable.Range(0,n/100).Select(i=>new Item(Path.Combine(p,"testitem-"+i+".bin"),new Native.Snapshot{Links=1,Length=1024,Allocated=4096,Index=(ulong)(1+i+k*(n/100))},rule));
       scan.Groups.Add(new Group(items));
    }
    view.Present(scan);
    var one=scan.Groups[0].Files[0];
    double click=TimeOf(()=>{one.Selected=!one.Selected;one.Owner.NotifySelection();view.Refresh();});
    query.Text="zz-never-found-zz";
    double search=TimeOf(()=>view.Refresh(true));
    int q=0;
    double fresh=TimeOf(()=>{query.Text=((++q%2)==1?"x":"v")+"-no-such-name";view.Refresh(true);});
    query.Clear();
    foreach(var g in scan.Groups)foreach(var f in g.Files)f.Selected=true;
    double all=TimeOf(()=>view.Refresh());
    Console.WriteLine("N={0}, groups=100, median ms, toggle={1:F2}, cached={2:F2}, all={3:F2}, fresh={4:F2}",n,click,search,all,fresh);
    if(n==100000){
        var sf=new ResultFilter();
        var old=SynchronizationContext.Current;
        try{
            SynchronizationContext.SetSynchronizationContext(null);
            var stale=sf.Find(scan.Groups,"miss");
            var latest=sf.Find(scan.Groups,"Cache 31");
            if(!latest.GetAwaiter().GetResult())throw new Exception("last query cancelled");
            stale.GetAwaiter().GetResult();
            if(sf.Current(scan.Groups,"Cache 31").Single()!=scan.Groups[31])throw new Exception("latest text lost");
            Console.WriteLine("OK large filter and latest query");
        }finally{SynchronizationContext.SetSynchronizationContext(old);}
    }
 }
 view.Win.Close();
}
int status=1;
var t=new Thread(()=>{try{Measure();status=0;}catch(Exception e){Console.WriteLine(e);}});
t.SetApartmentState(ApartmentState.STA);t.Start();t.Join();
return status;
