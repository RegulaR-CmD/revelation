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
using System.Windows.Interop;

#if PACKAGED
[assembly: AssemblyTitle("Revelation")]
[assembly: AssemblyProduct("Revelation — очистка диска")]
[assembly: AssemblyVersion("3.0.0.0")]

namespace Revelation;
#endif

internal static class App
{
#if !PACKAGED
    internal static string SourceDirectory=Directory.GetCurrentDirectory();
#endif
    internal static object Resource(string name)
    {
#if PACKAGED
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) return XamlReader.Load(s);
#else
        using(var s=File.OpenRead(Path.Combine(SourceDirectory,name))) return XamlReader.Load(s);
#endif
    }
    internal static T Find<T>(FrameworkElement w,string id) where T:class => (T)w.FindName(id);
    internal static Window Create(string name)
    {
        Window w=(Window)Resource(name+".xaml");
#if !PACKAGED
        w.Icon=System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(Path.Combine(SourceDirectory,"Revelation.ico")));
        if(name=="Main")w.Title="Revelation  ·  Из исходников";
#endif
        var minimum=new Size(w.MinWidth,w.MinHeight);
        FitToWorkArea(w,minimum,SystemParameters.WorkArea);
        Appearance.Attach(w);
        if(name=="Main")w.SourceInitialized+=(s,e)=>WatchDisplay(w,minimum);
        if(name=="Main") w.SizeChanged+=(s,e)=>{
            var zoom=Math.Max(0.55,Math.Min(1,Math.Min((w.ActualWidth-16)/916,(w.ActualHeight-40)/517)));
            ((Grid)w.Content).LayoutTransform=zoom==1?Transform.Identity:new ScaleTransform(zoom,zoom);
        };

        return w;
    }
    internal static void FitToWorkArea(Window w,Size minimum,Rect area)
    {
        if(area.IsEmpty||area.Width<=0||area.Height<=0)return;
        w.MinWidth=Math.Min(minimum.Width,area.Width);
        w.MinHeight=Math.Min(minimum.Height,area.Height);
        if(w.WindowState!=WindowState.Normal)return;
        w.Width=Math.Min(w.Width,area.Width);
        w.Height=Math.Min(w.Height,area.Height);
        if(!w.IsVisible)return;
        w.Left=Math.Max(area.Left,Math.Min(w.Left,area.Right-w.Width));
        w.Top=Math.Max(area.Top,Math.Min(w.Top,area.Bottom-w.Height));
    }
    static void WatchDisplay(Window w,Size minimum)
    {
        var source=(HwndSource)PresentationSource.FromVisual(w);
        if(source==null)return;
        bool pending=false;
        void Update(){
            pending=false;
            if(!w.IsVisible||source.IsDisposed||source.CompositionTarget==null)return;
            var area=System.Windows.Forms.Screen.FromHandle(source.Handle).WorkingArea;
            var bounds=new Rect(area.X,area.Y,area.Width,area.Height);
            bounds.Transform(source.CompositionTarget.TransformFromDevice);
            FitToWorkArea(w,minimum,bounds);
        }
        void Schedule(){
            if(pending||w.Dispatcher.HasShutdownStarted)return;
            pending=true;
            w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(Update));
        }
        // Пересчитываем рабочую область после обработки Windows смены разрешения, масштаба или панели задач.
        const int DisplayChange=0x007e,DpiChange=0x02e0,SettingChange=0x001a,SetWorkArea=0x002f;
        HwndSourceHook hook=(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled)=>{
            if(message==DisplayChange||message==DpiChange||message==SettingChange&&wp.ToInt64()==SetWorkArea)
                Schedule();
            return IntPtr.Zero;
        };
        source.AddHook(hook);
        w.StateChanged+=(s,e)=>{if(w.WindowState==WindowState.Normal)Schedule();};
        w.Closed+=(s,e)=>{if(!source.IsDisposed)source.RemoveHook(hook);};
    }
    internal static Application Init(string settingsDirectory=null)
    {
#if PACKAGED
        // Переносимый EXE использует собственную папку, независимо от рабочего каталога ярлыка.
        if(settingsDirectory==null)settingsDirectory=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"RevelationData");
#endif
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("ru-RU");
        var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
        app.Resources=(ResourceDictionary)Resource("Style.xaml");
        Appearance.Initialize(app,settingsDirectory);
        return app;
    }
    [STAThread] public static void Main()
    {
        try {
            // Повторный запуск возвращает к текущему экрану с сохранённым выбором.
            bool first;
            using(var activate=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Revelation.Activate.3",out first)){
                if(!first){activate.Set();return;}
                var app=Init();var ui=new MainView();app.MainWindow=ui.Win;
                var listener=ThreadPool.RegisterWaitForSingleObject(activate,(state,timeout)=>{
                    var dispatcher=ui.Win.Dispatcher;
                    if(dispatcher.HasShutdownStarted)return;
                    dispatcher.BeginInvoke(new Action(()=>{
                        if(!ui.Win.IsVisible)return;
                        if(ui.Win.WindowState==WindowState.Minimized)ui.Win.WindowState=WindowState.Normal;
                        ui.Win.Activate();
                    }));
                },null,Timeout.Infinite,false);
                try{app.Run(ui.Win);}finally{listener.Unregister(null);}
            }
        }
        catch(Exception e){Console.Error.WriteLine("Не удалось запустить Revelation. "+e.GetBaseException().Message);Environment.ExitCode=1;}
    }
}
