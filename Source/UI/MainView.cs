using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

#if PACKAGED
namespace Revelation;
#endif

internal sealed partial class MainView
{
    internal readonly Window Win=App.Create("Main");
    T Get<T>(string id) where T:class => App.Find<T>(Win,id);
    Button Btn(string id)=>Get<Button>(id);
    TextBlock Text(string id)=>Get<TextBlock>(id);
    internal string Scope {get=>preferences.Scope;set=>preferences.Scope=value;}
    readonly ListBox rows;
    readonly TextBox query;
    readonly CheckBox dup;
    internal readonly InlineMenu Locations,sortMenu;
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(160)};
    readonly DispatcherTimer debounce=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
    CancellationTokenSource stop;
    Meter meter;
    Scan result;
    SelectionManager selection;
    readonly ResultFilter filter=new ResultFilter();
    int order=>preferences.Order;
    int tab;
    bool busy=>stop!=null;
    bool cleaning;
    List<Group> allRows=new List<Group>();
    const int systemTab=5,findingsTab=6,emptyTab=7;
    static readonly string[] tabs={"Все","Кэш и временные","Проверить","Дубли","Выбрано","Системное","Неоднозначные","Пустые папки"};
    internal MainView()
    {
        InlineMenu.Attach(Win);
        Locations=new InlineMenu(Win);sortMenu=new InlineMenu(Win);
        query=Get<TextBox>("Query"); rows=Get<ListBox>("Rows");dup=Get<CheckBox>("Dup");
        var light=Get<RadioButton>("LightMode");
        var dark=Get<RadioButton>("DarkMode");
        (Appearance.IsLight?light:dark).IsChecked=true;
        light.Checked+=(s,e)=>Appearance.Select(true);
        dark.Checked+=(s,e)=>Appearance.Select(false);
        Btn("Choose").Click+=Choose;
        Btn("ResultChoose").Click+=Choose;
        Locations.Closed+=()=>{Text("ChooseArrow").Text=Text("ResultArrow").Text="\uE70D";};
        Win.PreviewKeyDown+=(s,e)=>{
            if(e.Handled||Sheet.Top(Win)!=null||!rows.IsVisible||busy)return;
            if(e.Key==System.Windows.Input.Key.F && System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control)
            { query.Focus();query.SelectAll();e.Handled=true; }
            else if(e.Key==System.Windows.Input.Key.Escape && query.IsKeyboardFocused && query.Text.Length!=0)
            { ClearSearch();e.Handled=true; }
        };
        Get<DockPanel>("Header").SizeChanged+=(s,e)=>UpdateBrand();
        InitializeOptions();
        Btn("ClearHidden").Click+=(s,e)=>ClearHidden();
        Btn("Sort").Click+=(s,e)=>ChangeOrder();
        Btn("Start").Click+=StartSearch;
        Btn("Search").Click+=StartSearch;
        Btn("EnableSystem").Click+=async (s,e)=>{
            if(busy||result==null||!Rules.CI.Equals(result.Rules.Scope,Scope))return;
            options.IncludeSystem=true;RememberPreferences();UpdateOptions();Drive();await RunScan();
        };
        Btn("Stop").Click+=(s,e)=>Cancel();
        Btn("Reset").Click+=(s,e)=>ResetSearch();
        Btn("TogglePaths").Click+=(s,e)=>TogglePaths();
        Btn("Preview").Click+=async (s,e)=>await Preview();
        Btn("ClearQuery").Click+=(s,e)=>ClearSearch();
        for(int i=0;i<tabs.Length;i++){int index=i; Btn("Tab"+i).Click+=(s,e)=>{tab=index;Refresh(true);};}
        rows.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler(RowClick));
        rows.PreviewMouseRightButtonDown+=(s,e)=>{
            var row=ResultRow(e.OriginalSource as DependencyObject);
            if(row==null||busy)return;
            e.Handled=true;
            ResultMenu(row,e.GetPosition(row));
        };
        rows.PreviewKeyDown+=(s,e)=>{
            if(e.Key!=System.Windows.Input.Key.Apps&&!(e.Key==System.Windows.Input.Key.F10&&
                System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Shift))return;
            var row=ResultRow(e.OriginalSource as DependencyObject);
            if(row==null||busy)return;
            e.Handled=true;ResultMenu(row,new Point(28,Math.Min(40,row.ActualHeight)));
        };
        rows.LayoutUpdated+=(s,e)=>ShowVisibleRows();
        rows.MouseDoubleClick+=(s,e)=>{
            if(!(e.OriginalSource is Visual origin))return;
            for(DependencyObject p=origin;p!=null && p!=rows;p=VisualTreeHelper.GetParent(p))
            {
                if(p is ButtonBase || p is TextBox || p is ListBox)return;
                if(p is ListBoxItem row)
                {
                    if(row.DataContext is Group group)ToggleGroup(group);
                    return;
                }
            }
        };
        rows.PreviewMouseWheel+=(s,e)=>{
            if(!(e.OriginalSource is Visual v))return;
            for(DependencyObject p=v;p!=null && p!=rows;p=VisualTreeHelper.GetParent(p))
            {
                if(!(p is ListBox list) || (string)list.Tag!="Children")continue;
                var viewer=Child<ScrollViewer>(list);
                if(viewer!=null && (e.Delta>0 ? viewer.VerticalOffset>0 : viewer.VerticalOffset<viewer.ScrollableHeight))return;
                var outer=Child<ScrollViewer>(rows);
                if(outer!=null){outer.ScrollToVerticalOffset(outer.VerticalOffset-e.Delta*.65);e.Handled=true;}
                return;
            }
        };
        timer.Tick+=(s,e)=>Progress();
        debounce.Tick+=async (s,e)=>{
            debounce.Stop();
            if(result==null||busy)return;
            var expected=result;var text=query.Text.Trim();
            if(await filter.Find(allRows,text) && result==expected && !busy && query.Text.Trim()==text)Refresh(true);
        };
        query.TextChanged+=(s,e)=>{
            filter.Stop();
            bool empty=query.Text.Length==0;
            Text("Hint").Visibility=empty?Visibility.Visible:Visibility.Collapsed;
            Btn("ClearQuery").Visibility=empty?Visibility.Collapsed:Visibility.Visible;
            debounce.Stop();
            if(result!=null&&!busy)debounce.Start();
        };
        Win.Closing+=(s,e)=>{
            if(busy){e.Cancel=true;Cancel();return;}
            SaveWindowPreferences();
            filter.Stop();debounce.Stop();InlineMenu.Dismiss(Win);
            while(Sheet.Top(Win)!=null)Sheet.Top(Win).Close();
        };
        ResetResult(startupNotice); Drive();
    }
    void Choose(object sender,RoutedEventArgs e)
    {
        if(Locations.IsOpen){Locations.IsOpen=false;return;}
        var anchor=(Button)sender;
        Locations.PlacementTarget=anchor;
        var menu=new StackPanel{Width=Math.Max(320,anchor.ActualWidth-12)};
        Locations.Child=InlineMenu.Frame(menu);
        Add(menu,"Мой профиль   ·   "+Rules.Home,()=>SetScope(Rules.Home));
        foreach(var d in DriveInfo.GetDrives())
        {
            try {if(d.DriveType==DriveType.Fixed && d.IsReady && d.DriveFormat=="NTFS"){
                string path=d.Name; Add(menu,"Диск "+path+"    ·    "+Format.Size(d.TotalFreeSpace)+" свободно",()=>SetScope(path));}}
            catch(Exception ex) when(Format.Expected(ex)){}
        }

        Add(menu,"Выбрать папку…",async ()=>{
            var folder=await new FolderView(Win,"Папка для поиска",pickerOptions:options).Show(Scope);
            if(folder!=null)SetScope(folder);
        });
        Locations.IsOpen=true;
        Text(anchor.Name=="Choose"?"ChooseArrow":"ResultArrow").Text="\uE70E";
    }
    void Add(StackPanel panel,string title,Action action)
    {
        var option=new Button{Content=new TextBlock{Text=title,TextTrimming=TextTrimming.CharacterEllipsis},
            ToolTip=title,FontFamily=Win.FontFamily,FontSize=14,FontWeight=FontWeights.Normal,
            Background=Brushes.Transparent,Foreground=Win.Foreground,BorderBrush=Brushes.Transparent,
            HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(12,0,12,0)};
        option.Click+=(s,e)=>{Locations.IsOpen=false;action();};
        option.PreviewKeyDown+=(s,e)=>{
            if(e.Key==System.Windows.Input.Key.Escape){Locations.IsOpen=false;Locations.PlacementTarget.Focus();e.Handled=true;}
        };
        panel.Children.Add(option);
    }
    async Task<bool> CanReset() => selection==null||selection.Count==0||
        await Info.Question(Win,"Начать новый поиск?","Текущий выбор будет сброшен. Файлы останутся на месте.","Продолжить");
    string CheckedScope(string path)
    {
        var rules=new Rules(path,options);
        using(var chain=new Native.Chain(rules.Scope))return rules.Scope;
    }
    void SetScope(string p)
    {
        if(Rules.CI.Equals(p,Scope))return;
        try
        {
            Scope=CheckedScope(p);
            RememberPreferences();
            Drive();
        }
        catch(Exception e){Error(e);}
    }
    static Point Dial(double t,double radius)
    {
        double a=(132+276*t)*Math.PI/180;
        return new Point(150+radius*Math.Cos(a),150+radius*Math.Sin(a));
    }
    static PathGeometry Gauge(double value)
    {
        var a=new PathFigure{StartPoint=Dial(0,122)};
        a.Segments.Add(new ArcSegment(Dial(value,122),new Size(122,122),0,276*value>180,SweepDirection.Clockwise,true));
        return new PathGeometry(new[]{a});
    }
    internal void Drive()
    {
        Text("Scope").Text=Rules.CI.Equals(Scope,Rules.Home)?"Мой профиль   ·   "+Scope:Scope.Length==3?"Диск "+Scope+(options.IncludeSystem?"   ·   с системными папками":"   ·   без системных папок"):Scope;
        Text("Scope").ToolTip=Scope;
        Text("ResultScope").Text=Rules.CI.Equals(Scope,Rules.Home)?"Мой профиль":Scope.Length==3?"Диск "+Scope.Substring(0,2):Native.Leaf(Scope);
        Btn("ResultChoose").ToolTip=Text("Scope").Text;
        UpdateScopeNotice();
        Text("Drive").Text="Диск "+Scope.Substring(0,2);
        var ticks=new GeometryGroup();
        for(int i=0;i<=80;i++)ticks.Children.Add(new LineGeometry(Dial(i/80d,136),Dial(i/80d,i%5==0?147:142)));
        Get<System.Windows.Shapes.Path>("Ticks").Data=ticks;
        Get<System.Windows.Shapes.Path>("Rail").Data=Gauge(1);
        var freeText=Get<System.Windows.Documents.Run>("Free");
        var capacity=Get<System.Windows.Documents.Run>("Capacity");
        try
        {
            var d=new DiskService(Scope);
            long free=d.Free,total=d.Total;
            if(total<=0)throw new IOException("Нет данных о диске.");
            freeText.Text=Format.Size(free);
            capacity.Text=" свободно из "+Format.Size(total);
            double portion=d.Fraction;
            Text("Percent").Text=(100*portion).ToString("0")+"%";
            Get<System.Windows.Shapes.Path>("Arc").Data=Gauge(portion);
            Text("UsageTitle").Text=Text("Drive").Text+"  ·  "+Text("Percent").Text+" занято";
            Text("UsedSpace").Text=Format.Size(total-free)+" из "+Format.Size(total);
        }
        catch(Exception e) when(Format.Expected(e)){
            Text("UsageTitle").Text=Text("Drive").Text;
            Text("UsedSpace").Text="Нет доступа";
            freeText.Text="—"; Text("Percent").Text="—";capacity.Text="Нет доступа";Get<System.Windows.Shapes.Path>("Arc").Data=null;
        }
        Get<StackPanel>("DiskUsage").ToolTip=freeText.Text+capacity.Text;
    }
    void UpdateScopeNotice()
    {
        var note=Text("PreviousScope");
        bool changed=result!=null && !Rules.CI.Equals(result.Rules.Scope,Scope);
        note.Visibility=changed?Visibility.Visible:Visibility.Collapsed;
        note.Text=changed?"До запуска поиска показаны результаты для "+result.Rules.Scope:"";
        note.ToolTip=note.Text;
    }
    void UpdateBrand()
    {
        bool compact=Get<Grid>("ScanTools").Visibility==Visibility.Visible && Get<DockPanel>("Header").ActualWidth<920;
        Text("BrandTitle").Visibility=compact?Visibility.Collapsed:Visibility.Visible;
    }
    void View(string name)
    {
        foreach(var id in new[]{"Welcome","Waiting","Results"}) Get<FrameworkElement>(id).Visibility=id==name?Visibility.Visible:Visibility.Collapsed;
        Get<Grid>("ScanTools").Visibility=name=="Results"?Visibility.Visible:Visibility.Collapsed;
        UpdateBrand();
        Get<Border>("Footer").Visibility=name=="Results"||(name=="Waiting"&&cleaning)?Visibility.Visible:Visibility.Collapsed;
        InlineMenu.Dismiss(Win);
        Get<StackPanel>("Actions").IsEnabled=name=="Results" && selection!=null && selection.Count>0 && !busy;
        Text("HeaderScope").Text=name=="Waiting"?(cleaning?result.Rules.Scope:Scope):"";
        Text("HeaderScope").ToolTip=Text("HeaderScope").Text;
    }
    void ResetResult(string status=null)
    {
        rows.ItemsSource=null;result=null;selection=null;tab=0;debounce.Stop();query.Clear();
        UpdateFooter();
        Text("Message").Text=status??"Поиск кэшей, временных файлов и остатков установки";
        View("Welcome");
    }
    void Begin(Meter m,bool deleting)
    {
        filter.Stop();debounce.Stop();
        cleaning=deleting;meter=m;stop=new CancellationTokenSource();
        Btn("Options").IsEnabled=false;
        Btn("Stop").IsEnabled=true;
        Btn("Stop").Content="Остановить";
        View("Waiting"); Progress();timer.Start();
    }
    void End()
    {
        timer.Stop();stop.Dispose();stop=null;Btn("Options").IsEnabled=true;Drive();
    }
    void Cancel(){if(!busy)return;stop.Cancel();Btn("Stop").IsEnabled=false;Btn("Stop").Content="Остановка…";}
    void Progress()
    {
        Text("Stage").Text=meter.Phase;
        var bar=Get<ProgressBar>("Progress");
        int total=cleaning?meter.Total:meter.HashTotal, n=cleaning?meter.Done:meter.Hashed;
        bar.IsIndeterminate=total==0;bar.Maximum=Math.Max(total,1);bar.Value=Math.Min(total,n);
        Text("Numbers").Text=total>0?"Обработано  "+n.ToString("N0")+" из "+total.ToString("N0"):
            "Папок  "+meter.Folders.ToString("N0")+"     ·     Файлов  "+meter.Visited.ToString("N0");
        Text("Location").Text=meter.Current;
    }
    async void StartSearch(object sender,RoutedEventArgs e)
    {
        if(!busy)await RunScan();
    }
    internal async Task RunScan()
    {
        Locations.IsOpen=false;
        if(!await CanReset() || !Win.IsVisible)return;
        debounce.Stop();
        try
        {
            options.Excluded=LocalState.Exclusions();
            var r=new Rules(Scope,options);
            using(var cts=new CancellationTokenSource())
            {
                var s=new Scan(r,dup.IsChecked==true,cts.Token);
                Begin(s.Stats,false);
                using(stop.Token.Register(cts.Cancel))
                {
                    await Task.Run((Action)s.Run);
                    stop.Token.ThrowIfCancellationRequested();
                }
                End(); Present(s);
            }
        }
        catch(OperationCanceledException){ScanFailed("Поиск остановлен");}
        catch(Exception e){ScanFailed("Поиск не завершён"); Error(e);}
    }
    void ScanFailed(string message)
    {
        if(busy)End();
        if(result==null){ResetResult(message);return;}
        Text("Stats").Text=message+". Показан предыдущий список.     "+result.Stats.Summary;
        View("Results");Refresh();
    }
    internal void Present(Scan s)
    {
        bool same=result!=null&&Rules.CI.Equals(result.Rules.Scope,s.Rules.Scope);
        bool showSystem=s.Rules.Options.IncludeSystem&&((tab==systemTab&&same)||
            (s.Groups.Count>0&&s.Groups.All(g=>g.IsSystem))||s.Rules.MachineContext(s.Rules.Scope)!=null);
        result=s;tab=showSystem?systemTab:s.EmptyGroups.Count>0&&(s.Groups.Count==0||same&&tab==emptyTab)?emptyTab:0;query.Clear();BindGroups();
        Btn("Analysis").IsEnabled=true;
        UpdateScopeNotice();
        Text("Stats").Text=s.Stats.Summary;
        View("Results");Refresh(true);
        query.Focus();
    }
    void ClearSearch()
    {
        query.Clear();Refresh(true);query.Focus();
    }
    void ResetSearch()
    {
        if(busy || result==null)return;
        selection.Clear();
        pendingRows.Clear();
        foreach(var g in allRows){g.NotifySelection();g.Expanded=false;g.Filter="";}
        tab=0;
        ClearSearch();
    }
    void BindGroups()
    {
        filter.Reset();sortedInput=null;sortedGroups=null;
        foreach(var old in allRows)old.FilterChanged-=InnerChanged;
        allRows=result.Groups.Concat(result.EmptyGroups).ToList();
        pendingRows=new HashSet<Group>(allRows.Where(g=>g.Deferred));
        selection=new SelectionManager(allRows);
        foreach(var g in allRows){
            g.FilterChanged-=InnerChanged;g.FilterChanged+=InnerChanged;
            g.Sort(order);
            g.NotifySelection();
        }
    }
    static readonly string[] sortNames={"Размер ↓","Название A-Z","Спорные ↓","Размер ↑","Название Z-A","Спорные ↑"};
    List<Group> sortedInput,sortedGroups;
    int sortedBy=-1;
    List<Group> Ordered(List<Group> input)
    {
        if(sortedInput==input&&sortedBy==order)return sortedGroups;
        var names=StringComparer.CurrentCultureIgnoreCase;
        IOrderedEnumerable<Group> items;
        switch(order){
            case 1:items=input.OrderBy(g=>g.Title,names);break;
            case 4:items=input.OrderByDescending(g=>g.Title,names);break;
            case 2:items=input.OrderByDescending(g=>g.ManualCount).ThenByDescending(g=>g.Bytes);break;
            case 5:items=input.OrderBy(g=>g.ManualCount).ThenByDescending(g=>g.Bytes);break;
            case 3:items=input.OrderBy(g=>g.Bytes);break;
            default:items=input.OrderByDescending(g=>g.Bytes);break;
        }
        sortedBy=order;sortedInput=input;
        return sortedGroups=items.ThenBy(g=>g.Title,names).ToList();
    }
    void SetOrder(int next)
    {
        preferences.Order=next;Btn("Sort").Content=sortNames[order];
        RememberPreferences();
        foreach(var g in allRows)g.Sort(order);
        Refresh(true);
    }
    void ChangeOrder()
    {
        if(sortMenu.IsOpen){sortMenu.IsOpen=false;return;}
        var body=new StackPanel{Width=153};
        var options=new Button[3];
        Action update=()=>{
            for(int index=0;index<3;index++){
                bool active=index==order%3;
                options[index].Content=sortNames[active?order:index];
                UiTools.Highlight(options[index],active);
            }
        };
        for(int i=0;i<options.Length;i++){
            int index=i;
            var option=options[i]=new Button{Tag="Sort"+i,Height=36,Padding=new Thickness(10,0,10,0),FontSize=13,
                HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,1,0,1)};
            if(i==2)option.ToolTip="По числу файлов, требующих проверки";
            option.Click+=(s,e)=>{
                SetOrder(order%3==index?(order+3)%6:index);
                update();
            };
            body.Children.Add(option);
        }
        update();sortMenu.PlacementTarget=Btn("Sort");sortMenu.Child=InlineMenu.Frame(body);
        sortMenu.IsOpen=true;
    }
    void InnerChanged()
    {
        if(selection!=null && rows.ItemsSource is List<Group> visible)DisplayHidden(visible);
    }
    void DisplayHidden(List<Group> visible)
    {
        int showing=visible.Sum(g=>g.Shown), hidden=selection.Count-showing;
        Get<DockPanel>("HiddenBar").Visibility=hidden>0?Visibility.Visible:Visibility.Collapsed;
        Text("HiddenPicks").Text=hidden>0?"Видно "+showing.ToString("N0")+" из "+selection.Count.ToString("N0")+" выбранных   ·   Скрыто "+hidden.ToString("N0"):"";
        Btn("ClearHidden").IsEnabled=!visible.Any(g=>g.Filtering);
    }
    void ClearHidden()
    {
        if(busy||selection==null)return;
        var visible=new HashSet<Group>(rows.Items.Cast<Group>());
        selection.Clear(f=>!visible.Contains(f.Owner)||!f.Owner.IsShown(f));
        foreach(var g in allRows)g.NotifySelection();
        Refresh();
    }
    void UpdatePathButton()
    {
        var visible=rows.ItemsSource as List<Group>;
        var toggle=Btn("TogglePaths");
        toggle.IsEnabled=visible!=null && visible.Count>0;
        toggle.Content=toggle.IsEnabled && visible.All(g=>g.Expanded)?"Скрыть пути":"Раскрыть пути";
    }
    HashSet<Group> pendingRows=new HashSet<Group>();
    void ShowVisibleRows()
    {
        if(pendingRows.Count==0||!rows.IsVisible)return;
        var viewport=Child<VirtualizingStackPanel>(rows);
        if(viewport==null)return;
        foreach(var row in viewport.Children.OfType<ListBoxItem>()){
            if(!(row.DataContext is Group group)||!pendingRows.Contains(group))continue;
            if(!group.Deferred){pendingRows.Remove(group);continue;}
            if(!row.IsArrangeValid || row.ActualHeight<=0)continue;
            double y=row.TranslatePoint(new Point(),rows).Y;
            if(y>=rows.ActualHeight||y+row.ActualHeight<=0)continue;
            pendingRows.Remove(group);
            group.ShowRows();
        }
    }
    void TogglePaths()
    {
        if(busy || result==null)return;
        if(debounce.IsEnabled)Refresh(true);
        var visible=rows.ItemsSource as List<Group>;
        if(visible==null || visible.Count==0)return;
        bool expand=visible.Any(g=>!g.Expanded);
        if(expand && visible.Count>1){
            foreach(var g in visible){
                if(g.Expanded)continue;
                pendingRows.Add(g);g.ExpandDeferred();
            }
        }else foreach(var g in visible){pendingRows.Remove(g);g.Expanded=expand;}
        UpdatePathButton();
    }
    bool Match(Group g,int i){
        if(i==4)return g.Mark!=false;
        if(i==emptyTab||g.IsDirectory)return i==emptyTab&&g.IsDirectory;
        if(i==systemTab)return g.IsSystem;
        if(g.IsSystem)return false;
        if(i==0)return true;
        if(g.IsAmbiguous||i==findingsTab)return g.IsAmbiguous&&i==findingsTab;
        return (i==1&&!g.Manual)||(i==2&&!g.IsDuplicate&&g.Manual)||(i==3&&g.IsDuplicate);
    }
    internal void Refresh(bool first=false)
    {
        if(result==null)return;
        debounce.Stop();
        string q=query.Text.Trim();
        var matches=Ordered(filter.Current(allRows,q));
        for(int i=0;i<tabs.Length;i++)
        {
            var t=Btn("Tab"+i);
            int count=matches.Count(g=>Match(g,i));
            bool system=i==systemTab;
            t.Content=system&&!result.Rules.Options.IncludeSystem?tabs[i]:tabs[i]+"  "+count.ToString("N0");
            bool hide=(i==3&&!result.WithDuplicates) || (q.Length>0 && i!=0 && i!=tab && count==0);
            if(system&&!result.Rules.Options.IncludeSystem&&result.Rules.Scope.Length>3)hide=true;
            t.Visibility=hide?Visibility.Collapsed:Visibility.Visible;
            t.SetResourceReference(Control.ForegroundProperty,tab==i?"LinkInk":"Quiet");
            if(tab==i)t.SetResourceReference(Control.BackgroundProperty,"AccentFill");
            else t.ClearValue(Control.BackgroundProperty);
        }
        var filtered=matches.Where(g=>Match(g,tab)).ToList();
        DisplayHidden(filtered);
        var scroll=VisualTreeHelper.GetChildrenCount(rows)>0 ? Child<ScrollViewer>(rows):null;
        double offset=first||scroll==null?0:scroll.VerticalOffset;
        bool changed=!(rows.ItemsSource is List<Group> current) || !current.SequenceEqual(filtered);
        if(changed)rows.ItemsSource=filtered;
        if(scroll!=null && (first||changed))scroll.ScrollToVerticalOffset(offset);
        Text("Empty").Text=filtered.Count!=0?"":q.Length>0 && allRows.Count>0?"По вашему запросу ничего не найдено.":tab==4?"Нет выбранных групп":"Подходящих файлов нет";
        if(tab==findingsTab&&filtered.Count==0&&result.Rules.Options.Fast)
            Text("Empty").Text="Чтобы проверить неоднозначные объекты, запустите глубокий поиск.";
        if(tab==emptyTab&&filtered.Count==0&&q.Length==0)
            Text("Empty").Text=result.Rules.Options.Fast?"В проверенных папках пустых нет. Для полного обхода выберите глубокий поиск.":"Пустых папок в проверенной области нет.";
        bool disabled=tab==systemTab&&!result.Rules.Options.IncludeSystem;
        Text("SystemHint").Visibility=tab==systemTab&&filtered.Count!=0?Visibility.Visible:Visibility.Collapsed;
        Text("SystemHint").Text="Установочные пакеты могут быть нужны для ремонта, обновления и удаления программ. Проверяйте каждый путь.";
        bool same=Rules.CI.Equals(Scope,result.Rules.Scope);
        Btn("EnableSystem").Visibility=disabled&&same?Visibility.Visible:Visibility.Collapsed;
        if(disabled)Text("Empty").Text=same?"Системные папки не проверялись. Включите их для повторного поиска на этом диске.":"Область изменилась. Включите системные файлы в параметрах и повторите поиск.";
        if(tab==systemTab&&!disabled&&filtered.Count==0&&q.Length==0)Text("Empty").Text="В выбранной области нет доступных системных кандидатов.\nДля проверки Windows выберите системный диск.";
        UpdatePathButton();
        UpdateFooter();
    }
    void UpdateFooter()
    {
        bool any=selection!=null && selection.Count>0;
        Get<StackPanel>("Actions").IsEnabled=any && !busy;
        int dirs=selection?.Directories??0;
        Text("Total").Text=!any?"Ничего не выбрано":dirs==selection.Count?"Выбрано папок  "+dirs.ToString("N0"):
            "Выбрано файлов  "+(selection.Count-dirs).ToString("N0")+(dirs>0?"   ·   Папок  "+dirs.ToString("N0"):"")+"   ·   "+Format.Size(selection.Logical);
        Text("Estimate").Text=!any?"К очистке  0 Б":dirs==selection.Count?"Требуют проверки. Файлов внутри нет.":
            "К очистке до "+Format.Size(selection.Allocated)+(selection.Manual>0?"   ·   требуют проверки  "+selection.Manual.ToString("N0"):"");
        Text("Estimate").SetResourceReference(TextBlock.ForegroundProperty,any && selection.Manual>0?"WarningInk":"Quiet");
    }
    static T Child<T>(DependencyObject p) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++)
        {var c=VisualTreeHelper.GetChild(p,i);var match=c as T ?? Child<T>(c);if(match!=null)return match;}
        return null;
    }
    ListBoxItem ResultRow(DependencyObject origin)
    {
        for(var p=origin;p!=null&&p!=rows;p=p is Visual?VisualTreeHelper.GetParent(p):LogicalTreeHelper.GetParent(p)){
            if(p is ListBoxItem row&&(row.DataContext is Item||row.DataContext is Group))return row;
        }
        return null;
    }
    void ResultMenu(ListBoxItem row,Point point)
    {
        var target=row.DataContext;
        var menu=new InlineMenu(Win);
        var body=new StackPanel();
        var add=new Button{Content="Добавить в исключения",Tag="AddExclusion",Style=(Style)Win.FindResource("Link"),
            Padding=new Thickness(14,0,14,0),Height=36};
        add.Click+=async (s,e)=>{
            menu.IsOpen=false;
            await AddExclusion(target);
        };
        body.Children.Add(add);
        menu.Child=InlineMenu.Frame(body);
        menu.OpenAt(row,point);
        add.Focus();
    }
    void RowClick(object sender,RoutedEventArgs e)
    {
        if(!(e.OriginalSource is ButtonBase b) || busy)return;
        if((string)b.Tag=="OpenFolder"){
            try{
                if(b.DataContext is Item file)UiTools.Reveal(Win,result.Rules,file.Path,!file.IsDirectory);
                else if(b.DataContext is Group group)FolderView.ShowGroup(Win,result,group);
            }catch(Exception ex){Error(ex);}
            return;
        }
        if(b.DataContext is Item item && (string)b.Tag=="PickFile")
        {
            if(item.CanSelect)item.Selected=!item.Selected;
            item.Owner?.NotifySelection();
            Refresh();return;
        }
        if(b.DataContext is Item details && (string)b.Tag=="Inspect"){InspectItem(details);return;}
        if(!(b.DataContext is Group g))return;
        switch(b.Tag as string)
        {
            case "Files": ToggleGroup(g);return;
            case "ToggleAll":
                if(!g.Expanded||g.IsDuplicate||!g.CanMark)return;
                goto case "Group";
            case "Group":
                if(g.IsDuplicate)
                {
                    g.NotifySelection();
                    if(!g.Expanded)ToggleGroup(g);
                    return;
                }
                bool on=g.Mark!=true;
                foreach(Item f in g.Files)f.Selected=on && f.Allowed;
                break;
            default:return;
        }
        g.NotifySelection();Refresh();
    }
    void ToggleGroup(Group group)
    {
        group.Expanded=!group.Expanded;
        UpdatePathButton();
        if(group.Expanded)
        {
            rows.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                if(!group.Expanded || !rows.IsVisible)return;
                var row=rows.ItemContainerGenerator.ContainerFromItem(group) as ListBoxItem;
                if(row!=null)row.BringIntoView(new Rect(0,0,row.ActualWidth,Math.Max(1,Math.Min(row.ActualHeight,rows.ActualHeight-10))));
            }));
        }
    }
    void ReturnToList(Outcome outcome)
    {
        End();
        result.ApplyOutcome(outcome);BindGroups();
        if(outcome.RemovedFolders.Contains(result.Rules.Scope))
            Text("Stats").Text="Папка поиска удалена. Для следующего поиска выберите другую папку.";
        if(tab==4 || !allRows.Any(g=>Match(g,tab)))tab=0;
        View("Results");
        Refresh();
    }
    async Task Preview()
    {
        if(busy || selection==null || selection.Count==0)return;
        Item[] items;
        try{items=selection.Confirm(allRows);}catch(Exception ex){Error(ex);return;}
        var confirmation=new Confirmation(Win,items,"Выбранные файлы",
            "Проверьте пути. Файлы будут удалены без корзины.",result.Rules);
        bool confirmed=await confirmation.Show();
        if(!confirmed||!Win.IsVisible)return;
        try{
            var active=LocalState.Exclusions();
            if(!active.SequenceEqual(result.Rules.Options.Excluded,Rules.CI))
                throw new IOException("Список исключений изменился. Для повторной проверки запустите поиск ещё раз.");
        }catch(Exception e){Error(e);return;}
        bool riskAccepted=confirmation.RiskAccepted;
        var rules=result.Rules;
        var folders=confirmation.Folders;
        int fileCount=items.Count(f=>!f.IsDirectory);
        var m=new Meter{Total=fileCount+(folders?.Count??0),Phase="Повторная проверка выбора"};
        var outcome=new Outcome();
        Begin(m,true);
        try
        {
            await Cleaning.Run(rules,items,confirmed,riskAccepted,m,stop.Token,outcome,confirmation.Recycle,folders);
        }
        catch(Exception e)
        {
            ReturnToList(outcome);
            Text("Stats").Text="Очистка прервана. Для обновления списка повторите поиск.";
            Error(e);return;
        }
        ReturnToList(outcome);
        int processedFiles=Math.Min(m.Done,fileCount);
        string summary=fileCount==0?"":(confirmation.Recycle?"В корзине  ":"Удалено файлов  ")+outcome.Deleted+"     ·     Пропущено  "+(processedFiles-outcome.Deleted)+"     ·     Не обработано  "+(fileCount-processedFiles);
        if(folders!=null)summary+=(fileCount==0?"":"\n")+"Удалено пустых папок  "+outcome.RemovedFolders.Count+" из "+folders.Count+"     ·     Не удалено  "+(folders.Count-outcome.RemovedFolders.Count);
        summary+="\nСвободно до  "+Format.Size(outcome.Before)+(outcome.Measured?"     ·     после  "+Format.Size(outcome.After)+"     ·     изменение  "+Format.Delta(outcome.After-outcome.Before):"     ·     повторный замер недоступен");
        summary+="\nНа свободное место также влияют другие программы.";
        Info.Show(Win,outcome.Stopped?"Очистка остановлена":"Результат очистки",summary,string.Join(Environment.NewLine,outcome.Lines));
    }
    void Error(Exception e)=>Info.Question(Win,"Не удалось завершить действие",e.GetBaseException().Message,null);
}
