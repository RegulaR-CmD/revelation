using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

internal sealed class AnalysisView
{
    internal sealed class Row
    {
        public string Title{get;set;}
        public string Caption{get;set;}
        public string Detail{get;set;}="";
        public string Value{get;set;}
        public string ActionTitle{get;set;}="Открыть";
        internal Action Click,Folder;
        public Visibility ActionButton=>Click==null?Visibility.Collapsed:Visibility.Visible;
        public Visibility FolderButton=>Folder==null?Visibility.Collapsed:Visibility.Visible;
        public bool Enabled=>Click!=null;
    }
    readonly Window host;
    readonly FrameworkElement win;
    readonly Sheet sheet;
    readonly Scan scan;
    readonly Coverage report;
    readonly ListBox rows;
    readonly Canvas map;
    readonly WrapPanel nav,commands;
    readonly string[] pages={"Карта","Приложения","Хранилища","Охват"};
    readonly List<Button> tabs=new List<Button>();
    string current;
    int page;
    List<Finding> mapData,managed;
    CancellationTokenSource stop;
    T Get<T>(string name) where T:class=>App.Find<T>(win,name);
    TextBlock T(string name)=>Get<TextBlock>(name);
    string scope=>scan.Rules.Scope;
    internal AnalysisView(Window owner,Scan result,string location=null)
    {
        scan=result;report=scan.Report;
        current=location!=null&&report.Sizes.ContainsKey(location)?location:scope;
        host=owner;sheet=new Sheet(owner,"Analysis");win=sheet.Root;
        rows=Get<ListBox>("DataRows");map=Get<Canvas>("Map");
        nav=Get<WrapPanel>("Navigation");commands=Get<WrapPanel>("Commands");
        T("Sum").Text=Format.Size(report.Sizes[scope]);
        T("ModeLabel").Text=(scan.Rules.Options.Fast?"Быстрый":"Глубокий")+"  ·  учтено при поиске";
        T("ScopeLabel").Text=report.At.ToLocalTime().ToString("dd.MM.yyyy  HH:mm")+"    ·    "+scope;
        T("ScopeLabel").ToolTip=scope;
        for(int i=0;i<pages.Length;i++){
            int index=i;
            var b=new Button{Content=pages[i],Name="Page"+i,Style=(Style)win.FindResource("Tab"),Margin=new Thickness(0,0,4,0)};
            tabs.Add(b);nav.Children.Add(b);b.Click+=(s,e)=>Try(()=>Switch(index));
        }
        rows.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{
            if(e.OriginalSource is Button b && b.DataContext is Row r){
                var action=(string)b.Tag=="Folder"?r.Folder:r.Click;
                if(action!=null)Try(action);
            }
        }));
        win.SizeChanged+=(s,e)=>map.Height=win.ActualHeight<640?116:191;
        map.SizeChanged+=(s,e)=>Paint();
        Get<Button>("Up").Click+=(s,e)=>{if(!Rules.CI.Equals(current,scope)){current=Parent(current);Switch(0);}};
        Get<Button>("Explorer").Click+=(s,e)=>Try(()=>OpenDirectory(current,info=>{
            using(var process=System.Diagnostics.Process.Start(info)){}
        }));
        sheet.Closed+=()=>stop?.Cancel();
        Switch(0);
    }
    internal void Show()=>sheet.Open();
    internal void OpenDirectory(string path,Action<System.Diagnostics.ProcessStartInfo> launch)
    {
        if(!report.Sizes.ContainsKey(path)||!Rules.Under(path,scope)||scan.Rules.Options.Excludes(path)||
           path.IndexOf('"')>=0||!Local(path))throw new IOException("Эта папка недоступна на карте.");
        using(var chain=new Chain(path)){
            string exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            launch(new System.Diagnostics.ProcessStartInfo(exe,path.Length==3?path:"\""+path+"\""){UseShellExecute=false});
        }
    }
    void Try(Action action){try{action();}catch(Exception e){Info.Question(host,"Действие недоступно",e.GetBaseException().Message,null);}}
    Button Command(string title,Action click)
    {
        var b=new Button{Content=title,Height=34,Margin=new Thickness(0,0,8,4),FontSize=13,Padding=new Thickness(12,0,12,0)};
        b.Click+=(s,e)=>Try(click);commands.Children.Add(b);return b;
    }
    void Fill(IEnumerable<Row> data,string empty="Подходящих объектов нет")
    {
        var list=data.ToList();
        rows.ItemsSource=list;
        T("Empty").Text=list.Count==0?empty:"";
        if(list.Count>0)rows.ScrollIntoView(list[0]);
    }
    void Switch(int index)
    {
        if(index!=0)origin=null;
        page=index;
        for(int i=0;i<tabs.Count;i++)UiTools.Highlight(tabs[i],i==index);
        commands.Children.Clear();
        map.Visibility=Get<DockPanel>("PathLine").Visibility=index==0?Visibility.Visible:Visibility.Collapsed;
        T("Status").Text=report.Changed?"Показаны данные до очистки. Для обновления карты запустите поиск ещё раз.":
            "Размеры на момент поиска. Исключения и недоступные области не учитываются.";
        if(page==0)Folders();
        if(page==1)Applications();
        if(page==2)Storage();
        if(page==3)Omissions();
    }
    void Visit(Finding item)
    {
        if(item.Path==null)return;
        if(Rules.CI.Equals(item.Path,current)){UiTools.Reveal(host,scan.Rules,current,false);return;}
        current=item.Path;Switch(0);
    }
    void Folders()
    {
        T("Help").Text="Площадь блока соответствует сумме длин файлов. Откройте блок, чтобы изучить вложенные папки."+
            (scan.Rules.Options.Fast?" Для полной карты доступных папок запустите глубокий поиск.":"");
        Get<Button>("Up").IsEnabled=!Rules.CI.Equals(current,scope);
        Get<Button>("Explorer").ToolTip="Открыть в Проводнике Windows\n"+current;
        T("Current").Text=Format.Size(report.Sizes[current]);T("Current").ToolTip=current;
        Trail();
        if(origin!=null)Command("← Папки приложения",()=>Locations(origin));
        var list=report.Children(current).OrderByDescending(f=>f.Bytes).ToList();
        mapData=list.Take(17).ToList();
        if(list.Count>17)mapData.Add(new Finding("Другие",null,"Остальные папки показаны в списке",list.Skip(17).Sum(f=>f.Bytes)));
        Paint();
        Fill(list.Select(f=>new Row{Title=f.Title,Caption=f.Why,Value=Format.Size(f.Bytes),
            ActionTitle=current==f.Path?"Папка":"Внутрь",Click=()=>Visit(f),
            Folder=current==f.Path?null:(Action)(()=>UiTools.Reveal(host,scan.Rules,f.Path,false))}),"В этой области нет учтённых файлов.");
    }
    void Paint()
    {
        map.Children.Clear();
        if(page!=0||mapData==null||mapData.Count==0||map.ActualWidth<5||map.ActualHeight<5)return;
        Tile(0,mapData.Count,new Rect(0,0,map.ActualWidth,map.ActualHeight));
    }
    static readonly string[] colors={"#087D63","#185554","#206B59","#3F6273","#285248","#3B7452","#47577D","#2B7077","#555D82"};
    void Tile(int start,int count,Rect box)
    {
        if(box.Width<4||box.Height<4)return;
        if(count>1){
            long total=0;for(int i=start;i<start+count;i++)total+=mapData[i].Bytes;
            long leftBytes=mapData[start].Bytes;int n=1;
            while(n<count-1&&leftBytes+mapData[start+n].Bytes/2<total/2){leftBytes+=mapData[start+n].Bytes;n++;}
            double fraction=(double)leftBytes/total;
            var a=box;var b=box;
            if(box.Width>box.Height){a.Width=box.Width*fraction;b.X=box.X+a.Width;b.Width=Math.Max(0,box.Width-a.Width);}
            else{a.Height=box.Height*fraction;b.Y=box.Y+a.Height;b.Height=Math.Max(0,box.Height-a.Height);}
            Tile(start,n,a);Tile(start+n,count-n,b);return;
        }
        var file=mapData[start];var c=(Color)ColorConverter.ConvertFromString(colors[start%colors.Length]);
        var tile=new Button{Width=box.Width-3,Height=box.Height-3,Background=new SolidColorBrush(c),BorderBrush=Brushes.Transparent,
            Padding=new Thickness(7,0,7,0),Foreground=Brushes.White,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            ToolTip=(file.Path??file.Why)+"\n"+Format.Size(file.Bytes)};
        if(box.Width>49&&box.Height>23){
            var labels=new StackPanel();
            labels.Children.Add(new TextBlock{Text=file.Title,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=13});
            if(box.Height>48)labels.Children.Add(new TextBlock{Text=Format.Size(file.Bytes),TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,3,0,0),FontSize=12});
            tile.Content=labels;
        }
        if(file.Path==null)tile.Click+=(s,e)=>rows.ScrollIntoView(rows.Items[17]);
        else tile.Click+=(s,e)=>Try(()=>Visit(file));
        Canvas.SetLeft(tile,box.Left);Canvas.SetTop(tile,box.Top);map.Children.Add(tile);
    }
    void Trail()=>UiTools.Trail(win,current,report.Sizes.ContainsKey,path=>Try(()=>{current=path;Switch(0);}));
    sealed class AppUsage
    {
        internal readonly string Name;
        internal readonly Dictionary<string,Place> Places=new Dictionary<string,Place>(Rules.CI);
        internal readonly HashSet<string> Parts=new HashSet<string>(Rules.CI);
        internal int Count,Manual;
        internal long Size;
        internal AppUsage(string name){Name=name;}
        internal void Add(Item f)
        {
            string path=Parent(f.Path);
            if(!Places.TryGetValue(path,out var folder))Places[path]=folder=new Place{Path=path};
            folder.Size+=f.Stamp.Length;folder.Count++;
            Size+=f.Stamp.Length;Count++;if(f.Manual)Manual++;
            Parts.Add(f.Rule.Title);
        }
    }
    sealed class Place
    {
        internal long Size;
        internal int Count;
        internal string Path;
    }
    AppUsage[] usage;
    AppUsage origin;
    int appRevision;
    AppUsage[] Summarize()
    {
        var apps=new Dictionary<string,AppUsage>(Rules.CI);
        foreach(var group in scan.Groups){
            foreach(var f in group.Files){
                string key=f.Rule.Kind==Kind.Cache||f.Rule.IsBuild?f.Rule.Title.Split('·')[0].Trim():
                    f.Rule.Kind==Kind.Duplicate?"Дубли":scan.Rules.AppFolder(f.Path)??f.Rule.Title;
                if(!apps.TryGetValue(key,out var entry))apps[key]=entry=new AppUsage(key);
                entry.Add(f);
            }
        }
        return apps.Values.OrderByDescending(g=>g.Size).ThenBy(g=>g.Name,Rules.CI).ToArray();
    }
    async void Applications()
    {
        T("Help").Text="Откройте список папок, чтобы увидеть все расположения найденных файлов. Дубли включают все копии.";
        T("Status").Text="Здесь учтены найденные файлы в области поиска. Полный размер установленных программ может быть больше.";
        int request=++appRevision;
        if(usage==null){
            Fill(Array.Empty<Row>(),"Подсчёт размеров…");
            try{usage=await Task.Run(Summarize);}
            catch(Exception e){if(page==1&&sheet.IsOpen)Fill(Array.Empty<Row>(),e.Message);return;}
        }
        if(page!=1||request!=appRevision||!sheet.IsOpen)return;
        Fill(usage.Select(g=>new Row{Title=g.Name,Value=Format.Size(g.Size),Caption="Папок  "+g.Places.Count.ToString("N0")+
            "    ·    Файлов  "+g.Count.ToString("N0")+"    ·    Требуют проверки  "+g.Manual.ToString("N0"),
            Detail=string.Join("   /   ",g.Parts.Take(5)),ActionTitle="Папки  ›",Click=()=>Locations(g)}));
    }
    void Locations(AppUsage app)
    {
        origin=null;page=1;
        for(int i=0;i<tabs.Count;i++)UiTools.Highlight(tabs[i],i==1);
        map.Visibility=Get<DockPanel>("PathLine").Visibility=Visibility.Collapsed;
        commands.Children.Clear();Command("← Все приложения",()=>Switch(1));
        T("Help").Text=app.Name+"    ·    Папок  "+app.Places.Count.ToString("N0")+"    ·    "+Format.Size(app.Size);
        T("Status").Text="Объём в каждой строке относится только к найденным файлам этой папки. Карта включает вложенные папки.";
        Fill(app.Places.Values.OrderByDescending(p=>p.Size).ThenBy(p=>p.Path,Rules.CI).Select(p=>new Row{
            Title=Leaf(p.Path).Length==0?p.Path:Leaf(p.Path),Caption="Файлов  "+p.Count.ToString("N0"),
            Detail=p.Path,Value=Format.Size(p.Size),ActionTitle="На карте",
            Click=report.Sizes.ContainsKey(p.Path)?(Action)(()=>{origin=app;current=p.Path;Switch(0);}):null,
            Folder=()=>UiTools.Reveal(host,scan.Rules,p.Path,false)
        }));
    }
    Row Note(Finding f)
    {
        bool folder=report.Sizes.ContainsKey(f.Path);
        return new Row{Title=f.Title,Caption=f.Path,Detail=f.Why,Value=f.Bytes>0?Format.Size(f.Bytes):"",
            Folder=folder?(Action)(()=>UiTools.Reveal(host,scan.Rules,f.Path,false)):null,
            ActionTitle=folder?"На карте":"Папка",Click=()=>{
                if(folder){current=f.Path;Switch(0);}
                else UiTools.Reveal(host,scan.Rules,f.Path,f.Title=="Виртуальный диск"||f.Path.EndsWith(".vhdx",StringComparison.OrdinalIgnoreCase));
            }};
    }
    void Storage()
    {
        T("Help").Text="Читаются размеры дисков Docker и WSL, каталог пакетов NuGet и ссылки из project.assets.json. Для управления хранилищем используйте приложение-владелец.";
        Command(stop!=null?"Остановить":"Проверить хранилища",()=>{if(stop!=null)stop.Cancel();else InspectStorage();});
        Command("О памяти Windows",()=>UiTools.WindowsSettings(host,true));
        Command("Как проверить установку",()=>UiTools.WindowsSettings(host,false));
        var data=managed??report.Notes.Where(f=>f.Title=="Виртуальный диск"||f.Title=="Управляемое хранилище").ToList();
        Fill(data.OrderByDescending(f=>f.Bytes).Select(Note),stop!=null?"Чтение метаданных…":"Нажмите «Проверить хранилища» для локальной оценки. В анализе доступен только просмотр.");
    }
    async void InspectStorage()
    {
        stop=new CancellationTokenSource();
        var token=stop.Token;Switch(2);
        try{managed=await Task.Run(()=>new StorageInspector(scan,token).Read());}
        catch(OperationCanceledException){}
        catch(Exception ex){if(sheet.IsOpen)_=Info.Question(host,"Проверка прервана",ex.Message,null);}
        finally{stop.Dispose();stop=null;if(sheet.IsOpen&&page==2)Switch(2);}
    }
    void Omissions()
    {
        T("Help").Text=report.Metrics;
        T("Status").Text="Для каждого типа пропуска показано до 100 примеров. В глубоком режиме отдельно показаны папки от 10 МиБ без совпадений.";
        var info=new Row{Title="Объём вне списка кандидатов",Value=Format.Size(Math.Max(0,report.Unclassified)),
            Caption="Учтено на карте при поиске. Эти данные могут быть нужны.",ActionTitle=""};
        var totals=report.Counts.Select(k=>new Row{Title=k.Key,Caption="Всего пропусков",Value=k.Value.ToString("N0"),ActionTitle=""});
        var other=report.UnmatchedFolders.OrderByDescending(f=>f.Bytes).Select(Note);
        Fill(new[]{info}.Concat(totals).Concat(other).Concat(report.Omissions.Select(f=>new Row{Title=f.Title,Caption=f.Path,ActionTitle=""})));
    }
}
