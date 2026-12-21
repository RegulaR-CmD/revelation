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

// Отдельные запуски с одним тестовым профилем. Обычный запуск без аргументов выполняет все этапы.
static void Exercise(int step,string token){
 var work=Path.GetFullPath(@"..\work");
 var root=Path.Combine(work,"prefs-"+Guid.ParseExact(token,"N").ToString("N"));
 var scope=Path.Combine(root,"Примеры = 1");
 var skip=Path.Combine(scope,"Skip");
 var profile=Path.Combine(root,"profile");
 var settings=Path.Combine(profile,"preferences.rev");
 if(!File.Exists(Path.Combine(work,"PreferencesUI.csx"))||!File.Exists("Run.csx"))throw new Exception("Test scope");
 if(step==1){
    if(Directory.Exists(root))throw new Exception("Not a new test directory");
    Directory.CreateDirectory(skip);
    File.WriteAllText(Path.Combine(scope,"test.part"),"local sample");
    File.WriteAllText(Path.Combine(skip,"skip.part"),"excluded sample");
 }else if(!File.Exists(settings))throw new Exception("No test profile");
 var app=App.Init(profile);
 SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
 if(step==1)LocalState.SaveExclusions(new[]{skip});
 var view=new MainView();
 var w=view.Win;w.ShowInTaskbar=false;w.Opacity=0;app.MainWindow=w;
 if(w.WindowState!=WindowState.Maximized)w.ShowActivated=false;
 void Check(bool ok,string label){
    if(!ok)throw new Exception("FAIL "+label);Console.WriteLine("OK "+step+" "+label);
 }
 void Pump(int ms=55){
    var frame=new DispatcherFrame();
    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
    timer.Tick+=(o,e)=>{timer.Stop();frame.Continue=false;};
    timer.Start();Dispatcher.PushFrame(frame);w.UpdateLayout();
 }
 void Click(ButtonBase b){
    if(!b.IsVisible||!b.IsEnabled)throw new Exception("Unavailable "+b.Name);
    b.GetType().GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(b,null);
    Pump();
 }
 Button btn(string name)=>App.Find<Button>(w,name);
 CheckBox box(string name)=>App.Find<CheckBox>(w,name);
 FrameworkElement panel()=>Sheet.Top(w).Root;
 void Pick(string name)=>Click(App.Find<ButtonBase>(panel(),name));
 void Start(){
    if(view.Scope!=scope)throw new Exception("Only the generated folder may be scanned");
    Click(btn("Start"));
    for(int i=0;i<120&&!btn("Search").IsVisible;i++)Pump();
    var rows=App.Find<ListBox>(w,"Rows");
    Check(btn("Search").IsVisible&&rows.Items.Count==1&&!btn("Preview").IsEnabled,"fresh results without selections");
 }
 w.Show();Pump(100);
 Check(btn("Start").IsVisible && !btn("Preview").IsVisible && !btn("Search").IsVisible,"no automatic scan");
 if(step==1){
    Check(!File.Exists(settings)&&box("Dup").IsChecked==false,"initial defaults");
    typeof(MainView).GetMethod("SetScope",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(view,new object[]{scope});
    Click(App.Find<RadioButton>(w,"LightMode"));
    Click(btn("Options"));Pick("Fast");Pick("Size50");Pick("Workers4");Pick("Remember");Pick("IncludeSystem");Pick("Save");
    var p=LocalState.LoadPreferences();
    Check(p.Compare&&p.Options.Fast&&p.Options.IncludeSystem&&p.Options.MinMb==50&&p.Options.Workers==4&&!p.Options.ReuseHashes&&p.Scope==scope,"apply persists immediately");
    Click(btn("Options"));Pick("Deep");Pick("Workers1");Pick("Size10");Pick("IncludeSystem");Pick("Cancel");
    Check(LocalState.LoadPreferences().Options.Fast&&LocalState.LoadPreferences().Options.Workers==4,"cancel does not commit");
    Start();
    var group=App.Find<ListBox>(w,"Rows").Items.Cast<Group>().Single();
    group.Files.Single().Selected=true;view.Refresh();Pump();
    Check(btn("Preview").IsEnabled,"selected one synthetic file without confirming");
    Click(btn("Sort"));
    var menu=(StackPanel)((Border)view.sortMenu.Child).Child;
    var name=menu.Children.OfType<Button>().Single(b=>(string)b.Tag=="Sort1");
    Click(name);Click(name);Click(btn("Sort"));
    w.Width=966;w.Height=641;Pump();w.WindowState=WindowState.Maximized;Pump();
    w.Close();
    Check(File.Exists(Path.Combine(scope,"test.part"))&&LocalState.LoadPreferences().Order==4,"close flushes pending sort, sample still present");
 }else if(step==2){
    Check(view.Scope==scope&&Appearance.IsLight&&w.WindowState==WindowState.Maximized,"scope, theme and maximized window");
    w.WindowState=WindowState.Normal;Pump();
    Check(Math.Abs(w.Width-966)<3&&Math.Abs(w.Height-641)<3,"normal size restored");
    Check(box("Dup").IsChecked==true&&box("ResultDup").IsChecked==true&&box("Dup").Content.ToString().Contains("50")&&btn("Sort").Content.ToString()=="Название Z-A","both toolbars and sort");
    Click(btn("Options"));
    Check(App.Find<ListBox>(panel(),"Paths").Items.Cast<string>().Single()==skip&&
        App.Find<CheckBox>(panel(),"Compare").IsChecked==true&&App.Find<CheckBox>(panel(),"IncludeSystem").IsChecked==true&&
        App.Find<CheckBox>(panel(),"Remember").IsChecked==false&&btn("Mode").Content.ToString().Contains("Быстрый")&&btn("Search").ToolTip.ToString().Contains("4"),"all applied search options + legacy exclusions");
    Pick("Cancel");Start();
    Click(box("ResultDup"));w.Close();
    Check(!LocalState.LoadPreferences().Compare,"instant close after toggling duplicates on results");
 }else if(step==3){
    Check(!box("Dup").IsChecked.Value&&view.Scope==scope&&w.WindowState==WindowState.Normal,"duplicates off after restart");
    Click(box("Dup"));Pump(500);Check(LocalState.LoadPreferences().Compare,"welcome screen toggle");
    Click(btn("Options"));Pick("Deep");Pick("Size10");Pick("Workers1");Pick("IncludeSystem");Pick("Remember");Pick("Save");
    w.Close();
    var p=LocalState.LoadPreferences();
    Check(p.Compare&&!p.Options.Fast&&!p.Options.IncludeSystem&&p.Options.ReuseHashes&&p.Options.MinMb==10&&p.Options.Workers==1,"reverse settings");
    p.Scope=Path.Combine(scope,"missing");p.Order=23;p.Options.MinMb=-1;p.Options.Workers=0;
    LocalState.SavePreferences(p);
 }else if(step==4){
    Check(view.Scope==Rules.Home&&btn("Sort").Content.ToString()=="Размер ↓"&&box("Dup").Content.ToString().Contains("100")&&btn("Search").ToolTip.ToString().Contains("2"),"missing folder and invalid numeric settings safely ignored");
    Check(box("Dup").IsChecked==true&&LocalState.Exclusions().Single()==skip,"valid options and exclusions preserved");
    w.Close();
    File.WriteAllText(settings,"unknown content");
 }else{
    Check(view.Scope==Rules.Home&&box("Dup").IsChecked==false&&btn("Start").IsEnabled,"unrecognized preference file does not prevent launch");
    Click(box("Dup"));w.Close();
    Check(File.ReadAllText(settings)=="unknown content","foreign file left intact");
 }
}
if(Args.Count==0){
 var token=Guid.NewGuid().ToString("N");
 for(int n=1;n<=5;n++){
    var start=new System.Diagnostics.ProcessStartInfo(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName,
       @"""/lib:"+Environment.GetEnvironmentVariable("SystemRoot")+@"\Microsoft.NET\Framework64\v4.0.30319\WPF"" ..\work\PreferencesUI.csx "+n+" "+token){UseShellExecute=false};
    using(var proc=System.Diagnostics.Process.Start(start)){proc.WaitForExit();if(proc.ExitCode!=0)return proc.ExitCode;}
 }
 return 0;
}
int status=1;
var thread=new Thread(()=>{try{Exercise(int.Parse(Args[0]),Args[1]);status=0;}catch(Exception e){Console.WriteLine(e);}});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();thread.Join();
return status;
