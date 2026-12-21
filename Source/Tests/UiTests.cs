using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Revelation;

internal static partial class Tests
{
    static void Pump(Window win)
    {
        win.UpdateLayout();
        win.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        win.UpdateLayout();
    }
    static void Capture(Window w,string file)
    {
        Pump(w);
        var view=(FrameworkElement)w.Content;
        var bitmap=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(view);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var output=File.Create(Native.Join(work,file+".png"))) png.Save(output);
    }
    static IEnumerable<T> AllControls<T>(DependencyObject p) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++)
        {
            var c=VisualTreeHelper.GetChild(p,i);if(c is T a)yield return a;
            foreach(var sub in AllControls<T>(c))yield return sub;
        }
    }
    static void Click(ButtonBase b)
    {
        if(!b.IsEnabled)throw new Exception("button disabled "+b.Name);
        b.GetType().GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(b,null);
    }
    static partial void Ui()
    {
        var app=App.Init(Path.Combine(work,"appearance-"+Guid.NewGuid().ToString("N")));
        // Синтетические клики выполняются без Application.Run. Устанавливаем его контекст диспетчера.
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var view=new MainView();
        var win=view.Win;
        win.ShowInTaskbar=false;win.ShowActivated=false;
        app.MainWindow=win;
    win.Show();Capture(win,"start");
    var footer=App.Find<Border>(win,"Footer");
    var preview=App.Find<Button>(win,"Preview");
    var search=App.Find<Button>(win,"Search");
    var resultChoose=App.Find<Button>(win,"ResultChoose");
    Assert(!search.IsVisible && !resultChoose.IsVisible,"only welcome controls before first scan");
    Assert(!footer.IsVisible && !preview.IsEnabled && preview.Content.ToString()=="Подтвердить выбор","no footer on welcome");
    var lightMode=App.Find<RadioButton>(win,"LightMode");
    var darkMode=App.Find<RadioButton>(win,"DarkMode");
    Assert(darkMode.IsChecked==true && !Appearance.IsLight,"default dark palette");
    Click(lightMode);Pump(win);
    Assert(Appearance.IsLight && Appearance.ReadPreference(),"light theme saved");
    Capture(win,"start-light");
    Click(darkMode);Pump(win);
    Assert(!Appearance.IsLight && !Appearance.ReadPreference(),"dark theme saved");
    var choose=App.Find<Button>(win,"Choose");
    Click(choose);Pump(win);Assert(view.Locations.IsOpen,"open list of drives");
    Click(choose);Pump(win);Assert(!view.Locations.IsOpen,"second click closes list of drives");
    Click(choose);Pump(win);Assert(view.Locations.IsOpen,"third click opens list of drives");
    Click(choose);Pump(win);
        win.Width=940;win.Height=660;
        Capture(win,"compact");
        win.Width=1140;win.Height=765;
        var scan=Fixture(false);
        view.Scope=folder;view.Drive();view.Present(scan);
        Pump(win);
        var rows=App.Find<ListBox>(win,"Rows");
        Assert(footer.IsVisible && !preview.IsEnabled,"empty results footer");
        Assert(search.IsVisible && resultChoose.IsVisible && App.Find<TextBlock>(win,"UsedSpace").Text.Contains(" из "),"disk usage, scope and search in toolbar");
        Click(resultChoose);Pump(win);Assert(view.Locations.IsOpen && view.Locations.PlacementTarget==resultChoose,"toolbar opens the scope menu");
        Click(resultChoose);Pump(win);Assert(!view.Locations.IsOpen,"toolbar menu closes on second click");
        var resultDup=App.Find<CheckBox>(win,"ResultDup");
        Click(resultDup);Pump(win);
        Assert(App.Find<CheckBox>(win,"Dup").IsChecked==true,"duplicate setting synced");
        Click(resultDup);Pump(win);
    var toggle=AllControls<CheckBox>(rows).First(c=>(string)c.Tag=="Group");
        Click(toggle);Pump(win);
        var active=scan.Groups.First();
        Assert(active.Files.All(f=>f.Selected),"WPF group selected");
        Capture(win,"results");
        var sample=scan.Groups.First(g=>g.Files.Count>2);
        Func<Button> arrow=()=>AllControls<Button>(rows).First(c=>c.DataContext==sample && (string)c.Tag=="Files");
    Click(arrow());Pump(win);
    Assert(sample.Expanded && win.OwnedWindows.Count==0,"arrow expanded in place");
    Func<ListBox> children=()=>AllControls<ListBox>(rows).First(c=>c.DataContext==sample && (string)c.Tag=="Children");
    var only=AllControls<CheckBox>(children()).First();
    Click(only);Pump(win);
    Assert(sample.Files.Count(f=>f.Selected)==1 && sample.Mark==null && preview.IsEnabled,"inline single selection and partial group");
    Capture(win,"detail");
    var filter=AllControls<TextBox>(rows).First(t=>t.DataContext==sample && (string)t.Tag=="FilterFiles");
    filter.Text="unmarked.tmp";Pump(win);
    Assert(children().Items.Count==1,"filter inline files");
    var allFiles=AllControls<Button>(rows).First(b=>b.DataContext==sample && (string)b.Tag=="ToggleAll");
    Click(allFiles);Pump(win);
    Assert(sample.Mark==true&&allFiles.Content.ToString()=="Убрать всё","select all available files");
    Click(allFiles);Pump(win);
    Assert(sample.Mark==false&&allFiles.Content.ToString()=="Выбрать всё","clear whole group");
    Click(AllControls<CheckBox>(children()).First(c=>c.IsEnabled));Pump(win);
    filter.Text="";Pump(win);
    Click(arrow());Pump(win);
    Assert(!sample.Expanded && sample.Mark==null && win.OwnedWindows.Count==0,"collapse preserves selection");
    Click(arrow());Pump(win);
    // После сброса фильтра отмеченная строка может оказаться за видимой частью списка.
    var marked=sample.Files.Single(f=>f.Selected);
    children().ScrollIntoView(marked);Pump(win);
    var markedRow=AllControls<CheckBox>(children()).First(c=>c.DataContext==marked);
    Assert(markedRow.IsChecked==true,"reopened group shows selected file");
    Click(markedRow);Pump(win);
    Assert(sample.Mark==false,"single file deselected");
    Click(arrow());Pump(win);
    var selection=new Selection(active.Files);
        var review=new Confirmation(win,selection.All,"Выбранные файлы","Восстановление не предусмотрено. Закройте связанные приложения. Занятые или изменённые файлы будут пропущены.",scan.Rules);
        
        _=review.Show();Pump(win);
        var go=App.Find<Button>(review.Root,"Apply");
    Assert(go.IsEnabled && !App.Find<CheckBox>(review.Root,"Risk").IsVisible
        && App.Find<CheckBox>(review.Root,"Prune").IsChecked!=true
        && App.Find<CheckBox>(review.Root,"Recycle").IsChecked!=true,
        "standard files need only the explicit delete button, folder removal is opt-in");
        Capture(win,"review");
        review.Page.Close();
        Assert(selection.All.All(f=>File.Exists(f.Path)),"closed preview does not delete");
        var topSearch=App.Find<TextBox>(win,"Query");
        var paths=App.Find<Button>(win,"TogglePaths");
        topSearch.Text=" SETUP.EXE ";view.Refresh(true);Pump(win);
        Assert(rows.Items.Count==1 && active.Mark==true && App.Find<TextBlock>(win,"HiddenPicks").Text.Length>0,"case-insensitive search preserves hidden marks");
        Click(paths);Pump(win);
        Assert(((Group)rows.Items[0]).Expanded && !active.Expanded && paths.Content.ToString()=="Скрыть пути","expand visible paths");
        Click(lightMode);Pump(win);
        Assert(topSearch.Text==" SETUP.EXE " && active.Mark==true && ((Group)rows.Items[0]).Expanded,"selection, query and open group persist through theme change");
        Capture(win,"filtered-light");
        Click(darkMode);Pump(win);
        Click(paths);Pump(win);
        Assert(!((Group)rows.Items[0]).Expanded,"hide visible paths");
        Click(App.Find<Button>(win,"ClearQuery"));Pump(win);
        Assert(topSearch.Text.Length==0 && active.Mark==true && rows.Items.Count==scan.Groups.Count,"clear search keeps marked files");
        Click(paths);Pump(win);
        Assert(scan.Groups.All(g=>g.Expanded),"expand all paths");
        topSearch.Text="no-such-result";view.Refresh(true);Pump(win);
        Assert(rows.Items.Count==0 && !paths.IsEnabled && footer.IsVisible,"empty search retains panel");
        Click(App.Find<Button>(win,"Reset"));Pump(win);
        Assert(topSearch.Text.Length==0 && scan.Groups.All(g=>!g.Expanded && g.Mark==false && g.Filter.Length==0),"reset selection and search");
        Assert(AllControls<CheckBox>(rows).All(c=>c.IsChecked!=true),"selection state repainted");
        App.Find<TextBox>(win,"Query").Text="setup.exe";view.Refresh(true);Pump(win);
        active=scan.Groups.Single(g=>g.Files.Any(f=>f.Path==P(@"Downloads\setup.exe")));
        var one=active.Files.Single();
        Assert(ours.Contains(one.Path)&&one.Path==P(@"Downloads\setup.exe")&&File.Exists(one.Path),"exclusive test path");
        Click(AllControls<CheckBox>(rows).First(c=>c.DataContext==active));
        Assert(scan.Groups.SelectMany(g=>g.Files).Where(f=>f.Selected).Single()==one,"one test item selected");
        bool checkedList=false;
        win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            var dialog=Sheet.Top(win).Root;
            var files=App.Find<ListBox>(dialog,"Rows").Items.Cast<Item>().ToArray();
            if(files.Length!=1||files[0]!=one||!ours.Contains(files[0].Path)){Sheet.Top(win).Close();return;}
            checkedList=true;
            var apply=App.Find<Button>(dialog,"Apply");
            if(apply.IsEnabled || !App.Find<Border>(dialog,"Warning").IsVisible){checkedList=false;Sheet.Top(win).Close();return;}
            Capture(win,"manual");
            Click(App.Find<CheckBox>(dialog,"Risk"));
            if(!apply.IsEnabled){checkedList=false;Sheet.Top(win).Close();return;}
            Click(apply);
        }));
        Click(App.Find<Button>(win,"Preview"));Pump(win);
        Assert(checkedList,"manual confirmation requires risk acknowledgment and exact test path");
        bool ended=false;
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
        var limit=DateTime.UtcNow.AddSeconds(12);
        timer.Tick+=(sender,e)=>{
            var log=Sheet.Top(win);
            if(log!=null){
                ended=AllControls<TextBox>(log.Root).Any(b=>b.Text.Contains(one.Path) && b.Text.Contains("Удалено"));
                Capture(win,"outcome");log.Close();frame.Continue=false;
            }
            if(DateTime.UtcNow>limit)frame.Continue=false;
        };
        timer.Start();Dispatcher.PushFrame(frame);timer.Stop();
        Assert(ended && !File.Exists(one.Path) && ours.Where(p=>p!=one.Path).All(File.Exists),"GUI test deletion, result log, other files preserved");
        Assert(win.IsVisible && !win.Dispatcher.HasShutdownStarted && footer.IsVisible && !preview.IsEnabled && rows.IsVisible && search.IsVisible,"cleanup keeps the results screen with disabled preview");
        Assert(topSearch.Text=="setup.exe" && rows.Items.Count==0 && !scan.Groups.SelectMany(g=>g.Files).Any(f=>f==one || f.Selected),"removed item disappears and filter remains");
        Click(App.Find<Button>(win,"ClearQuery"));Pump(win);
        Assert(rows.Items.Count==scan.Groups.Count && rows.Items.Count>0,"other groups still available before rescan");
        Click(search);
        Assert(!footer.IsVisible && !preview.IsEnabled,"footer hidden during scan");
    var scanFrame=new DispatcherFrame();
        var poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(70)};
        limit=DateTime.UtcNow.AddSeconds(10);
        poll.Tick+=(s,e)=>{if(rows.IsVisible||DateTime.UtcNow>limit)scanFrame.Continue=false;};
        poll.Start();Dispatcher.PushFrame(scanFrame);poll.Stop();
        Assert(rows.IsVisible&&rows.Items.Count>0 && !App.Find<Button>(win,"Preview").IsEnabled,"scan button and unselected results");
        Seed(@"Downloads\first.dat",new string('t',131072));
        Seed(@"Downloads\second.dat",new string('t',131072));
        var repeated=new Scan(new Rules(folder,folder),System.Threading.CancellationToken.None,65536);
        repeated.Run();
        view.Present(repeated);Pump(win);
        Click(App.Find<Button>(win,"Tab3"));Pump(win);
        Assert(rows.Items.Count==1 && ((Group)rows.Items[0]).IsDuplicate,"duplicate tab");
        Click(AllControls<CheckBox>(rows).First(c=>(string)c.Tag=="Group"));
    Pump(win);
    var choices=AllControls<CheckBox>(rows).Where(c=>(string)c.Tag=="PickFile").ToList();
    Assert(choices.Count==2 && win.OwnedWindows.Count==0,"duplicate expansion inside list");
    Click(choices[0]);Pump(win);
    Assert(!choices[1].IsEnabled && choices[0].IsEnabled && repeated.Groups.Single(g=>g.IsDuplicate).Files.Count(f=>f.Selected)==1,"UI keeps at least one duplicate");
    Click(choices[0]);Pump(win);
    Assert(choices.All(c=>c.IsEnabled) && !preview.IsEnabled && footer.IsVisible,"duplicate choice reversible");
    win.Close();
    }
}
