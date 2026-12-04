using System;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    internal sealed class CopilotRuntimeProgressView : StackPanel
    {
        internal CopilotRuntimeProgressView()
        {
            Name="CopilotRuntimeDownloadStatus";
            Visibility=Visibility.Collapsed;
            Margin=new Thickness(3,2,3,2);
            Children.Add(LocalizedUi.Text(()=>AuthorizationCopilot.RuntimeDownloadStatus,11,Ui.Muted));
            var indicator=new ProgressBar
            {
                Name="CopilotRuntimeDownloadProgress",IsIndeterminate=true,Height=6,Width=140,
                HorizontalAlignment=HorizontalAlignment.Left,Foreground=Ui.Blue,Background=Ui.Pale,
                BorderThickness=new Thickness(0),IsHitTestVisible=false
            };
            LocalizedUi.Automation(indicator,()=>AuthorizationCopilot.RuntimeDownloadStatus);
            Children.Add(indicator);
            Loaded+=delegate
            {
                AuthorizationCopilot.RuntimeDownloadChanged+=Refresh;
                Refresh();
            };
            Unloaded+=delegate { AuthorizationCopilot.RuntimeDownloadChanged-=Refresh; };
        }

        void Refresh()
        {
            if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(Refresh));return;}
            Visibility=AuthorizationCopilot.IsDownloadingRuntime?Visibility.Visible:Visibility.Collapsed;
        }
    }
}
