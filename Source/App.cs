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
        var area=SystemParameters.WorkArea;
        w.MinHeight=Math.Min(w.MinHeight,area.Height);
        w.MinWidth=Math.Min(w.MinWidth,area.Width);
        w.Height=Math.Min(w.Height,area.Height);
        w.Width=Math.Min(w.Width,area.Width);
        Appearance.Attach(w);
        if(name=="Main") w.SizeChanged+=(s,e)=>{
            var zoom=Math.Max(0.55,Math.Min(1,Math.Min((w.ActualWidth-16)/916,(w.ActualHeight-40)/517)));
            ((Grid)w.Content).LayoutTransform=zoom==1?Transform.Identity:new ScaleTransform(zoom,zoom);
        };

        return w;
    }
    internal static Application Init(string settingsDirectory=null)
    {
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
