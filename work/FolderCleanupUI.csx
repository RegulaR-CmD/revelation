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
static void TestFolders(){
    var work=Path.GetFullPath(@"..\work");
    var root=Path.Combine(work,"folder-tests-"+Guid.NewGuid().ToString("N"));
    if(!File.Exists(Path.Combine(work,"FolderCleanupUI.csx"))||!File.Exists("Run.csx")||Directory.Exists(root))throw new Exception("Test scope");
    using(var chain=new Native.Chain(work))Directory.CreateDirectory(root);
    string New(string relative){
        var path=Path.Combine(root,relative);
        Directory.CreateDirectory(path);return path;
    }
    var empty=New("Empty");
    var snapshot=Native.InspectDirectory(empty);
    Native.RemoveEmptyVerified(snapshot,CancellationToken.None);
    Check(!Directory.Exists(empty),"verified empty test folder removed");
    var keep=New("Keep");
    var stamp=Native.InspectDirectory(keep);
    File.WriteAllText(Path.Combine(keep,"new.txt"),"do not touch");
    Refused(()=>Native.RemoveEmptyVerified(stamp,CancellationToken.None),"new entry blocks directory removal");
    Check(File.Exists(Path.Combine(keep,"new.txt")),"unexpected content unaffected");
    var moved=New("Replaced");
    var before=Native.InspectDirectory(moved);
    Directory.Move(moved,Path.Combine(root,"Original"));Directory.CreateDirectory(moved);
    Refused(()=>Native.RemoveEmptyVerified(before,CancellationToken.None),"replacement refused");
    Check(Directory.Exists(moved),"replacement intact");
    var stream=New("Streams");
    var noStreams=Native.InspectDirectory(stream);
    // NTFS-поток на специально созданной пустой папке.
    using(var h=CreateFileW(stream+":note",0x40000000,0,IntPtr.Zero,1,0x02000000,IntPtr.Zero)){
        if(h.IsInvalid)throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        using(var s=new FileStream(h,FileAccess.Write))s.WriteByte(8);
    }
    Refused(()=>Native.RemoveEmptyVerified(noStreams,CancellationToken.None),"additional data stream protected");
    Check(Directory.Exists(stream),"stream retained");
    string Sample(string folder,string name){
        if(!Rules.Under(folder,root))throw new Exception("Test scope");
        string path=Path.Combine(folder,name);File.WriteAllText(path,"sample "+name);return path;
    }
    Scan Search(string dir,ScanOptions opts=null){
        if(!Rules.Under(dir,root))throw new Exception("Test scope");
        var scan=new Scan(new Rules(dir,opts??new ScanOptions()),false,CancellationToken.None);
        scan.Run();return scan;
    }
    Item[] Mark(Scan scan,params string[] exact){
        var all=scan.Groups.SelectMany(g=>g.Files).Where(f=>exact.Contains(f.Path)).ToArray();
        if(all.Length!=exact.Length||all.Any(f=>!f.Allowed||!Rules.Under(f.Path,root)))throw new Exception("Unexpected file list");
        foreach(var f in all)f.Selected=true;
        return all;
    }
    var isolated=New("Cases");
    var build=New(@"Cases\project\__pycache__");
    var branch=New(@"Cases\project\__pycache__\partial");
    var blank=New(@"Cases\project\__pycache__\partial\empty");
    var sibling=New(@"Cases\project\__pycache__\unrelated");
    var excluded=New(@"Cases\project\__pycache__\excluded");
    var chosen=Sample(branch,"test.pyc");
    var unselected=Sample(build,"other.pyc");
    var note=Sample(build,"keep.txt");
    var sample=Sample(isolated,"test.part");
    var scanA=Search(isolated,new ScanOptions{Excluded=new[]{excluded}});
    var items=Mark(scanA,chosen,sample);
    Check(!FolderPlan.Available(scanA.Rules,items.Where(f=>f.Path==sample).ToArray()),"download parent not eligible");
    var a=FolderPlan.Prepare(scanA.Rules,items,CancellationToken.None);
    Check(a.Entries.Select(f=>f.Path).SequenceEqual(new[]{blank,branch}),"only fully selected branches, empty children first");
    Refused(()=>Cleaning.Execute(scanA.Rules,items,false,true,new Meter(),CancellationToken.None,folders:a),"no confirmation");
    Refused(()=>Cleaning.Execute(scanA.Rules,items,true,false,new Meter(),CancellationToken.None,folders:a),"no manual consent");
    Refused(()=>Cleaning.Execute(scanA.Rules,items.Take(1).ToArray(),true,true,new Meter(),CancellationToken.None,folders:a),"mismatched plan refused");
    var aborted=Cleaning.Execute(scanA.Rules,items,true,true,new Meter(),new CancellationToken(true),folders:a);
    Check(aborted.Stopped&&File.Exists(chosen)&&Directory.Exists(blank),"cancelled before cleaning");
    var aDone=Cleaning.Execute(scanA.Rules,items,true,true,new Meter(),CancellationToken.None,folders:a);
    Check(aDone.Deleted==2&&aDone.RemovedFolders.Count==2&&!Directory.Exists(branch)&&Directory.Exists(build)&&
        Directory.Exists(sibling)&&Directory.Exists(excluded)&&File.Exists(unselected)&&File.Exists(note),"partial cleanup, siblings and other data preserved");
    var another=New(@"Cases\Second\__pycache__");
    var onlyFile=Sample(another,"file.pyc");
    var newEntry=New(@"Cases\Third\__pycache__");
    var collision=Sample(newEntry,"collision.pyc");
    var locked=New(@"Cases\Fourth\__pycache__");
    var inUse=Sample(locked,"busy.pyc");
    var stillEmpty=New(@"Cases\Fourth\__pycache__\empty");
    var scanB=Search(isolated);
    var b=Mark(scanB,onlyFile);
    var bDone=Cleaning.Execute(scanB.Rules,b,true,true,new Meter(),CancellationToken.None);
    Check(bDone.Deleted==1&&Directory.Exists(another),"file-only cleanup preserves empty directory");
    var c=Mark(scanB,collision,inUse);
    var plan=FolderPlan.Prepare(scanB.Rules,c,CancellationToken.None);
    Check(plan.Count==3,"two roots with independent files");
    var keepNew=Sample(newEntry,"unexpected.txt");
    using(var hold=new FileStream(inUse,FileMode.Open,FileAccess.Read,FileShare.None)){
        var outcome=Cleaning.Execute(scanB.Rules,c,true,true,new Meter(),CancellationToken.None,folders:plan);
        Check(outcome.RemovedFolders.Count==0&&outcome.Deleted==1&&File.Exists(keepNew)&&File.Exists(inUse)&&
            Directory.Exists(stillEmpty)&&Directory.Exists(locked),"locked file and arrival after preview preserve directories");
    }
    var ui=New("UI");
    New(@"UI\Unity\Assets");New(@"UI\Unity\ProjectSettings");New(@"UI\Unity\Packages");
    var library=New(@"UI\Unity\Library");
    var nested=New(@"UI\Unity\Library\Nested");
    var emptyChild=New(@"UI\Unity\Library\More");
    var cache=New(@"UI\PackageManager\_cacache");
    var cached=Sample(cache,"package.bin");
    var built=Sample(nested,"asset.bin");
    Environment.SetEnvironmentVariable("NPM_CONFIG_CACHE",Path.GetDirectoryName(cache));
    var app=App.Init(New("Profile"));
    var scanUI=Search(ui);
    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
    var view=new MainView();var w=view.Win;app.MainWindow=w;
    w.ShowActivated=false;w.ShowInTaskbar=false;w.Opacity=0;w.Show();
    void Pump(int ms=60){
        var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(o,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);w.UpdateLayout();
    }
    void Click(ButtonBase b){
        if(!b.IsVisible||!b.IsEnabled)throw new Exception("Unavailable "+b.Name);
        b.GetType().GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(b,null);Pump();
    }
    FrameworkElement panel()=>Sheet.Top(w).Root;
    T Field<T>(string id)where T:class=>App.Find<T>(panel(),id);
    void Press(string id)=>Click(Field<ButtonBase>(id));
    view.Scope=ui;view.Drive();view.Present(scanUI);Pump();
    var picks=Mark(scanUI,cached,built);view.Refresh();Pump();
    void Preview(){
        Click(App.Find<Button>(w,"Preview"));
        Check(Field<CheckBox>("Prune").IsChecked==false&&Field<CheckBox>("Prune").IsVisible&&
            !Field<Button>("Apply").IsEnabled,"empty folders not preselected, manual risk required");
        Press("Prune");
        for(int i=0;i<100&&!Field<ListBox>("FolderRows").IsVisible;i++)Pump();
        var targets=Field<ListBox>("FolderRows").Items.Cast<FolderPlan.Target>().Select(t=>t.Path).ToArray();
        var expected=new[]{cache,library,nested,emptyChild};
        Check(targets.Length==4&&expected.All(targets.Contains)&&!Field<Button>("Apply").IsEnabled,"actual cache and Unity folders previewed, no ancestors");
        Press("SwitchList");
        Check(Field<ListBox>("Rows").IsVisible&&Field<ListBox>("Rows").Items.Cast<Item>().OrderBy(f=>f.Path).SequenceEqual(picks.OrderBy(f=>f.Path)),"same exact file list");
    }
    Preview();Press("Prune");
    Check(!Field<Button>("SwitchList").IsVisible&&Field<ListBox>("Rows").IsVisible,"deselecting folders restores files only");
    Press("Cancel");
    Check(File.Exists(cached)&&File.Exists(built)&&Directory.Exists(emptyChild),"cancel preview keeps all test data");
    Preview();Press("Risk");Press("Apply");
    for(int i=0;i<160&&Sheet.Top(w)==null;i++)Pump();
    Check(Sheet.Top(w)!=null&&!Directory.Exists(cache)&&!Directory.Exists(library)&&Directory.Exists(Path.GetDirectoryName(cache))&&
         Directory.Exists(Path.Combine(ui,"Unity","Assets")),"UI removed only previewed files and folders");
    var log=((DockPanel)panel()).Children.OfType<TextBox>().Single().Text;
    Check(log.Contains(library)&&log.Contains(nested)&&log.Contains(cache)&&log.Contains(emptyChild),"folder results logged");
    Sheet.Top(w).Close();Pump();
    Check(App.Find<ListBox>(w,"Rows").IsVisible&&!App.Find<Button>(w,"Preview").IsEnabled,"back at results with no selection");
    w.Close();
}
[System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
int status=1;
var thread=new Thread(()=>{try{TestFolders();status=0;}catch(Exception e){Console.WriteLine(e);}});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();thread.Join();
return status;
