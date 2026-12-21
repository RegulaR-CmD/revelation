using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Interop;
using System.Runtime.InteropServices;

#if PACKAGED
namespace Revelation;
#endif

internal static class Appearance
{
    static ResourceDictionary dark, light;
    static string preferences;
    internal static bool IsLight { get; private set; }

    internal static void Initialize(Application app, string settingsDirectory)
    {
        dark=(ResourceDictionary)App.Resource("Dark.xaml");
        light=(ResourceDictionary)App.Resource("Light.xaml");
        string folder=settingsDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Revelation");
        LocalState.FolderPath=folder;
        preferences=Path.Combine(folder,"appearance.ini");
        IsLight=ReadPreference();
        app.Resources.MergedDictionaries.Add(IsLight?light:dark);
    }

    internal static Brush BrushFor(string key) => (Brush)(IsLight?light:dark)[key];

    static string ThemeValue()
    {
        using(var chain=new Native.Chain(LocalState.FolderPath)){
            var stamp=Native.Inspect(preferences);
            if(stamp.Links!=1||stamp.Length>32)return "";
            using(var file=Native.ForHash(new Item(preferences,stamp,null)))
            using(var reader=new StreamReader(file))return reader.ReadToEnd().Trim();
        }
    }
    internal static bool ReadPreference()
    {
        try
        {
            return ThemeValue()=="Theme=Light";
        }
        catch(Exception ex) when(Format.Expected(ex)){ return false; }
    }

    static void SavePreference()
    {
        // Только при явном переключении. Не перезаписываем неизвестное содержимое.
        try
        {
            var folder=LocalState.FolderPath;
            using(var guard=new Native.Chain(Native.Parent(folder)))Directory.CreateDirectory(folder);
            using(var chain=new Native.Chain(folder)){
                bool exists=File.Exists(preferences);
                if(exists){
                    var text=ThemeValue();
                    if(text!="Theme=Light" && text!="Theme=Dark")return;
                }
                string path=exists?Path.Combine(folder,Guid.NewGuid().ToString("N")+".pending"):preferences;
                using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(file,Encoding.ASCII))writer.Write(IsLight?"Theme=Light":"Theme=Dark");
                if(exists)File.Replace(path,preferences,null);
            }
        }
        catch(Exception ex) when(Format.Expected(ex)){ /* Тема остаётся доступна до закрытия. */ }
    }

    internal static void Select(bool useLight)
    {
        if(IsLight==useLight)return;
        IsLight=useLight;
        var app=Application.Current;
        app.Resources.MergedDictionaries[0]=IsLight?light:dark;
        foreach(Window w in app.Windows)UpdateCaption(w);
        SavePreference();
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);

    internal static void Attach(Window window)
    {
        window.SourceInitialized+=(s,e)=>UpdateCaption(window);
    }

    static void UpdateCaption(Window window)
    {
        var handle=new WindowInteropHelper(window).Handle;
        if(handle==IntPtr.Zero)return;
        int useDark=IsLight?0:1;
        if(DwmSetWindowAttribute(handle,20,ref useDark,4)!=0)
            DwmSetWindowAttribute(handle,19,ref useDark,4);
        var color=((SolidColorBrush)BrushFor("Page")).Color;
        int title=color.R|(color.G<<8)|(color.B<<16);
        DwmSetWindowAttribute(handle,35,ref title,4);
    }
}
