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

static void TestLayout(){
    var work=Path.GetFullPath(@"..\work");
    if(!File.Exists(Path.Combine(work,"OptionsLayoutUI.csx"))||!File.Exists("Run.csx"))throw new Exception("Test scope");
    var profile=Path.Combine(work,"layout-"+Guid.NewGuid().ToString("N"));
    var app=App.Init(profile);
    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
    var view=new MainView();var w=view.Win;app.MainWindow=w;
    w.ShowInTaskbar=false;w.ShowActivated=false;w.Opacity=0;w.Show();
    var minimum=new Size(830,535);
    void Pump(){
        var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(85)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);w.UpdateLayout();
    }
    void Check(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);}
    void Click(Button b){
        Check(b.IsEnabled&&b.IsVisible,"button "+b.Name);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));Pump();
    }
    IEnumerable<T> Children<T>(DependencyObject v)where T:DependencyObject{
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(v);i++){
            var c=VisualTreeHelper.GetChild(v,i);
            if(c is T t)yield return t;
            foreach(var item in Children<T>(c))yield return item;
        }
    }
    Pump();Click(App.Find<Button>(w,"Options"));
    var sheet=Sheet.Top(w).Root;
    T Field<T>(string id)where T:class=>App.Find<T>(sheet,id);
    var paths=Field<ListBox>("Paths");
    var outer=Field<Border>("ExclusionsBox");
    var search=Field<ScrollViewer>("SearchOptions");
    var save=Field<Button>("Save");
    var blank=Field<TextBlock>("Blank");
    Check(blank.IsVisible&&paths.Items.Count==0,"empty state");
    Check(!Children<TextBlock>(sheet).Any(t=>t.Text.StartsWith("Выберите системный диск")||t.Text.StartsWith("Нажмите «Применить»")),"obsolete hints");
    var testPaths=Enumerable.Range(1,80).Select(i=>Path.Combine(profile,"Пример "+i,new string('X',136))).ToArray();
    paths.ItemsSource=testPaths;blank.Visibility=Visibility.Collapsed;
    Rect Box(FrameworkElement el)=>el.TransformToAncestor(sheet).TransformBounds(new Rect(el.RenderSize));
    foreach(bool light in new[]{false,true}){
        Appearance.Select(light);
        double small=0;
        foreach(var size in new[]{new Size(1130,746),new Size(830,535),new Size(800,480),new Size(640,400),new Size(1024,640),new Size(1366,800),new Size(1470,870),new Size(940,565)}){
            App.FitToWorkArea(w,minimum,new Rect(new Point(),size));
            w.Width=size.Width;w.Height=size.Height;Pump();Pump();
            Check(w.ActualWidth<=size.Width+1&&w.ActualHeight<=size.Height+1,"work area");
            var list=Box(outer);var button=Box(save);double gap=button.Top-list.Bottom;
            Check(gap>=8&&gap<=12,"gap "+gap);
            Check(button.Bottom<=sheet.ActualHeight+1&&button.Right<=sheet.ActualWidth+1&&list.Height>=70,"button visibility, list height "+list.Height);
            Check(Box(Field<Button>("Add")).Bottom<=list.Top+1&&Box(search).Bottom<=list.Top+1,"no overlap");
            var scroll=Children<ScrollViewer>(paths).First();
            Check(scroll.ScrollableHeight>0&&scroll.ScrollableWidth==0,"independent vertical scrolling");
            paths.ScrollIntoView(testPaths.Last());search.ScrollToEnd();Pump();
            Check(paths.ItemContainerGenerator.ContainerFromIndex(testPaths.Length-1)!=null,"last exclusion reachable");
            Check(Box(Field<CheckBox>("IncludeSystem")).Bottom<=Box(search).Bottom+1,"bottom option reachable");
            if(size.Width==830)small=list.Height;
            if(size.Height>=800)Check(list.Height>small+150&&search.ScrollableHeight<1,"grows in large windows");
            Console.WriteLine("OK "+(light?"light ":"dark ")+size.Width+"x"+size.Height+" list="+list.Height+" gap="+gap+" settingsScroll="+Math.Round(search.ScrollableHeight));
        }
    }
    w.Left=710;w.Top=380;
    var simulated=new Rect(0,0,800,540);
    App.FitToWorkArea(w,minimum,simulated);Pump();
    Check(simulated.Contains(new Rect(w.Left,w.Top,w.ActualWidth,w.ActualHeight)),"window entirely in reduced working area");
    Console.WriteLine("OK window repositioned inside smaller work area");
    Click(Field<Button>("Cancel"));
    Click(App.Find<Button>(w,"Options"));sheet=Sheet.Top(w).Root;
    Check(Field<TextBlock>("Blank").IsVisible&&Field<ListBox>("Paths").Items.Count==0,"cancelled list not persisted");
    Click(Field<Button>("Save"));Check(Sheet.Top(w)==null,"apply works");
    w.Close();Console.WriteLine("OK empty state, apply, cancel, no old hints");
}
int status=1;
var thread=new Thread(()=>{try{TestLayout();status=0;}catch(Exception e){Console.WriteLine(e);}});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();thread.Join();
return status;
