using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Dafeiyu.Tests
{
    internal static class ProviderDraftModal
    {
        internal static T Find<T>(DependencyObject root,string name) where T:FrameworkElement
        {
            var view=root as FrameworkElement;
            if(view!=null)view.UpdateLayout();
            return Controls(root).OfType<T>().First(c=>c.Name==name);
        }
        static IEnumerable<DependencyObject> Controls(DependencyObject node)
        {
            yield return node;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                foreach(var child in Controls(VisualTreeHelper.GetChild(node,i)))yield return child;
        }
        internal static void Open(string dialogName,Action launch,Action<Window> act)
        {
            Exception failure=null;
            var existing=new HashSet<Window>(Application.Current.Windows.OfType<Window>().Where(w=>w.IsVisible));
            bool handled=false;
            var deadline=DateTime.UtcNow.AddSeconds(10);
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(10)};
            timer.Tick+=delegate{
                var dialog=Application.Current.Windows.OfType<Window>().LastOrDefault(w=>w.Name==dialogName&&w.IsVisible&&!existing.Contains(w));
                if(dialog==null){
                    if(DateTime.UtcNow>=deadline){timer.Stop();throw new TimeoutException("Expected a newly visible modal dialog: "+dialogName);}
                    return;
                }
                handled=true;timer.Stop();
                try {dialog.UpdateLayout();act(dialog);if(dialog.IsVisible)throw new Exception("Modal confirmation did not close dialog");}
                catch(Exception ex){failure=ex;if(dialog.IsVisible)dialog.Close();}
            };
            timer.Start();
            try{launch();}finally{timer.Stop();}
            if(!handled)throw new Exception("Expected a modal dialog");
            if(failure!=null)throw failure;
        }
        internal static string Name(DependencyObject root,string value=null)
        {
            var edit=Find<Button>(root,"EditTextProvider");
            string previous=null;
            Open("TextServiceConnectionDialog",()=>edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),dialog=>{
                var field=Find<TextBox>(dialog,"TextServiceConnectionName");
                previous=field.Text;
                if(value==null){dialog.DialogResult=false;return;}
                field.Text=value;
                Find<Button>(dialog,"TextServiceConfirmConnection").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            return previous;
        }
    }
}
