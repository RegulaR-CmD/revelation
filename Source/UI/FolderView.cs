using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

// Выбор и просмотр только для чтения, без запуска файлов и перехода по ссылкам.
internal sealed class FolderView
{
    internal sealed class Entry
    {
        internal readonly bool Directory;
        internal readonly string Path;
        public string Name {get;}
        public string Size {get;}
        public string Icon=>Directory?"\uE8B7":"\uE8A5";
        public Visibility FolderVisibility=>Directory?Visibility.Visible:Visibility.Collapsed;
        public Visibility FileVisibility=>Directory?Visibility.Collapsed:Visibility.Visible;
        internal Entry(string p,Native.Record r){
            Directory=r.IsFolder;Path=p;Name=r.Name;Size=Directory?"":Format.Size(r.Length);
        }
        internal Entry(string path,int count,bool directory){
            Directory=true;Path=Name=path;Size=directory?"Пустая папка":"Файлов  "+count.ToString("N0");
        }
    }
    readonly Sheet page;
    readonly TextBox address;
    readonly ListBox contents;
    readonly Button apply,up;
    readonly Rules scope;
    readonly ScanOptions browsing;
    readonly string target;
    readonly string exclusionScope;
    string current;
    bool picking=>scope==null;
    CancellationTokenSource pending;
    T Get<T>(string id) where T:class=>App.Find<T>(page.Root,id);
    internal FolderView(Window host,string title,Rules rules=null,string highlight=null,ScanOptions pickerOptions=null,string exclusionScope=null)
    {
        this.exclusionScope=exclusionScope;
        scope=rules;target=highlight;browsing=(rules?.Options??pickerOptions??new ScanOptions()).Copy();
        page=new Sheet(host,"Folder",830);
        Get<TextBlock>("Title").Text=title;
        address=Get<TextBox>("Address");contents=Get<ListBox>("Contents");apply=Get<Button>("Select");up=Get<Button>("Up");
        page.Closed+=()=>pending?.Cancel();
        apply.Click+=(s,e)=>{if(current!=null&&pending==null&&address.Text==current)page.Close(true);};
        up.Click+=(s,e)=>{if(current!=null)Visit(Parent(current));};
        address.TextChanged+=(s,e)=>apply.IsEnabled=pending==null&&current!=null&&address.Text==current;
        address.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Visit(address.Text);}};
        Get<Button>("Go").Click+=(s,e)=>Visit(address.Text);
        contents.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{
            if(e.OriginalSource is Button b&&b.DataContext is Entry f&&f.Directory)Visit(f.Path);
        }));
        if(exclusionScope!=null){
            apply.Content="Добавить";
            Get<WrapPanel>("Drives").Visibility=Visibility.Collapsed;
            Get<Border>("AddressCard").Visibility=Get<Button>("Go").Visibility=Visibility.Collapsed;
            Get<ScrollViewer>("TrailScroll").Visibility=Visibility.Visible;
        }else if(picking){
            AddPlace("Мой профиль",Rules.Home);
            foreach(var d in DriveInfo.GetDrives()){
                try{if(d.DriveType==DriveType.Fixed&&d.IsReady&&d.DriveFormat=="NTFS")AddPlace(d.Name,d.Name);}
                catch(Exception e)when(Format.Expected(e)){}
            }
        }else{
            apply.Visibility=Visibility.Collapsed;Get<Button>("Cancel").Content="Готово";
            Get<WrapPanel>("Drives").Visibility=Visibility.Collapsed;
        }
    }
    void AddPlace(string label,string dir){
        var b=new Button{Content=label,Style=(Style)page.Root.FindResource("Link"),Height=30};
        b.Click+=(s,e)=>Visit(dir);Get<WrapPanel>("Drives").Children.Add(b);
    }
    internal async Task<string> Show(string start){
        var task=page.Open();Visit(start);
        return await task?current:null;
    }
    static List<Entry> Locations(Scan scan,Group group)
    {
        string Location(Item f){
            if(f.IsDirectory)return f.Path;
            string root=f.DisplayRule.Root;
            return !string.IsNullOrEmpty(root)&&scan.Report.Sizes.ContainsKey(root)&&Rules.Under(root,scan.Rules.Scope)
                ?root:Parent(f.Path);
        }
        return group.Files.GroupBy(Location,Rules.CI).Select(g=>new Entry(g.Key,g.Count(),group.IsDirectory))
            .OrderBy(x=>x.Path,Rules.CI).ToList();
    }
    internal static async Task<string> PickExclusion(Window host,Scan scan,object origin)
    {
        string start;
        if(origin is Item item)start=item.IsDirectory?item.Path:Parent(item.Path);
        else{
            var group=(Group)origin;
            var places=Locations(scan,group);
            start=places.Count==1?places[0].Path:await ListLocations(host,scan,group,places,true);
            if(start==null)return null;
        }
        return await new FolderView(host,"Добавить в исключения",pickerOptions:scan.Rules.Options,
            exclusionScope:scan.Rules.Scope).Show(start);
    }
    internal static void ShowGroup(Window host,Scan scan,Group group)
    {
        var places=Locations(scan,group);
        if(places.Count==1){
            if(group.Files.Count==1)UiTools.Reveal(host,scan.Rules,group.Files[0].Path,!group.IsDirectory);
            else UiTools.Reveal(host,scan.Rules,places[0].Path,false);
            return;
        }
        _=ListLocations(host,scan,group,places,false);
    }
    static async Task<string> ListLocations(Window host,Scan scan,Group group,List<Entry> places,bool choosing)
    {
        string picked=null;
        var sheet=new Sheet(host,"Folder",830);
        T Field<T>(string id) where T:class=>App.Find<T>(sheet.Root,id);
        Field<TextBlock>("Title").Text=choosing?"Выберите расположение · "+group.Title:group.Title;
        Field<Button>("Select").Visibility=Field<Button>("Go").Visibility=Field<Button>("Up").Visibility=Visibility.Collapsed;
        Field<Button>("Cancel").Content=choosing?"Отмена":"Готово";
        var list=Field<ListBox>("Contents");
        var search=Field<TextBox>("Address");
        search.ToolTip="Поиск по пути";
        System.Windows.Automation.AutomationProperties.SetName(search,"Поиск по пути");
        Field<TextBlock>("Status").Text="Папок  "+places.Count.ToString("N0")+"   ·   Выберите расположение или введите часть пути";
        list.ItemsSource=places;
        search.TextChanged+=(s,e)=>{
            var q=search.Text.Trim();
            list.ItemsSource=q.Length==0?places:places.Where(p=>Group.Has(p.Path,q)).ToList();
            Field<TextBlock>("Empty").Text=list.Items.Count==0?"Папки не найдены":"";
        };
        list.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{
            if(e.OriginalSource is Button b&&b.DataContext is Entry location){
                if(choosing){picked=location.Path;sheet.Close(true);}
                else UiTools.Reveal(host,scan.Rules,location.Path,false);
            }
        }));
        var task=sheet.Open();search.Focus();
        return await task?picked:null;
    }
    List<Entry> Read(string path,CancellationToken cancel)
    {
        if(!Local(path)||(!picking&&!Rules.Under(path,scope.Scope))||exclusionScope!=null&&!Rules.Under(path,exclusionScope))
            throw new IOException("Путь за пределами выбранной области.");
        var rules=new Rules(path,browsing);
        var area=rules.MachineContext(path);
        var result=new List<Entry>();
        using(var chain=new Chain(path)){
            foreach(var entry in Records(path)){
                cancel.ThrowIfCancellationRequested();
                if(!ValidPart(entry.Name)||BadFolder(entry.Flags))continue;
                if(!entry.IsFolder&&area!=null&&rules.Classify(path,entry.Name,entry.Time,area)==null)continue;
                string child=Join(path,entry.Name);
                if(entry.IsFolder?!rules.CanEnter(child,entry.Name):picking||Omit(entry.Flags))continue;
                result.Add(new Entry(child,entry));
            }
        }
        cancel.ThrowIfCancellationRequested();
        return result.OrderByDescending(x=>x.Directory).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    async void Visit(string input)
    {
        pending?.Cancel();var req=pending=new CancellationTokenSource();
        var empty=Get<TextBlock>("Empty");var status=Get<TextBlock>("Status");
        string path=input.Trim().Trim('"').Replace('/','\\');
        if(path.Length>3){path=path.TrimEnd('\\');if(path.Length==2)path+="\\";}
        address.Text=path;address.ToolTip=path;
        if(exclusionScope!=null){
            UiTools.Trail(page.Root,path,p=>Rules.Under(p,exclusionScope),Visit);
            apply.ToolTip=path;
        }
        address.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>{
            if(address.Text==path){address.CaretIndex=path.Length;address.ScrollToHorizontalOffset(address.ExtentWidth);}
        }));
        up.IsEnabled=apply.IsEnabled=false;contents.ItemsSource=null;
        empty.Text="Открываем папку…";status.Text="";
        try{
            var data=await Task.Run(()=>Read(path,req.Token));
            if(!page.IsOpen||req.IsCancellationRequested)return;
            current=path;contents.ItemsSource=data;
            empty.Text=data.Count==0?(picking?"Нет доступных подпапок":"Нет доступных элементов"):"";
            var found=target==null?null:data.FirstOrDefault(x=>Rules.CI.Equals(x.Path,target));
            if(found!=null){contents.SelectedItem=found;contents.ScrollIntoView(found);}
            else if(data.Count!=0)contents.ScrollIntoView(data[0]);
            status.Text=(picking?"Подпапок  ":"Объектов  ")+data.Count.ToString("N0")+
                (picking?"   ·   Выбирается текущая папка":"   ·   Только просмотр");
            if(exclusionScope!=null){
                status.Text="Из поиска будут исключены эта папка и всё её содержимое.";
                empty.Text=data.Count==0?"Нет доступных подпапок":"";
            }
        }catch(OperationCanceledException){}
        catch(Exception ex){
            if(req==pending&&page.IsOpen){empty.Text=ex.GetBaseException().Message;status.Text="Проверьте путь и права доступа.";current=null;}
        }finally{
            if(req==pending){
                pending=null;
                apply.IsEnabled=current!=null&&current==address.Text;
                up.IsEnabled=current!=null&&current.Length>3&&!Rules.CI.Equals(current,exclusionScope)&&(picking||!Rules.CI.Equals(current,scope.Scope));
            }
            req.Dispose();
        }
    }
}
