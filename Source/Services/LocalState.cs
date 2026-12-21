using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Globalization;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif


internal sealed class ScanOptions
{
    internal int Workers=2,MinMb=100;
    internal bool Fast,IncludeSystem,ReuseHashes=true;
    internal string[] Excluded=Array.Empty<string>();
    internal bool Excludes(string p)=>Excluded.Any(x=>Rules.Under(p,x));
    internal ScanOptions Copy()=>new ScanOptions{Workers=Workers,Fast=Fast,IncludeSystem=IncludeSystem,ReuseHashes=ReuseHashes,MinMb=MinMb,Excluded=Excluded.ToArray()};
}
// Только пользовательские настройки. Элементы результатов и согласие на удаление сюда не входят.
internal sealed class Preferences
{
    internal ScanOptions Options=new ScanOptions();
    internal bool Compare,Maximized;
    internal int Order,Width,Height;
    internal string Scope=Rules.Home;
}

internal static class LocalState
{
    internal static string FolderPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Revelation");
    const string signature="Revelation 3 • ";
    static string Encode(string s)=>Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
    static string Decode(string s)=>Encoding.UTF8.GetString(Convert.FromBase64String(s));
    static void CheckFolder()
    {
        if(!Local(FolderPath))throw new IOException("Недоступен локальный каталог настроек.");
        using(var chain=new Chain(Parent(FolderPath)))Directory.CreateDirectory(FolderPath);
    }
    static string[] Read(string path,int limit=33554432)
    {
        if(!File.Exists(path))return Array.Empty<string>();
        using(var chain=new Chain(FolderPath)){
            var stamp=Inspect(path);
            if(stamp.Links!=1 || stamp.Length>limit)throw new IOException("Не удалось проверить локальный файл.");
            using(var f=ForHash(new Item(path,stamp,null)))
            using(var r=new StreamReader(f,Encoding.UTF8)){
                var header=r.ReadLine();
                if(header!=signature+Leaf(path))throw new IOException("Неизвестный формат настроек.");
                return r.ReadToEnd().Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries);
            }
        }
    }
    static void WriteNew(string path,IEnumerable<string> lines,string name=null)
    {
        using(var chain=new Chain(FolderPath))
        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var output=new StreamWriter(file,new UTF8Encoding(false))){
            output.WriteLine(signature+(name??Leaf(path)));
            foreach(string l in lines)output.WriteLine(l);
            output.Flush();file.Flush(true);
        }
    }
    internal static string[] Exclusions()
    {
        return Read(Join(FolderPath,"excluded.rev")).Select(Decode).Distinct(Rules.CI).ToArray();
    }
    internal static void SaveExclusions(string[] paths)=>Save("excluded.rev",paths.Distinct(Rules.CI).Select(Encode));

    static void Save(string name,IEnumerable<string> lines,int limit=33554432)
    {
        CheckFolder();
        string dest=Join(FolderPath,name);
        using(var chain=new Chain(FolderPath)){
            bool exists=File.Exists(dest);
            if(exists)Read(dest,limit);
            string temp=Join(FolderPath,Guid.NewGuid().ToString("N")+".pending");
            WriteNew(temp,lines,name);
            if(exists)File.Replace(temp,dest,null);
            else File.Move(temp,dest);
        }
    }

    const string settingsFile="preferences.rev";
    const int settingsLimit=196608;
    internal static Preferences LoadPreferences()
    {
        var p=new Preferences();
        var o=p.Options;
        foreach(string line in Read(Join(FolderPath,settingsFile),settingsLimit)){
            int split=line.IndexOf('=');
            if(split<1)continue;
            string value=line.Substring(split+1);
            bool flag;
            int n;
            if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out n))n=-1;
            switch(line.Substring(0,split)){
                case "Fast": if(bool.TryParse(value,out flag))o.Fast=flag; break;
                case "System": if(bool.TryParse(value,out flag))o.IncludeSystem=flag; break;
                case "Compare": if(bool.TryParse(value,out flag))p.Compare=flag; break;
                case "ReuseHashes": if(bool.TryParse(value,out flag))o.ReuseHashes=flag; break;
                case "Workers": if(n==1||n==2||n==4)o.Workers=n; break;
                case "MinMb": if(n==10||n==50||n==100)o.MinMb=n; break;
                case "Order": if(n>=0&&n<6)p.Order=n; break;
                case "Width": if(n>0&&n<=32768)p.Width=n; break;
                case "Height": if(n>0&&n<=32768)p.Height=n; break;
                case "Maximized": if(bool.TryParse(value,out flag))p.Maximized=flag; break;
                case "Scope":
                    try{p.Scope=Decode(value);}catch(FormatException){p.Scope=Rules.Home;}
                    break;
            }
        }
        return p;
    }
    internal static void SavePreferences(Preferences p)
    {
        var o=p.Options;
        Save(settingsFile,new[]{
            "Fast="+o.Fast,"System="+o.IncludeSystem,"Compare="+p.Compare,"ReuseHashes="+o.ReuseHashes,
            "Workers="+o.Workers,"MinMb="+o.MinMb,"Order="+p.Order,"Scope="+Encode(p.Scope),
            "Width="+p.Width,"Height="+p.Height,"Maximized="+p.Maximized
        },settingsLimit);
    }
}
