using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

internal static class UiTools
{
    internal static void Trail(FrameworkElement win,string current,Func<string,bool> canVisit,Action<string> visit)
    {
        var line=App.Find<StackPanel>(win,"Trail");line.Children.Clear();
        var parts=new Stack<string>();
        for(string dir=current;;dir=Parent(dir)){parts.Push(dir);if(dir.Length==3)break;}
        while(parts.Count>0){
            string path=parts.Pop();
            bool here=Rules.CI.Equals(current,path);
            bool available=canVisit(path);
            string label=path.Length==3?path.Substring(0,2):Leaf(path);
            if(!here&&available){
                var b=new Button{Content=new TextBlock{Text=label},Style=(Style)win.FindResource("Link"),Height=31,
                    ToolTip=path,Tag=path,Padding=new Thickness(5,0,5,0)};
                b.Click+=(s,e)=>visit(path);
                line.Children.Add(b);
            }else{
                line.Children.Add(new TextBlock{Text=label,ToolTip=here?path:"Вне области поиска",
                    Foreground=Appearance.BrushFor(here?"Ink":"Quiet"),FontWeight=here?FontWeights.SemiBold:FontWeights.Normal,
                    VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,5,0)});
            }
            if(!here)line.Children.Add(new TextBlock{Text="›",Foreground=Appearance.BrushFor("Quiet"),
                FontSize=18,VerticalAlignment=VerticalAlignment.Center});
        }
        var scroll=App.Find<ScrollViewer>(win,"TrailScroll");
        scroll.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(scroll.ScrollToRightEnd));
    }
    internal static void Highlight(Button b,bool active)
    {
        b.SetResourceReference(Control.ForegroundProperty,active?"LinkInk":"Secondary");
        b.SetResourceReference(Control.BackgroundProperty,active?"AccentFill":"Panel");
        b.SetResourceReference(Control.BorderBrushProperty,active?"Focus":"Outline");
    }
    internal static void Reveal(Window host,Rules scope,string path,bool file)
    {
        _=new FolderView(host,"Содержимое папки",scope,file?path:null).Show(file?Parent(path):path);
    }
    internal static void WindowsSettings(Window host,bool storage)
    {
        Info.Question(host,storage?"Память Windows":"Установленные приложения",
            storage?"Для управления компонентами Windows откройте «Параметры Windows → Система → Память». Отдельные установщики, журналы и дампы можно изучить на вкладке «Системное».":
            "Установленные программы и их версии можно проверить в разделе «Параметры Windows → Приложения». Revelation не удаляет приложения.",null);
    }
}
internal sealed partial class MainView
{
    Preferences preferences=new Preferences();
    ScanOptions options=>preferences.Options;
    readonly DispatcherTimer saveTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
    bool settingsReadOnly,wasMaximized;
    string startupNotice;
    bool unavailable;
    void RememberPreferences()
    {
        if(settingsReadOnly)return;
        // Серия быстрых щелчков по сортировке требует только одной записи.
        saveTimer.Stop();saveTimer.Start();
    }
    void FlushPreferences(bool closing=false)
    {
        if(!saveTimer.IsEnabled)return;
        saveTimer.Stop();
        try{LocalState.SavePreferences(preferences);}
        catch(Exception e) when(Format.Expected(e)){
            if(!closing)_=Info.Question(Win,"Не удалось сохранить настройки",
                "Изменения будут действовать до закрытия приложения.\n"+e.Message,null);
        }
    }
    void RestoreWindowPreferences()
    {
        var area=SystemParameters.WorkArea;
        if(preferences.Width>0)Win.Width=Math.Max(Win.MinWidth,Math.Min(area.Width,preferences.Width));
        if(preferences.Height>0)Win.Height=Math.Max(Win.MinHeight,Math.Min(area.Height,preferences.Height));
        wasMaximized=preferences.Maximized;
        if(wasMaximized)Win.WindowState=WindowState.Maximized;
        Win.StateChanged+=(s,e)=>{
            if(Win.WindowState!=WindowState.Minimized)wasMaximized=Win.WindowState==WindowState.Maximized;
        };
    }
    void SaveWindowPreferences()
    {
        var bounds=Win.RestoreBounds;
        if(!bounds.IsEmpty&&bounds.Width>0&&bounds.Height>0){
            int width=(int)Math.Round(bounds.Width),height=(int)Math.Round(bounds.Height);
            if(width!=preferences.Width||height!=preferences.Height||wasMaximized!=preferences.Maximized){
                preferences.Width=width;preferences.Height=height;preferences.Maximized=wasMaximized;
                RememberPreferences();
            }
        }
        FlushPreferences(true);
    }
    void InitializeOptions()
    {
        try{preferences=LocalState.LoadPreferences();}
        catch(Exception e) when(Format.Expected(e)){
            settingsReadOnly=true;
            startupNotice="Не удалось прочитать параметры поиска. Изменения действуют до выхода.";
        }
        try{options.Excluded=LocalState.Exclusions();}
        catch(Exception e){
            unavailable=true;
            Win.Loaded+=(sender,args)=>Error(new IOException("Не удалось проверить сохранённые исключения. Поиск отключён.\n"+e.Message));
        }
        if(!unavailable&&!Rules.CI.Equals(Scope,Rules.Home)){
            try{Scope=CheckedScope(Scope);}
            catch(Exception e) when(Format.Expected(e)||e is ArgumentException||e is NotSupportedException){
                Scope=Rules.Home;
                startupNotice="Прошлая область поиска недоступна. Выбран «Мой профиль».";
            }
        }else Scope=Rules.Home;
        RestoreWindowPreferences();
        saveTimer.Tick+=(s,e)=>FlushPreferences();
        Btn("Sort").Content=sortNames[order];
        dup.IsChecked=preferences.Compare;
        dup.Checked+=CompareChanged;
        dup.Unchecked+=CompareChanged;
        Btn("Start").IsEnabled=!unavailable;
        Btn("Options").Click+=(s,e)=>Settings();
        Btn("Mode").Click+=(s,e)=>Settings();
        Btn("Analysis").Click+=(s,e)=>{if(!busy&&result!=null)try{new AnalysisView(Win,result).Show();}catch(Exception ex){Error(ex);}};
        UpdateOptions();
    }
    void CompareChanged(object sender,RoutedEventArgs e)
    {
        bool value=dup.IsChecked==true;
        if(preferences.Compare==value)return;
        preferences.Compare=value;
        RememberPreferences();
    }
    void UpdateOptions()
    {
        string mode=options.Fast?"Быстрый":"Глубокий";
        Btn("Mode").Content=mode+"  ›";
        Btn("Search").ToolTip=mode+" поиск  ·  до "+options.Workers+" потоков";
        Btn("Options").ToolTip=mode+" поиск  ·  системные файлы "+(options.IncludeSystem?"включены":"выключены")+"  ·  параметры и исключения";
        dup.Content="Искать дубли от "+options.MinMb+" МиБ";
        Get<CheckBox>("ResultDup").Content="Дубли от "+options.MinMb+" МиБ";
    }
    void Settings()
    {
        if(busy||unavailable)return;
        Locations.IsOpen=false;
        var page=new Sheet(Win,"Options",642);var w=page.Root;
        var body=App.Find<Grid>(w,"OptionsBody");
        var fields=App.Find<ScrollViewer>(w,"SearchOptions");
        var heading=App.Find<DockPanel>(w,"ExclusionsHeader");
        // На низких окнах прокручиваем параметры отдельно, оставляя место для списка и кнопок.
        void FitOptions(object sender,SizeChangedEventArgs args){
            double available=Math.Max(0,body.ActualHeight-heading.DesiredSize.Height);
            fields.MaxHeight=available-Math.Min(86,available*.35);
        }
        body.SizeChanged+=FitOptions;
        heading.SizeChanged+=FitOptions;
        var edit=options.Copy();
        var paths=edit.Excluded.ToList();
        Func<string,Button> button=id=>App.Find<Button>(w,id);
        var list=App.Find<ListBox>(w,"Paths");
        var compare=App.Find<CheckBox>(w,"Compare");
        var reuse=App.Find<CheckBox>(w,"Remember");
        var includeSystem=App.Find<CheckBox>(w,"IncludeSystem");
        includeSystem.IsChecked=edit.IncludeSystem;
        compare.IsChecked=dup.IsChecked;reuse.IsChecked=edit.ReuseHashes;
        Action paint=()=>{
            UiTools.Highlight(button("Fast"),edit.Fast);UiTools.Highlight(button("Deep"),!edit.Fast);
            foreach(int n in new[]{10,50,100})UiTools.Highlight(button("Size"+n),edit.MinMb==n);
            foreach(int n in new[]{1,2,4})UiTools.Highlight(button("Workers"+n),edit.Workers==n);
            App.Find<TextBlock>(w,"Description").Text=edit.Fast?
                "Известные места хранения кэшей, Temp и загрузки. В выбранной папке дополнительно проверяются два уровня. Карта будет частичной.":
                "Все доступные папки с учётом исключений. Показывает карту, возможные остатки приложений и неизвестные кэши.";
            list.ItemsSource=paths.ToArray();
            App.Find<TextBlock>(w,"Blank").Visibility=paths.Count==0?Visibility.Visible:Visibility.Collapsed;
        };
        button("Fast").Click+=(s,e)=>{edit.Fast=true;paint();};
        button("Deep").Click+=(s,e)=>{edit.Fast=false;paint();};
        foreach(int n in new[]{10,50,100})button("Size"+n).Click+=(s,e)=>{edit.MinMb=n;compare.IsChecked=true;paint();};
        foreach(int n in new[]{1,2,4})button("Workers"+n).Click+=(s,e)=>{edit.Workers=n;paint();};
        button("Add").Click+=async (s,e)=>{
            var picker=edit.Copy();picker.IncludeSystem=includeSystem.IsChecked==true;picker.Excluded=Array.Empty<string>();
            var dir=await new FolderView(Win,"Исключить папку и всё её содержимое",pickerOptions:picker).Show(Scope);
            if(dir==null)return;
            if(!paths.Contains(dir,Rules.CI))paths.Add(dir);
            paint();
        };
        list.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{
            if(e.OriginalSource is Button b && b.Tag as string=="Forget"){paths.Remove((string)b.DataContext);paint();}
        }));
        button("Save").Click+=async (s,e)=>{
            edit.Excluded=paths.ToArray();edit.ReuseHashes=reuse.IsChecked==true;
            edit.IncludeSystem=includeSystem.IsChecked==true;
            try{
                if(!await Commit(edit,compare.IsChecked==true))return;
                page.Close(true);
                FlushPreferences();
            }catch(Exception ex){_=Info.Question(Win,"Не удалось применить",ex.Message,null);}
        };
        paint();page.Open();
    }
    async Task<bool> Commit(ScanOptions edit,bool? compare=null)
    {
        if(!edit.Excluded.SequenceEqual(options.Excluded,Rules.CI)){
            if(result!=null&&selection.Count!=0&&!await Info.Question(Win,"Обновить исключения?",
                "Изменение исключений сбросит отметки. Файлы останутся на месте.","Применить"))return false;
            LocalState.SaveExclusions(edit.Excluded);
            if(result!=null){
                result.Rules.Options.Excluded=edit.Excluded.ToArray();
                var hide=new Outcome();
                foreach(var f in allRows.SelectMany(g=>g.Files))if(edit.Excludes(f.Path))hide.Removed.Add(f);
                result.ApplyOutcome(hide);
                result.Report.Changed=true;
                Text("Stats").Text="Исключения изменились. Для обновления карты повторите поиск.";
                Btn("Analysis").IsEnabled=false;
                BindGroups();if(tab==4)tab=0;Refresh();
            }
        }
        preferences.Options=edit;
        if(compare.HasValue)dup.IsChecked=compare.Value;
        RememberPreferences();
        UpdateOptions();Drive();return true;
    }
    async Task<bool> AddExclusion(object target)
    {
        if(busy||result==null)return false;
        try{
            var scan=result;
            var folder=await FolderView.PickExclusion(Win,scan,target);
            if(folder==null||result!=scan||busy||!Win.IsVisible)return false;
            if(!Rules.Under(folder,scan.Rules.Scope)||options.Excludes(folder))
                throw new IOException("Эта папка уже исключена или находится за пределами поиска.");
            using(var chain=new Chain(folder)){}
            var edit=options.Copy();
            edit.Excluded=edit.Excluded.Concat(new[]{folder}).Distinct(Rules.CI).ToArray();
            return await Commit(edit);
        }catch(Exception ex){_=Info.Question(Win,"Не удалось добавить исключение",ex.Message,null);return false;}
    }
    void InspectItem(Item f)
    {
        if(busy||result==null)return;
        var panel=new StackPanel{Margin=new Thickness(25)};
        panel.Children.Add(new TextBlock{Text=f.Name,TextWrapping=TextWrapping.Wrap,FontSize=21,FontWeight=FontWeights.SemiBold});
        panel.Children.Add(new TextBox{Text=f.Path,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,20),Foreground=Appearance.BrushFor("LinkInk")});
        panel.Children.Add(new TextBlock{Text="Почему в списке",FontWeight=FontWeights.SemiBold,FontSize=16});
        panel.Children.Add(new TextBlock{Text=f.Explanation,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,25),Foreground=Appearance.BrushFor("Secondary")});
        var commands=new WrapPanel();
        var reveal=new Button{Content=f.IsDirectory?"Открыть папку":"Показать в папке"};
        var exclude=new Button{Content="Добавить в исключения",Margin=new Thickness(8,0,8,0),ToolTip=f.IsDirectory?f.Path:Parent(f.Path)};
        var close=new Button{Content="Закрыть",Style=(Style)Win.FindResource("Accent")};
        var page=new Sheet(Win,new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},660,true);
        close.Click+=(s,e)=>page.Close();
        reveal.Click+=(s,e)=>{try{UiTools.Reveal(Win,result.Rules,f.Path,!f.IsDirectory);}catch(Exception ex){_=Info.Question(Win,"Не удалось открыть",ex.Message,null);}};
        exclude.Click+=async (s,e)=>{if(await AddExclusion(f))page.Close(true);};
        commands.Children.Add(reveal);commands.Children.Add(exclude);commands.Children.Add(close);
        panel.Children.Add(commands);page.Open();
    }
}
