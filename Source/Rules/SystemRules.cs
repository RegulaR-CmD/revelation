using System;
using System.Collections.Generic;
using System.IO;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

internal enum MachineArea { None, Route, WindowsRoot, Temp, Logs, Dumps, Reports, Packages, Installer, Update, Setup }

internal sealed partial class Rules
{
    // Только точные локальные пути. Промежуточные каталоги нужны для прохода к разрешённым веткам.
    readonly Dictionary<string,Rule> machine=new Dictionary<string,Rule>(CI);
    static readonly HashSet<string> SystemPackages=new HashSet<string>(new[]{
        ".msi",".msp",".msu",".msix",".msixbundle",".appx",".appxbundle",".cab",".vsix"
    },CI);
    void RegisterMachine(string win,string common,string drive)
    {
        if(!Options.IncludeSystem)return;
        void Add(string path,MachineArea area,string title,string caution)
        {
            if(string.IsNullOrEmpty(path)||path.Length<=3||!LocalPrefix(path))return;
            machine[path]=new Rule(path,title,caution,"\uE7F4",false,Kind.SystemFile,null,area);
            for(string p=Parent(path);p.Length>3&&!CI.Equals(p,drive)&&!machine.ContainsKey(p);p=Parent(p))
                machine[p]=new Rule(p,"","","",false,Kind.SystemFile,null,MachineArea.Route);
        }
        const string diagnostics="Данные для диагностики сбоев. Убедитесь, что они больше не нужны для разбора ошибки.";
        const string logs="Журналы старше 30 дней. Проверьте, завершена ли диагностика.";
        const string package="Общий кэш установки. Удаление пакета может нарушить обновление, восстановление или удаление программы.";
        const string extracted="Установщики и распакованные пакеты. Убедитесь, что установка завершена и у вас есть копия для повторной установки.";
        if(!string.IsNullOrEmpty(win)){
            Add(win,MachineArea.WindowsRoot,"Windows · MEMORY.DMP",diagnostics);
            Add(Join(win,"Temp"),MachineArea.Temp,"Windows · Temp","Временные файлы и установщики. Не удаляйте их во время установки или обновления Windows.");
            Add(Join(win,"Minidump"),MachineArea.Dumps,"Windows · Minidump",diagnostics);
            Add(Join(win,"LiveKernelReports"),MachineArea.Dumps,"Windows · LiveKernelReports",diagnostics);
            Add(Join(win,"Logs"),MachineArea.Logs,"Windows · журналы",logs);
            Add(Join(win,"Installer"),MachineArea.Installer,"Windows · Installer","Кэш Windows Installer. Пакеты MSI и MSP могут потребоваться для восстановления, обновления или удаления установленных программ.");
            Add(Join(win,@"SoftwareDistribution\Download"),MachineArea.Update,"Windows Update · загрузки","Загрузками управляет Центр обновления Windows. Только просмотр.");
        }
        if(!string.IsNullOrEmpty(common)){
            Add(Join(common,"Package Cache"),MachineArea.Packages,"Установщики · Package Cache",package);
            Add(Join(common,@"Microsoft\VisualStudio\Packages"),MachineArea.Packages,"Visual Studio · пакеты",package);
            Add(Join(common,@"Microsoft\Windows\WER\ReportArchive"),MachineArea.Reports,"Windows · архив отчётов",diagnostics);
            Add(Join(common,@"Microsoft\Windows\WER\ReportQueue"),MachineArea.Reports,"Windows · очередь отчётов",diagnostics);
            Add(Join(common,@"NVIDIA Corporation\Downloader"),MachineArea.Setup,"NVIDIA · установщики",extracted);
        }
        Add(Join(drive,"PerfLogs"),MachineArea.Logs,"Windows · PerfLogs",logs);
        foreach(var dir in new[]{"AMD","NVIDIA","SWSetup","Drivers","ESD","Intel"})
            Add(Join(drive,dir),MachineArea.Setup,"Установщики · "+dir,extracted);
    }
    static bool LocalPrefix(string p)=>p.Length>=3&&p[1]==':'&&p[2]=='\\'&&char.IsLetter(p[0]);
    internal Rule MachineAt(string path)
    {
        if(!Options.IncludeSystem)return null;
        return machine.TryGetValue(path,out var rule)?rule:null;
    }
    internal Rule MachineContext(string path)
    {
        if(Options.IncludeSystem)
            for(string p=path;p.Length>3;p=Parent(p)){
                var rule=MachineAt(p);if(rule!=null)return rule;
            }
        return null;
    }
    internal static bool Transit(Rule area)=>area!=null&&(area.Area==MachineArea.Route||area.Area==MachineArea.WindowsRoot);
    Rule SystemMatch(Rule rule,string name,string ext,long time)
    {
        if(!Options.IncludeSystem||rule==null||!rule.IsSystem)return null;
        if(ProtectedName(name)&&!(rule.Area==MachineArea.Update&&ext==".esd"))return null;
        bool oldLogFile=time>0&&time<oldLog&&(ext==".log"||ext==".etl"||Rotated.IsMatch(name));
        bool bundle=SystemPackages.Contains(ext);
        bool exe=ext==".exe"&&name.IndexOf("uninstall",StringComparison.OrdinalIgnoreCase)<0;
        bool setup=exe&&(name.IndexOf("setup",StringComparison.OrdinalIgnoreCase)>=0||
            name.IndexOf("install",StringComparison.OrdinalIgnoreCase)>=0||name.IndexOf("redist",StringComparison.OrdinalIgnoreCase)>=0);
        bool ok;
        switch(rule.Area){
            case MachineArea.WindowsRoot:ok=CI.Equals(name,"MEMORY.DMP");break;
            case MachineArea.Temp:ok=bundle||setup||ext==".tmp"||Dumps.Contains(ext)||oldLogFile;break;
            case MachineArea.Dumps:ok=Dumps.Contains(ext);break;
            case MachineArea.Reports:ok=Dumps.Contains(ext)||ext==".wer";break;
            case MachineArea.Logs:ok=oldLogFile;break;
            case MachineArea.Installer:ok=ext==".msi"||ext==".msp";break;
            case MachineArea.Packages:ok=bundle||exe;break;
            case MachineArea.Update:ok=bundle||ext==".esd"||ext==".psf";break;
            case MachineArea.Setup:ok=bundle||setup||(exe&&CI.Equals(Leaf(rule.Root),"Downloader"));break;
            default:return null;
        }
        return ok?rule:null;
    }
}
