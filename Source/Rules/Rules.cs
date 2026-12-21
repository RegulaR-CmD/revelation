using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
#if PACKAGED
using static Revelation.Native;
#else
using static Native;
#endif

#if PACKAGED
namespace Revelation;
#endif

internal enum Kind { Cache, Review, Duplicate, Build, Temporary, Journal, Rotated, Installer, Fragment, Dump, SystemFile, Ambiguous, EmptyDirectory }
internal sealed class Rule
{
    internal readonly Kind Kind;
    internal readonly string Root, Title, Reason, Icon, Digest;
    internal readonly bool Standard;
    internal readonly MachineArea Area;
    internal bool IsSystem=>Kind==Kind.SystemFile;
    internal bool ViewOnly=>IsSystem&&(Area==MachineArea.Update||Area==MachineArea.Route||Area==MachineArea.None);
    internal bool Manual => IsSystem||!Standard;
    internal bool IsBuild => Kind==Kind.Build;
    internal Rule(string root,string title,string reason,string icon,bool standard=false,Kind kind=Kind.Review,string digest=null,MachineArea area=MachineArea.None)
    { Root=root; Title=title; Reason=reason; Icon=icon; Standard=standard; Kind=kind;Digest=digest;Area=area; }
    internal string Explain(Item item)
    {
        string evidence;
        switch(Kind){
            case Kind.EmptyDirectory:return "При обходе папки не найдено ни файлов, ни подпапок.\n\n"+Reason+
                "\n\nПеред удалением программа проверит папку ещё раз. Если она изменилась или перестала быть пустой, она останется на месте.";
            case Kind.SystemFile: evidence="Системное расположение «"+Title+"». Расширение "+Rules.Ext(item.Name)+".\n"+Root;break;
            case Kind.Ambiguous: evidence=Title+". Расположение при поиске\n"+Root;break;
            case Kind.Cache: evidence="Распознан каталог кэша «"+Title+"».\n"+Root;break;
            case Kind.Build: evidence="Обнаружена структура проекта «"+Title+"».\n"+Root;break;
            case Kind.Duplicate: evidence="Совпали размер, первые 64 КиБ и SHA-256 всего файла.\n"+Digest;break;
            case Kind.Journal:
            case Kind.Rotated: evidence="Формат журнала в "+Root+". Последняя запись "+item.When+
                " ("+(int)(DateTime.UtcNow-DateTime.FromFileTimeUtc(item.Stamp.Written)).TotalDays+" дн. назад). Порог 30 суток.";break;
            case Kind.Installer: evidence="Формат пакета или имя установщика в папке загрузки, кэша или обновлений.\n"+Root;break;
            case Kind.Fragment: evidence="Суффикс незавершённой загрузки "+Rules.Ext(item.Name)+". Активность загрузки неизвестна.";break;
            case Kind.Dump: evidence="Формат дампа "+Rules.Ext(item.Name)+".\n"+Root;break;
            default: evidence="Расширение "+Rules.Ext(item.Name)+" и расположение в "+Root;break;
        }
        return evidence+"\n\n"+Reason+"\n"+(!item.Allowed?"Защищён от удаления.":item.Manual?"Нужна ручная проверка.":"Требуется выбор и подтверждение.")+
            "\nДлина "+item.Size+"  ·  На диске "+Format.Size(item.Stamp.Allocated);
    }
}
internal sealed partial class Rules
{
    internal static readonly StringComparer CI=StringComparer.OrdinalIgnoreCase;
    internal static bool Under(string path,string parent) => CI.Equals(path,parent) || path.StartsWith(Join(parent,""),StringComparison.OrdinalIgnoreCase);
    static readonly HashSet<string> Exclude=new HashSet<string>(new[]{
        "Windows","Windows.old","Program Files","Program Files (x86)","ProgramData","WindowsApps","WpSystem",
        "System Volume Information","Recovery","Config.Msi","MSOCache","Boot","EFI","PerfLogs","WinREAgent","SystemApps",
        "WindowsImageBackup","Documents and Settings","AppDataLow","node_modules",".git",".svn",".hg",".venv","venv",".ssh",".gnupg",
        ".aws",".azure",".kube",".cargo",".rustup",".nuget","Package Cache",
        "saves","Saved Games","SaveGames","PlayerProfiles","userdata","tdata","wallets","User Data Backup","Backups",
        "Local Storage","IndexedDB","Session Storage","Service Worker","Sessions","WebStorage","Extension State",
        "Cookies","Login Data","Extensions","History","ProfilesBackup","vault","Keychains","Credentials","Protect",
        "User Data Backup","Apple Computer","MobileSync","WindowsAppsBackup","AppRepository","Windows Kits","WinSxS"
    },CI);
    static readonly HashSet<string> Sensitive=new HashSet<string>(new[]{
        ".pem",".key",".kdbx",".pfx",".cer",".crt",".ppk",".wallet",".sav",".save",".bak",".env",".psd",".docx",".pdf",
        ".doc",".odt",".pptx",".xlsx",".xls",".sqlite",".db",".db3",".mdb",".cs",".rs",".cpp",".c",".h",".ts",".java",
        ".csproj",".sln",".py",".pyw",".ps1",".bat",".cmd",".js",".jsx",".tsx",".go",".rb",".vue",".md",".blend",".unity",
        ".lnk",".url",".vhdx",".vhd",".wim",".esd",".iso",".pst",".ost",".rtf",".csv",".txt",".mp4",".mov",".mkv",".wav",
        ".png",".jpg",".jpeg",".webp",".mp3",".xml",".toml",".yaml",".yml",".ini",".config",".json",".lock"
    },CI);
    static readonly HashSet<string> Fragments=new HashSet<string>(new[]{".part",".crdownload",".partial",".incomplete",".download",".opdownload"},CI);
    static readonly HashSet<string> Dumps=new HashSet<string>(new[]{".dmp",".mdmp",".hdmp"},CI);
    static readonly HashSet<string> Packages=new HashSet<string>(new[]{".msi",".msix",".msixbundle",".appx",".nupkg",".msp",".vsix"},CI);
    static readonly HashSet<string> Code=new HashSet<string>(new[]{".rs",".cs",".py",".ts",".tsx",".js",".go",".cpp",".h",".java",".csproj",
        ".pyw",".fs",".fsproj",".c",".pas",".rb",".jsx",".php",".sql",".swift",".ps1",".cmd",".bat",".sh",".vue",".kt",
        ".hpp",".cc",".sln",".toml",".svelte",".gitignore",".gradle",".csx",".pem",".key",".kdbx",".pfx",".cer",".crt",
        ".ppk",".wallet",".sav",".save",".bak",".env",".psd",".docx",".doc",".odt",".pptx",".xlsx",".xls",".pst",".ost",
        ".vhd",".vhdx",".wim",".esd",".lnk",".url",".unity",".blend",".db",".db3",".sqlite",".mdb",".unitypackage"},CI);
    readonly Dictionary<string,Rule> caches=new Dictionary<string,Rule>(CI);
    readonly Dictionary<string,string> browsers=new Dictionary<string,string>(CI);
    readonly string home, local, roam, temp, downloads, windows, data, programs, programs86;
    readonly string[] protectedLocations;
    internal readonly string Scope;
    readonly long oldLog=DateTime.UtcNow.AddDays(-30).ToFileTimeUtc();
    const string PackageRisk="Кэш загрузок. Для повторной установки может понадобиться интернет. Закройте менеджер пакетов.";
    const string BrowserRisk="Кэш страниц и кода. Закройте приложение. При следующем запуске данные загрузятся заново.";
    const string ShaderRisk="Скомпилированные шейдеры. Закройте игры и редакторы. Повторная компиляция может замедлить запуск.";
    const string BuildRisk="Похоже на результат сборки. Проверьте проект и сохраните нужные версии. После очистки потребуется пересборка.";
    static string Known(Environment.SpecialFolder key) => Environment.GetFolderPath(key,Environment.SpecialFolderOption.DoNotVerify);
    internal static string Home => Known(Environment.SpecialFolder.UserProfile);
    internal readonly ScanOptions Options;
    internal Rules(string scope):this(scope,new ScanOptions(),null){}
#if TEST
    internal Rules(string scope,string fixture):this(scope,new ScanOptions(),fixture){}
#endif
    internal Rules(string scope,ScanOptions options):this(scope,options,null){}
    private Rules(string scope,ScanOptions options,string fixture)
    {
        Options=options.Copy();
        home=Home;
        local=Known(Environment.SpecialFolder.LocalApplicationData);
        roam=Known(Environment.SpecialFolder.ApplicationData);
        temp=Join(local,"Temp");
        downloads=Join(home,"Downloads");
        windows=Known(Environment.SpecialFolder.Windows);
        data=Known(Environment.SpecialFolder.CommonApplicationData);
        programs=Known(Environment.SpecialFolder.ProgramFiles);
        programs86=Known(Environment.SpecialFolder.ProgramFilesX86);
#if TEST
        if(fixture!=null)
        {
            home=fixture; local=Join(home,@"AppData\Local"); roam=Join(home,@"AppData\Roaming");
            temp=Join(local,"Temp"); downloads=Join(home,"Downloads");
        }
#endif
        protectedLocations=new[]{windows,data,programs,programs86,Join(local,"Packages"),Join(local,@"Microsoft\Windows"),Join(roam,@"Microsoft\Windows"),
            Join(local,"Programs"),Join(local,"MicrosoftEdgeBackups"),Join(local,@"Microsoft\OneDrive"),Join(roam,"Microsoft\\Protect"),
            Join(home,@"AppData\LocalLow")};
        Scope=scope.Length==3 ? scope : scope.TrimEnd('\\');
        if(Options.IncludeSystem&&LocalPrefix(windows))RegisterMachine(windows,data,windows.Substring(0,3));
        if(!Local(Scope) || Options.Excludes(Scope) || !ScopeSafe(Scope)) throw new IOException("Эта папка защищена или находится за пределами локального диска NTFS.");
        ConfigurePaths(fixture==null);
        RegisterApplications();
    }
    internal bool CanEnter(string path,string name)
    {
        if(Options.Excludes(path) || CI.Equals(path,LocalState.FolderPath))return false;
        if(Options.IncludeSystem){
            if(MachineAt(path)!=null)return true;
            if(Transit(MachineAt(Parent(path))))return false;
        }
        if(name.StartsWith("$") || Exclude.Contains(name) || name.StartsWith("OneDrive",StringComparison.OrdinalIgnoreCase)) return false;
        if(CI.Equals(Leaf(Parent(path)),"Users") && Parent(Parent(path)).Length==3 && !Under(home,path)) return false;
        foreach(var block in protectedLocations) if(CI.Equals(block,path)) return false;
        return true;
    }
    bool ScopeSafe(string path)
    {
        for(string p=path;p.Length>3;p=Parent(p)) if(!CanEnter(p,Leaf(p))) return false;
        return true;
    }
    internal static string Ext(string name)
    {
        int i=name.LastIndexOf('.');
        return i<0?"":name.Substring(i).ToLowerInvariant();
    }
    internal static bool ProtectedName(string name) =>
        Code.Contains(Ext(name)) || name.StartsWith(".env",StringComparison.OrdinalIgnoreCase) ||
        CI.Equals(name,"Makefile") || CI.Equals(name,"Cargo.lock") || CI.Equals(name,"package.json") ||
        CI.Equals(name,"CMakeLists.txt") || CI.Equals(name,"Revelation.exe");
    internal bool DuplicateScope(string folder, Rule category)
    {
        return category==null && !Under(folder,local) && !Under(folder,roam) && !Under(folder,Join(home,".cache")) &&
            !Under(folder,Join(home,"AppData"));
    }
    internal Rule Classify(string p,string name,long time,Rule category,string extension=null)
    {
        var ext=extension??Ext(name);
        if(category!=null&&category.IsSystem)return SystemMatch(category,name,ext,time);
        if(Fragments.Contains(ext))
            return new Rule(p,"Незавершённые загрузки","Расширение указывает на фрагмент. Проверьте очередь загрузок. Удаление может помешать возобновлению.","\uE896",false,Kind.Fragment);
        if(category!=null)
        {
            if(category.Kind==Kind.Cache && (ext==".exe" || Packages.Contains(ext)))
                return new Rule(p,"Установочные пакеты в кэше","Проверьте, завершено ли обновление и не понадобится ли откат. Сохраните нужные установщики.","\uE7B8",false,Kind.Installer);
            if(category.Kind==Kind.Cache && ((category.Standard && Sensitive.Contains(ext))||ProtectedName(name)||name.StartsWith(".")||
               name.EndsWith("-wal",StringComparison.OrdinalIgnoreCase)||name.EndsWith("-shm",StringComparison.OrdinalIgnoreCase))) return null;
            if(category.IsBuild && (ProtectedName(name) || (CI.Equals(Leaf(category.Root),"__pycache__") && ext!=".pyc"))) return null;
            return category;
        }
        if(ext!=".tmp" && ext!=".log" && ext!=".txt" && ext!=".exe" && ext!=".cab" &&
            !Dumps.Contains(ext) && !Packages.Contains(ext) && !IsLogFolder(p))return null;
        bool inTemp=false;
        foreach(var dir in temps)if(Under(p,dir)){inTemp=true;break;}
        if(Dumps.Contains(ext))
        {
            bool known=CI.Equals(p,Join(local,"CrashDumps")) ||
                ((Under(p,local)||Under(p,roam)) && CI.Equals(Leaf(p),"reports") && CI.Equals(Leaf(Parent(p)),"Crashpad"));
            return new Rule(p,"Дампы сбоев","Дампы памяти могут понадобиться для диагностики и содержать личные данные. Сохраните нужные отчёты.","\uE9D9",known,Kind.Dump);
        }
        if(inTemp && ext==".tmp")
            return new Rule(p,"Временные файлы","Файлы .tmp в пользовательской Temp. Могут участвовать в установке или восстановлении. Закройте программы.","\uE823",true,Kind.Temporary);
        if(time>0 && time<oldLog && (ext==".log" || (name.EndsWith(".previous.txt",StringComparison.OrdinalIgnoreCase) && CI.Equals(Leaf(p),"logs"))))
        {
            bool logFolder=IsLogFolder(p);
            if(inTemp || logFolder)
                return new Rule(p,"Журналы старше 30 дней","Возраст — только фильтр. Проверьте, нужны ли записи для диагностики. Активные журналы оставьте.","\uE9F9",inTemp || (logFolder && (Under(p,local)||Under(p,roam))),Kind.Journal);
        }
        if(time>0 && time<oldLog && IsLogFolder(p) && Rotated.IsMatch(name))
            return new Rule(p,"Архивы журналов","Ротация журнала. Проверьте, нужен ли архив для диагностики.","\uE9F9",false,Kind.Rotated);
        if(Packages.Contains(ext) || ext==".exe" || ext==".cab")
        {
            bool setup=name.IndexOf("setup",StringComparison.OrdinalIgnoreCase)>=0 || name.IndexOf("install",StringComparison.OrdinalIgnoreCase)>=0;
            bool update=Under(p,local) && (p.IndexOf("-updater",StringComparison.OrdinalIgnoreCase)>=0 ||
                CI.Equals(Leaf(p),"update")||CI.Equals(Leaf(p),"packages"));
            if((inTemp || update || downloadPaths.Any(t=>Under(p,t)) || CI.Equals(Leaf(p),"Downloads")) &&
                (ext!=".exe" || setup || update))
                return new Rule(p,"Возможные остатки установки","Проверьте, завершено ли обновление. Пакет может понадобиться для установки, ремонта или отката.","\uE7B8",false,Kind.Installer);
        }
        return null;
    }
    // Разрешения на ручную проверку относятся только к объектам конкретного глубокого поиска.
    readonly Dictionary<string,Rule> reviews=new Dictionary<string,Rule>(CI);
    internal Rule ReviewRule(Finding entry)
    {
        if(!reviews.TryGetValue(entry.Path,out var rule))
            reviews.Add(entry.Path,rule=new Rule(entry.Path,entry.Heading,entry.Why,"\uE7BA",false,Kind.Ambiguous));
        return rule;
    }
    bool CheckReview(Item file,string folder)
    {
        var root=file.DisplayRule.Root;
        if(Options.Fast||!reviews.TryGetValue(root,out var rule)||rule!=file.DisplayRule||!Under(root,Scope))return false;
        if(CI.Equals(file.Path,root))return Inventory.VirtualDisk(Ext(file.Name));
        if(!Under(folder,root)||(!Inventory.PossibleReview(Leaf(root))&&!Inventory.Managed(root)))return false;
        if(!Inventory.Version(Leaf(root)))return true;
        string parent=Parent(root);
        if(!Under(parent,Scope))return false;
        using(var chain=new Chain(parent)){
            return List(parent).Any(e=>e.IsFolder&&!BadFolder(e.Flags)&&ValidPart(e.Name)&&
                !CI.Equals(e.Name,Leaf(root))&&Inventory.Version(e.Name)&&CanEnter(Join(parent,e.Name),e.Name));
        }
    }
    static readonly HashSet<string> knownFolders=new HashSet<string>(
        Enum.GetValues(typeof(Environment.SpecialFolder)).Cast<Environment.SpecialFolder>()
            .Select(Known).Where(p=>!string.IsNullOrEmpty(p)),CI);
    internal bool EmptyDirectoryAllowed(string p)
    {
        return p.Length>3&&!CI.Equals(p,Scope)&&Under(p,Scope)&&!knownFolders.Contains(p)&&
            !CI.Equals(p,home)&&!CI.Equals(p,local)&&!CI.Equals(p,roam)&&!CI.Equals(p,Join(home,"AppData"))&&
            !downloadPaths.Contains(p)&&!temps.Contains(p)&&MachineContext(p)==null&&ScopeSafe(p);
    }
    internal bool AppDirectoryAllowed(Rule rule)
    {
        if(rule==null||rule.Root.Length<=3||!Under(rule.Root,Scope)||!ScopeSafe(rule.Root)||
            MachineContext(rule.Root)!=null||Options.Excludes(rule.Root))return false;
        var current=rule.IsBuild?RecheckBuild(rule):rule.Kind==Kind.Cache?CacheAt(rule.Root):null;
        return current!=null&&current.Kind==rule.Kind&&CI.Equals(current.Title,rule.Title)&&CI.Equals(current.Root,rule.Root);
    }
    // Контекст проекта проверяем заново перед обработкой каждой группы сборки.
    internal Rule RecheckBuild(Rule rule)
    {
        if(!rule.IsBuild || !Under(rule.Root,Scope) || !ScopeSafe(rule.Root)) return null;
        var parent=Parent(rule.Root);
        using(var chain=new Chain(parent))
        {
            var peers=new HashSet<string>(List(parent).Where(e=>ValidPart(e.Name) &&
                (e.IsFolder ? !BadFolder(e.Flags) : !Omit(e.Flags))).Select(e=>e.Name), CI);
            var result=Build(rule.Root,peers);
            return result!=null && result.Title==rule.Title ? result : null;
        }
    }
    internal bool StillAllowed(Item file,Rule build=null)
    {
        var p=Parent(file.Path);
        var name=Leaf(file.Path);
        if(Options.Excludes(file.Path) || !file.Allowed || !Under(file.Path,Scope) || !ScopeSafe(p) || !ValidPart(name)) return false;
        var area=MachineContext(p);
        if(area!=null||file.Rule.IsSystem){
            return area!=null&&file.Rule.IsSystem&&area.Area==file.Rule.Area&&!area.ViewOnly&&
                CI.Equals(file.Rule.Root,area.Root)&&CI.Equals(file.Rule.Title,area.Title)&&
                SystemMatch(area,name,Ext(name),file.Stamp.Written)!=null;
        }
        if(file.IsAmbiguous&&!CheckReview(file,p))return false;
        if(file.Rule.Kind==Kind.Ambiguous)return true;
        if(Inventory.InsideManaged(p)||ProtectedName(name))return false;
        if(file.Rule.Kind==Kind.Duplicate)
            return file.Copies!=null && file.Copies.Contains(file) && DuplicateScope(p,null);
        Rule context=null;
        if(file.Rule.IsBuild)
        {
            if(build==null || !build.IsBuild || !CI.Equals(build.Root,file.Rule.Root) || !Under(p,build.Root)) return false;
            context=build;
        }
        else
            for(var d=p;d.Length>3;d=Parent(d)) { context=CacheAt(d); if(context!=null) break; }
        var r=Classify(p,name,file.Stamp.Written,context);
        return r!=null && r.Manual==file.Rule.Manual && r.Kind==file.Rule.Kind && CI.Equals(r.Root,file.Rule.Root) && CI.Equals(r.Title,file.Rule.Title);
    }
}
