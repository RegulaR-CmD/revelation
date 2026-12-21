using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
#if PACKAGED
using static Revelation.Native;
#else
using static Native;
#endif

#if PACKAGED
namespace Revelation;
#endif

internal static class Format
{
    internal static string Size(long bytes)
    {
        string[] u={"Б","КиБ","МиБ","ГиБ","ТиБ","ПиБ"};
        int i=0; double n=bytes;
        while(n>=1024 && i<u.Length-1){ n/=1024; i++; }
        return n.ToString(i==0?"N0":n>=100?"0.#":"0.##")+" "+u[i];
    }
    internal static string Delta(long b) => (b>0?"+":b<0?"−":"")+Size(Math.Abs(b));
    internal static long Free(string scope) => new DriveInfo(scope.Substring(0,3)).TotalFreeSpace;
    internal static bool Expected(Exception e) => e is Win32Exception || e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException;
}
internal sealed class Item : INotifyPropertyChanged
{
    public string Path {get;}
    internal readonly Snapshot Stamp;
    internal readonly DirectoryStamp Directory;
    public bool IsDirectory=>Directory!=null;
    internal Rule Rule;
    // Установщик или фрагмент загрузки может находиться внутри кэша.
    internal Rule DirectoryRule;
    internal Rule AppDirectory=>Rule!=null&&(Rule.Kind==Kind.Cache||Rule.IsBuild)?Rule:DirectoryRule;
    internal Group Owner;
    // Сохраняем исходное правило для повторной проверки кэша или сборки.
    internal Rule Review;
    internal Rule DisplayRule=>Review??Rule;
    public bool IsAmbiguous=>DisplayRule!=null&&DisplayRule.Kind==Kind.Ambiguous;
    string normalized;
    internal bool PathMatches(string upper)
    {
        if(normalized==null)normalized=Path.ToUpperInvariant();
        return normalized.IndexOf(upper,StringComparison.Ordinal)>=0;
    }
    bool selected;
    public bool Selected
    {
        get=>selected;
        set
        {
            if(selected==value)return;
            selected=value;
            Owner?.Changed(this,value?1:-1);
            PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Selected)));
            if(Copies!=null)
                foreach(var f in Copies) f.PropertyChanged?.Invoke(f,new PropertyChangedEventArgs(nameof(CanSelect)));
        }
    }
    public bool CanSelect => Allowed && (Selected || Copies==null || Copies.Count(f=>!f.Selected)>1);
    string name;
    public string Name => name??(name=Leaf(Path));
    public event PropertyChangedEventHandler PropertyChanged;
    internal Item[] Copies;
    internal static bool Protected(string name) => Rules.ProtectedName(name);
    public bool IsSystem=>Rule!=null&&Rule.IsSystem;
    public bool Allowed => IsDirectory?Rule.Kind==Kind.EmptyDirectory:Rule!=null&&Rule.Kind!=Kind.EmptyDirectory&&!Rule.ViewOnly&&(Stamp.Flags&1)==0 && Stamp.Links==1 &&
        (Rule.Kind==Kind.Ambiguous||!Protected(Leaf(Path)));
    public bool Manual => DisplayRule.Manual;
    public string Size => IsDirectory?"Пусто":Format.Size(Stamp.Length);
    public string When => DateTime.FromFileTimeUtc(Stamp.Written).ToLocalTime().ToString("dd.MM.yyyy  HH:mm");
    public string Note => IsAmbiguous?"Неоднозначные · "+DisplayRule.Title:IsSystem?"Системное · "+Rule.Title:!Allowed ? "Защищён" : Detail.Length==0?Rule.Title:Rule.Title+" · "+Detail;
    public string Hint => DisplayRule.Reason;
    internal string Context;
    public string Explanation => Rule.Explain(this)+(Context==null?"":"\n\n"+Context)+
        (Review==null?"":"\n\n"+Review.Title+"\n"+Review.Reason);
    public string Detail {get;internal set;}="";
    internal Item(string p, Snapshot s, Rule r){ Path=p; Stamp=s; Rule=r; }
    internal Item(DirectoryStamp dir)
    {
        Directory=dir;Path=dir.Path;
        Stamp=new Snapshot{Index=dir.Index,Volume=dir.Volume,Created=dir.Created,Written=dir.Written,Changed=dir.Changed,Flags=dir.Flags};
        Rule=new Rule(Path,Leaf(Path),"Пустая папка может понадобиться приложению. Проверьте путь перед удалением.","\uE8B7",false,Kind.EmptyDirectory);
    }
}
internal sealed class Group : INotifyPropertyChanged
{
    internal List<Item> Files {get;private set;}
    internal readonly long Bytes;
    readonly int selectable;
    bool expanded;
    string filter="";
    List<Item> filtered;
    HashSet<Item> visible;
    internal SelectionManager Picks;
    internal int Chosen,FilteredCount;
    internal int Shown=>visible==null?Chosen:FilteredCount;
    internal bool IsShown(Item file)=>visible==null||visible.Contains(file);
    internal void Changed(Item f,int delta)
    {
        Chosen+=delta;
        if(Chosen==selectable||Chosen-delta==selectable)Notify(nameof(ToggleLabel));
        if(visible!=null&&visible.Contains(f))FilteredCount+=delta;
        Picks?.Update(f,delta);
    }
    internal event Action FilterChanged;
    int revision;
    internal bool Filtering {get;private set;}
    async void FilterBy(string text)
    {
        int id=++revision;
        List<Item> matches=null;
        if(text.Length>0){
            var source=Files;
            string upper=text.ToUpperInvariant();
            if(source.Count>3000){
                Filtering=true;
                filtered=new List<Item>();visible=new HashSet<Item>();FilteredCount=0;
                UpdateFilter();
                await System.Threading.Tasks.Task.Delay(130);
                if(id!=revision)return;
                matches=await System.Threading.Tasks.Task.Run(()=>source.Where(f=>f.PathMatches(upper)).ToList());
                if(id!=revision)return;
            }else matches=source.Where(f=>f.PathMatches(upper)).ToList();
        }
        Filtering=false;
        filtered=matches;visible=matches==null?null:new HashSet<Item>(matches);
        FilteredCount=filtered==null?0:filtered.Count(f=>f.Selected);
        UpdateFilter();
    }
    void UpdateFilter()
    {
        InvalidateOrder();
        Notify(nameof(Filter));Notify(nameof(ChildHeight));Notify(nameof(VisibleFiles));Notify(nameof(VisibleCount));FilterChanged?.Invoke();
    }
    public bool Expanded
    {
        get=>expanded;
        set
        {
            if(expanded==value)return;
            expanded=value;
            if(!value){deferred=false;if(Sorting)InvalidateOrder();}
            Notify(nameof(Expanded));Notify(nameof(Arrow));Notify(nameof(VisibleFiles));

        }
    }
    public string Arrow => Expanded?"\uE70D":"\uE76C";
    public string Filter
    {
        get=>filter;
        set
        {
            value=value??"";
            if(filter==value)return;
            filter=value;
            var text=filter.Trim();
            FilterBy(text);
        }
    }
    public List<Item> VisibleFiles=>expanded&&!deferred?OrderedFiles():null;
    // При массовом раскрытии сначала измеряем группы. После этого WPF запросит только видимые строки.
    bool deferred;
    internal bool Deferred=>deferred;
    internal void ExpandDeferred()
    {
        if(expanded)return;
        deferred=true;Expanded=true;
    }
    internal void ShowRows()
    {
        if(!deferred)return;
        deferred=false;
        if(expanded)Notify(nameof(VisibleFiles));

    }
    public double ChildHeight=>Math.Min(4,VisibleMembers.Count)*60;
    public string VisibleCount=>Filtering?"Поиск…":Sorting?"Сортировка…":filtered==null?Count:"Найдено  "+filtered.Count.ToString("N0");
    public string Title {get;}
    public string Root {get;}
    public string Tooltip {get;}
    public string Reason {get;}
    public string Icon {get;}
    public bool IsDuplicate {get;}
    public bool IsSystem {get;}
    public bool IsAmbiguous{get;}
    public bool IsDirectory=>Files[0].IsDirectory;
    public bool CanMark=>selectable>0;
    public string ToggleLabel=>Mark==true?"Убрать всё":"Выбрать всё";
    public bool Manual=>ManualCount>0;
    public int ManualCount {get;}
    public string Size => IsDirectory?"Пусто":Format.Size(Bytes);
    public string Count => (IsDirectory?"Папок  ":"Файлов  ")+Files.Count.ToString("N0");
    public string Label {get;}
    public bool? Mark {get {int c=Chosen; return c==0?false:c==selectable?true:(bool?)null;}}
    public event PropertyChangedEventHandler PropertyChanged;
    void Notify(string property)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(property));
    internal void NotifySelection()=>Notify(nameof(Mark));
    internal Group(IEnumerable<Item> items)
    {
        Files=items.OrderByDescending(f=>f.Stamp.Length).ToList();
        foreach(var f in Files){f.Owner=this;if(f.Selected)Chosen++;}
        var first=Files[0].DisplayRule;
        IsAmbiguous=Files[0].IsAmbiguous;
        Title=first.Title;
        Icon=first.Icon;
        IsDuplicate=first.Kind==Kind.Duplicate;
        IsSystem=first.IsSystem;
        ManualCount=Files.Count(f=>f.Manual);
        selectable=Files.Count(f=>f.Allowed);
        Label=IsDirectory?"Пустая папка":IsSystem?"Системное":IsAmbiguous?"Неоднозначные":!CanMark?"Защищено":IsDuplicate?"Дубли":Manual?"Проверить":first.Kind==Kind.Cache?"Кэш":"Временные";
        Bytes=Files.Sum(f=>f.Stamp.Length);
        bool mixed=Manual && Files.Any(f=>!f.Manual);
        foreach(var f in Files)
            f.Detail=!f.Allowed?"Защищён":mixed && f.Manual?"Проверить":"";
        Reason=first.Reason;
        if(IsDuplicate)
        {
            // Одинаковый заголовок может относиться к разному содержимому.
            var sets=Files.GroupBy(f=>f.Rule.Digest).ToList();
            if(sets.Count>1)
            {
                Files=sets.SelectMany(set=>set).ToList();
                long extra=Bytes-sets.Sum(set=>set.First().Stamp.Length);
                Reason="Наборов с разным содержимым — "+sets.Count+". Лишние копии занимают "+Format.Size(extra)+
                    ". Оставьте хотя бы одну копию в каждом наборе.";
                for(int i=0;i<sets.Count;i++)
                    foreach(var f in sets[i])
                        f.Detail="Набор "+(i+1)+(f.Allowed?"":" · Защищён");
            }
        }
        var roots=Files.Select(f=>IsDuplicate?f.Path:f.DisplayRule.Root).Distinct(Rules.CI).ToList();
        Root=roots.Count>1 ? "Путей: "+roots.Count.ToString("N0")+"   ·   "+roots[0] : roots[0];
        Tooltip=string.Join("\n",roots.Take(8))+(roots.Count>8?"\n… откройте полный список стрелкой":"");
    }
    // Сортируется только представление раскрытой группы. Исходный набор и выбор сохраняются.
    int order;
    List<Item> sorted;
    CancellationTokenSource sortJob;
    internal bool Sorting=>sortJob!=null;
    void InvalidateOrder()
    {
        sortJob?.Cancel();sortJob=null;sorted=null;
    }
    internal void Sort(int next)
    {
        if(order==next)return;
        order=next;InvalidateOrder();
        if(expanded){Notify(nameof(VisibleFiles));Notify(nameof(VisibleCount));}

    }
    static List<Item> Arrange(List<Item> input,int mode,bool sets,CancellationToken cancel)
    {
        var names=StringComparer.CurrentCultureIgnoreCase;
        Func<IEnumerable<Item>,IOrderedEnumerable<Item>> arrange=items=>{
            switch(mode){
                case 1:return items.OrderBy(f=>f.Name,names).ThenBy(f=>f.Path,Rules.CI);
                case 4:return items.OrderByDescending(f=>f.Name,names).ThenBy(f=>f.Path,Rules.CI);
                case 2:return items.OrderByDescending(f=>f.Manual).ThenByDescending(f=>f.Stamp.Length);
                case 5:return items.OrderBy(f=>f.Manual).ThenByDescending(f=>f.Stamp.Length);
                case 3:return items.OrderBy(f=>f.Stamp.Length);
                default:return items.OrderByDescending(f=>f.Stamp.Length);
            }
        };
        cancel.ThrowIfCancellationRequested();
        // Наборы одинакового содержимого не перемешиваются.
        if(sets){
            var parts=input.GroupBy(f=>f.Rule.Digest).Select(g=>arrange(g).ToList()).ToList();
            var index=parts.ToDictionary(g=>g[0],g=>g);
            return arrange(parts.Select(g=>g[0])).SelectMany(f=>index[f]).ToList();
        }
        return arrange(input).ToList();
    }
    List<Item> OrderedFiles()
    {
        var input=filtered??Files;
        if(order==0||input.Count<2)return input;
        if(sorted!=null)return sorted;
        if(input.Count<=512)return sorted=Arrange(input,order,IsDuplicate,CancellationToken.None);
        if(sortJob==null)SortLater(input,order);
        return null;
    }
    async void SortLater(List<Item> input,int mode)
    {
        var job=sortJob=new CancellationTokenSource();
        try{
            await System.Threading.Tasks.Task.Yield();
            if(job.IsCancellationRequested)return;
            Notify(nameof(VisibleCount));
            var ready=await System.Threading.Tasks.Task.Run(()=>Arrange(input,mode,IsDuplicate,job.Token),job.Token);
            if(sortJob!=job||job.IsCancellationRequested)return;
            sorted=ready;sortJob=null;
            Notify(nameof(VisibleFiles));Notify(nameof(VisibleCount));
        }catch(OperationCanceledException){}
        finally{job.Dispose();}
    }
    internal List<Item> VisibleMembers=>filtered??Files;
    internal bool Matches(string q,CancellationToken cancel=default(CancellationToken))
    {
        if(string.IsNullOrEmpty(q)||Has(Title,q)||Has(Reason,q)||Has(Label,q))return true;
        string upper=q.ToUpperInvariant();int n=0;
        foreach(var f in Files){
            if((n++&255)==0)cancel.ThrowIfCancellationRequested();
            if(f.PathMatches(upper))return true;
        }
        return false;
    }
    internal static bool Has(string text,string q) => text.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0;
}
