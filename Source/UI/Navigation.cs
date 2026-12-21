using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using System.Threading.Tasks;
#if PACKAGED
namespace Revelation;
#endif

// Вспомогательные экраны принадлежат визуальному дереву единственного окна.
internal sealed class Sheet
{
    readonly Window host;
    readonly Grid layers;
    readonly Grid shade;
    readonly TaskCompletionSource<bool> completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    UIElement previous,focus;
    internal readonly FrameworkElement Root;
    internal bool IsOpen {get;private set;}
    internal event Action Closed;
    internal static Sheet Top(Window w){
        var items=App.Find<Grid>(w,"Layers").Children;
        return items.Count==0?null:(Sheet)((Grid)items[items.Count-1]).Tag;
    }
    internal Sheet(Window w,string file,double width=0):this(w,(FrameworkElement)App.Resource(file+".xaml"),width){}
    internal Sheet(Window w,FrameworkElement root,double width=0,bool compact=false)
    {
        host=w;Root=root;layers=App.Find<Grid>(w,"Layers");
        shade=new Grid{Tag=this,Background=new SolidColorBrush(Color.FromArgb(150,0,0,0))};
        var frame=new Border{Child=root,Background=Appearance.BrushFor("Page"),BorderBrush=Appearance.BrushFor("Outline")};
        if(width>0){
            frame.MaxWidth=width;frame.Margin=new Thickness(18);
            frame.CornerRadius=new CornerRadius(14);frame.BorderThickness=new Thickness(1);
            if(compact)frame.VerticalAlignment=VerticalAlignment.Center;
        }
        shade.Children.Add(frame);
        KeyboardNavigation.SetTabNavigation(shade,KeyboardNavigationMode.Cycle);
        if(root.FindName("Cancel") is Button cancel)cancel.Click+=(s,e)=>Close();
        if(root.FindName("Done") is Button done)done.Click+=(s,e)=>Close();
    }
    internal Task<bool> Open()
    {
        if(IsOpen||completion.Task.IsCompleted)throw new InvalidOperationException();
        InlineMenu.Dismiss(host);
        focus=Keyboard.FocusedElement as UIElement;
        previous=Top(host)?.shade??App.Find<Grid>(host,"Shell");
        previous.IsEnabled=false;
        IsOpen=true;layers.Children.Add(shade);
        var target=Root.FindName("Cancel") as Button??Root.FindName("Done") as Button;
        if(target!=null)target.Focus();else Root.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        return completion.Task;
    }
    internal void Close(bool confirmed=false)
    {
        if(!IsOpen||Top(host)!=this)return;
        InlineMenu.Dismiss(host);
        IsOpen=false;layers.Children.Remove(shade);previous.IsEnabled=true;
        if(focus!=null&&focus.IsVisible&&focus.IsEnabled)focus.Focus();
        Closed?.Invoke();completion.TrySetResult(confirmed);
    }
}

// Раскрывающиеся списки в пределах окна. У кнопки повторный щелчок закрывает список.
internal sealed class InlineMenu
{
    readonly Window host;
    readonly Canvas layer;
    internal FrameworkElement PlacementTarget,Child;
    Point? position;
    internal void OpenAt(FrameworkElement target,Point point)
    {
        Dismiss(host);
        PlacementTarget=target;
        position=target.TranslatePoint(point,layer);
        IsOpen=true;
    }
    internal event Action Closed;
    internal InlineMenu(Window window){host=window;layer=App.Find<Canvas>(window,"Menus");}
    internal static InlineMenu Active(Window window)=>App.Find<Canvas>(window,"Menus").Tag as InlineMenu;
    internal static void Dismiss(Window window){var menu=Active(window);if(menu!=null)menu.IsOpen=false;}
    internal static void Attach(Window window)
    {
        window.PreviewMouseDown+=(s,e)=>{
            var menu=Active(window);
            if(menu!=null&&!menu.Child.IsMouseOver&&(menu.position.HasValue||!menu.PlacementTarget.IsMouseOver))menu.IsOpen=false;
        };
        window.Deactivated+=(s,e)=>Dismiss(window);
        window.PreviewMouseWheel+=(s,e)=>{
            var menu=Active(window);
            if(menu!=null&&menu.position.HasValue)menu.IsOpen=false;
        };
        window.SizeChanged+=(s,e)=>Dismiss(window);
        window.PreviewKeyDown+=(s,e)=>{
            if(e.Key!=Key.Escape)return;
            var menu=Active(window);
            if(menu!=null){menu.IsOpen=false;menu.PlacementTarget.Focus();e.Handled=true;return;}
            var page=Sheet.Top(window);
            if(page!=null){page.Close();e.Handled=true;}
        };
    }
    internal bool IsOpen{
        get=>layer.Tag==this;
        set{
            if(value==IsOpen)return;
            if(!value){layer.Children.Clear();layer.Tag=null;position=null;Closed?.Invoke();return;}
            Dismiss(host);
            var anchor=position??PlacementTarget.TranslatePoint(new Point(),layer);
            double below=anchor.Y+(position.HasValue?0:PlacementTarget.ActualHeight)+5;
            double room=Math.Max(anchor.Y-10,layer.ActualHeight-below-8);
            var box=new ScrollViewer{Content=Child,MaxHeight=Math.Max(48,room),HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            layer.Tag=this;layer.Children.Add(box);
            box.Measure(new Size(layer.ActualWidth,layer.ActualHeight));
            double x=position.HasValue?anchor.X:anchor.X+PlacementTarget.ActualWidth-box.DesiredSize.Width;
            Canvas.SetLeft(box,Math.Max(5,Math.Min(layer.ActualWidth-box.DesiredSize.Width-5,x)));
            Canvas.SetTop(box,below+box.DesiredSize.Height<=layer.ActualHeight-4?below:Math.Max(5,anchor.Y-box.DesiredSize.Height-5));
        }
    }
    internal static Border Frame(StackPanel menu)=>new Border{Child=menu,Padding=new Thickness(5),CornerRadius=new CornerRadius(10),
        Background=Appearance.BrushFor("Raised"),BorderBrush=Appearance.BrushFor("Outline"),BorderThickness=new Thickness(1)};
}
