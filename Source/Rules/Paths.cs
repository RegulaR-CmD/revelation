using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

internal sealed partial class Rules
{
    static readonly System.Text.RegularExpressions.Regex Rotated=new System.Text.RegularExpressions.Regex(
        @"(?:\.log\.\d{1,5}|\.log[.-]\d{4}[-.]\d\d[-.]\d\d|\.log|\.previous\.txt)\.(?:gz|bz2|zip|xz)$|\.log(?:\.\d{1,5}|[.-]\d{4}[-.]\d\d[-.]\d\d)$|^(?:debug|error|access)\.old$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    static bool IsLogFolder(string p)=>p.EndsWith(@"\logs",StringComparison.OrdinalIgnoreCase)||p.EndsWith(@"\log",StringComparison.OrdinalIgnoreCase);
    internal string JournalContext(string directory,string archive,HashSet<string> peers)
    {
        int at=archive.LastIndexOf(".log",StringComparison.OrdinalIgnoreCase);
        string main=at>0?archive.Substring(0,at+4):archive.Split('.')[0]+".log";
        string owner=AppFolder(directory);
        return (peers.Contains(main)?"Рядом найден журнал "+main+".":"Основной журнал с таким именем не найден.")+
            (string.IsNullOrEmpty(owner)?"":" Папка приложения в AppData — "+owner+".");
    }
    readonly HashSet<string> temps=new HashSet<string>(CI),downloadPaths=new HashSet<string>(CI);
    internal bool KnownTemp(string path)=>temps.Contains(path);
    static string LocalPath(string p)
    {
        try{
            if(string.IsNullOrWhiteSpace(p)||!Local(p))return null;
            var clean=Path.GetFullPath(p).TrimEnd('\\');
            if(clean.Length<5||!CI.Equals(clean,p.TrimEnd('\\')))return null;
            return clean;
        }catch(Exception e)when(Format.Expected(e)||e is ArgumentException||e is NotSupportedException){return null;}
    }
    void ConfigurePaths(bool current)
    {
        temps.Add(temp);downloadPaths.Add(downloads);
        if(!current)return;
        foreach(var key in new[]{"TEMP","TMP"}){
            var dir=LocalPath(Environment.GetEnvironmentVariable(key));
            if(dir!=null && !CI.Equals(home,dir) && !CI.Equals(local,dir))temps.Add(dir);
        }
        try{
            var value=Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
                "{374DE290-123F-4565-9164-39C4925E467B}",null) as string;
            var moved=LocalPath(value);
            if(moved!=null && !CI.Equals(home,moved))downloadPaths.Add(moved);
        }catch(Exception e)when(Format.Expected(e)){}
        var npm=LocalPath(Environment.GetEnvironmentVariable("NPM_CONFIG_CACHE"));
        if(npm!=null)Cache(npm,"_cacache","npm",PackageRisk,false);
        var pip=LocalPath(Environment.GetEnvironmentVariable("PIP_CACHE_DIR"));
        if(pip!=null)Cache(pip,"http-v2","pip · HTTP",PackageRisk,false);
    }
    internal bool QuickPath(string p,int depth)
    {
        if(!Options.Fast)return true;
        if(!CI.Equals(Scope,home) && Scope.Length>3 && depth<=2)return true;
        foreach(var root in temps.Concat(downloadPaths).Concat(caches.Keys).Concat(browsers.Keys).Concat(new[]{
            Join(local,"CrashDumps"),Join(local,@"Mozilla\Firefox\Profiles"),Join(local,@"Microsoft\VisualStudio"),Join(local,"JetBrains")})){
            if(Under(root,p)||Under(p,root))return true;
        }
        return false;
    }
    internal string AppFolder(string p)
    {
        if(!Under(p,local)&&!Under(p,roam))return null;
        var prefix=Under(p,local)?local:roam;
        if(p.Length<=prefix.Length)return null;
        return p.Substring(prefix.Length+1).Split('\\')[0];
    }
}
