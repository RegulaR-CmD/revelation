using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

#if PACKAGED
namespace Revelation;
#endif

internal sealed class Confirmation
{
    internal readonly Sheet Page;
    internal FrameworkElement Root=>Page.Root;
    T Get<T>(string id) where T:class=>App.Find<T>(Root,id);
    Button Btn(string id)=>Get<Button>(id);
    readonly bool needsRisk;
    readonly CheckBox risk;
    bool accepted;
    FolderPlan plan;
    internal FolderPlan Folders=>accepted?plan:null;
    internal bool Recycle=>accepted && Get<CheckBox>("Recycle").IsChecked==true;
    internal bool RiskAccepted => accepted && needsRisk && risk.IsChecked==true;

    // Только подтверждение. Состав и выбор меняются в основном списке.
    internal Confirmation(Window parent,Item[] items,string title,string subtitle,Rules rules)
    {
        var files=items.Where(f=>!f.IsDirectory).ToArray();
        var picked=FolderPlan.Selected(rules,items);
        plan=picked;
        bool onlyFolders=files.Length==0&&picked!=null;
        Page=new Sheet(parent,"Files");
        var heading=Get<TextBlock>("TitleText");
        heading.Text=title;heading.Foreground=Appearance.BrushFor("DangerInk");
        Get<TextBlock>("Subtitle").Text=subtitle;
        var rows=Get<ListBox>("Rows");
        rows.ItemsSource=files;
        rows.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{
            if(e.OriginalSource is Button b&&(string)b.Tag=="OpenFolder"&&b.DataContext is Item file)
                UiTools.Reveal(parent,rules,file.Path,true);
        }));
        risk=Get<CheckBox>("Risk");
        var warnings=items.Where(f=>f.Manual).ToList();
        needsRisk=warnings.Count>0;
        var apply=Btn("Apply");
        apply.Background=Appearance.BrushFor("DeleteFill");
        apply.Foreground=Appearance.BrushFor("OnDelete");
        apply.Content="Удалить файлы ("+files.Length.ToString("N0")+")";
        var bin=Get<CheckBox>("Recycle");
        if(files.Length==0||!files.All(WindowsBin.Supports))bin.Visibility=Visibility.Collapsed;
        var prune=Get<CheckBox>("Prune");
        var folders=Get<ListBox>("FolderRows");
        var switchList=Btn("SwitchList");
        if(FolderPlan.Available(rules,files))prune.Visibility=Visibility.Visible;
        CancellationTokenSource pending=null;
        folders.ItemsSource=plan?.Entries;
        bool showFolders=plan!=null;
        string count=files.Length.ToString("N0"),size=Format.Size(files.Sum(f=>f.Stamp.Length));
        string parentCount=files.Select(f=>Native.Parent(f.Path)).Distinct(Rules.CI).Count().ToString("N0");
        string diskSize=Format.Size(files.Sum(f=>f.Stamp.Allocated));
        bool Ready()=>pending==null&&items.Length>0&&(!needsRisk||risk.IsChecked==true)&&
            (prune.IsChecked!=true||plan!=null);
        void Update(){
            bool on=bin.IsChecked==true;
            bool both=plan!=null;
            string n=both?plan.Count.ToString("N0"):"";
            folders.Visibility=showFolders?Visibility.Visible:Visibility.Collapsed;
            rows.Visibility=showFolders?Visibility.Collapsed:Visibility.Visible;
            switchList.Visibility=both&&!onlyFolders?Visibility.Visible:Visibility.Collapsed;
            switchList.Content=showFolders?"Показать файлы ("+count+")":"Показать папки ("+n+")";
            heading.Text=showFolders?"Папки к удалению":title;
            Get<TextBlock>("Subtitle").Text=pending!=null?"Проверяем, какие папки опустеют…":
                both?(on?"Файлы попадут в корзину. Пустые папки удалятся без корзины.":"Файлы и пустые папки удалятся без корзины.")+" Непустые папки останутся.":
                on?"Место освободится после очистки корзины. Если перемещение недоступно, файл будет пропущен.":subtitle;
            Get<TextBlock>("Summary").Text="Файлов  "+count+"   ·   "+(both?"Папок к удалению  "+n:"В папках  "+parentCount)+
                "   ·   "+size+"\nНа диске до "+diskSize;
            apply.Content=both?(on?"В корзину и удалить папки":"Удалить файлы и папки"):(on?"В корзину (":"Удалить файлы (")+count+")";
            if(onlyFolders){
                Get<TextBlock>("Subtitle").Text="Пустые папки удалятся без корзины. Изменившиеся и непустые папки останутся.";
                Get<TextBlock>("Summary").Text="Папок к удалению  "+n;
                apply.Content="Удалить папки ("+n+")";
            }
            apply.Background=Appearance.BrushFor(on?"Action":"DeleteFill");
            apply.Foreground=Appearance.BrushFor(on?"OnAction":"OnDelete");
            apply.IsEnabled=Ready();
            risk.IsEnabled=pending==null;
            Get<TextBlock>("RiskLabel").Text=onlyFolders?"Я проверил пути и принимаю риск удаления папок.":both?"Я проверил файлы и папки и принимаю риск потери данных.":"Я проверил эти файлы и принимаю риск потери данных.";
        }
        bin.Click+=(s,e)=>Update();
        switchList.Click+=(s,e)=>{showFolders=!showFolders;Update();};
        folders.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{
            if(e.OriginalSource is Button b&&b.DataContext is FolderPlan.Target folder)
                UiTools.Reveal(parent,rules,folder.Path,false);
        }));
        Page.Closed+=()=>pending?.Cancel();
        prune.Click+=async (s,e)=>{
            pending?.Cancel();pending=null;plan=picked;folders.ItemsSource=plan?.Entries;
            risk.IsChecked=false;showFolders=plan!=null;
            if(prune.IsChecked!=true){Update();return;}
            using(var request=new CancellationTokenSource()){
                pending=request;Update();
                try{
                    var prepared=await Task.Run(()=>FolderPlan.Prepare(rules,items,request.Token));
                    if(request.IsCancellationRequested||!Page.IsOpen)return;
                    if(prepared.Count==(picked?.Count??0)){
                        prune.IsChecked=false;
                        prune.Content="Дополнительных папок нет. Проверить ещё раз";
                    }else{
                        plan=prepared;folders.ItemsSource=plan.Entries;showFolders=true;
                        prune.Content="Удалить опустевшие папки кэша и сборки";
                    }
                }catch(OperationCanceledException){}
                catch(Exception ex){
                    if(request==pending&&Page.IsOpen){
                        prune.IsChecked=false;
                        _=Info.Question(parent,"Не удалось проверить папки",ex.Message,null);
                    }
                }finally{
                    if(request==pending){pending=null;if(Page.IsOpen)Update();}
                }
            }
        };
        Update();
        if(needsRisk)
        {
            Get<Border>("Warning").Visibility=Visibility.Visible;
            risk.Click+=(s,e)=>Update();
            var reasons=warnings.Select(f=>f.DisplayRule.Reason).Distinct().ToList();
            Get<TextBlock>("WarningText").Text="Для ручной проверки ("+warnings.Count.ToString("N0")+"). "+
                (reasons.Count==1 ? reasons[0] : "Можно потерять нужные версии файлов или прервать установку и загрузки. Убедитесь, что у вас остались нужные копии.");
            int system=warnings.Count(f=>f.IsSystem);
            if(system!=0){
                var panel=Get<Border>("Warning");
                panel.Background=Appearance.BrushFor("SystemFill");
                panel.BorderBrush=Appearance.BrushFor("SystemLine");
                var text=Get<TextBlock>("WarningText");
                text.Foreground=risk.Foreground=Appearance.BrushFor("SystemInk");
                text.Text="Системное · "+system.ToString("N0")+" из "+files.Length.ToString("N0")+". Удаление пакетов может нарушить обновление, восстановление или удаление программ. Журналы и дампы могут потребоваться для диагностики."+
                    (warnings.Count>system?" Проверьте также остальные спорные файлы.":"");
            }
            if(warnings.Any(f=>f.IsAmbiguous)){
                var text=Get<TextBlock>("WarningText");
                if(warnings.Any(f=>!f.IsDirectory&&Inventory.VirtualDisk(Rules.Ext(f.Name))))
                    text.Text+=" Выбран образ виртуального диска. Все данные внутри него будут потеряны.";
                else if(warnings.Any(f=>f.IsAmbiguous&&Rules.ProtectedName(f.Name)))
                    text.Text+=" В выборе есть файлы, которые могут содержать исходники или личные данные.";
            }
        }
        apply.Click+=(s,e)=>{
            if(!Ready())return;
            accepted=true;Page.Close(true);
        };
    }
    internal async Task<bool> Show()=>await Page.Open() && accepted;
}
internal static class Info
{
    internal static Task<bool> Question(Window parent,string title,string message,string yes)
    {
        var stack=new StackPanel{Margin=new Thickness(25)};
        stack.Children.Add(new TextBlock{Text=title,FontSize=20,FontWeight=FontWeights.SemiBold});
        stack.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,14,0,25),Foreground=Appearance.BrushFor("Secondary")});
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var page=new Sheet(parent,new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},495,true);
        var cancel=new Button{Content=yes==null?"Закрыть":"Отмена",Name="Cancel"};
        cancel.Click+=(s,e)=>page.Close();buttons.Children.Add(cancel);
        if(yes!=null){
            var approve=new Button{Content=yes,Style=(Style)parent.FindResource("Accent"),Margin=new Thickness(12,0,0,0)};
            approve.Click+=(s,e)=>page.Close(true);buttons.Children.Add(approve);
        }
        stack.Children.Add(buttons);return page.Open();
    }
    internal static void Show(Window parent,string title,string subtitle,string text)
    {
        var layout=new DockPanel{Margin=new Thickness(25)};
        var h=new TextBlock{Text=title,FontSize=22,FontWeight=FontWeights.SemiBold};DockPanel.SetDock(h,Dock.Top);layout.Children.Add(h);
        var note=new TextBlock{Text=subtitle,Margin=new Thickness(0,8,0,20),TextWrapping=TextWrapping.Wrap,Foreground=Appearance.BrushFor("LinkInk")};
        DockPanel.SetDock(note,Dock.Top);layout.Children.Add(note);
        var close=new Button{Content="Готово",Style=(Style)parent.FindResource("Accent"),HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0)};
        DockPanel.SetDock(close,Dock.Bottom);layout.Children.Add(close);
        var body=new TextBox{IsReadOnly=true,Text=text,TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        TextBlock.SetLineHeight(body,22);layout.Children.Add(body);var page=new Sheet(parent,layout,850);
        close.Click+=(s,e)=>page.Close();page.Open();
    }
}
