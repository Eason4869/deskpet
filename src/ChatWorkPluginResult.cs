using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    internal sealed partial class ChatMessageView
    {
        readonly ContentControl workPluginPreviewHost=new ContentControl { Name="WorkPluginPreviewHost", HorizontalContentAlignment=HorizontalAlignment.Stretch };
        WorkPluginCandidate shownPluginCandidate;

        void RefreshWorkPluginCandidate(ChatMessage message)
        {
            var candidate=session.PluginCandidate(message.Id);
            if(ReferenceEquals(candidate,shownPluginCandidate))return;
            shownPluginCandidate=candidate;
            workPluginPreviewHost.Content=null;
            if(candidate==null)return;

            var preview=candidate.Preview;
            var body=new StackPanel();
            var heading=LocalizedUi.Text(()=>TextResources.Get("plugins.preview"),12,Ui.Muted);
            body.Children.Add(heading);
            body.Children.Add(PluginListPanel.Describe(preview.Manifest,preview.DirectoryPath));
            body.Children.Add(Ui.Text(PluginListPanel.T("version")+"  "+
                (candidate.Target==null?"":candidate.Target.Version+" → ")+preview.Manifest.version,13,Ui.PageInk));
            var files=new StackPanel();
            foreach(string change in candidate.Changes)
                files.Children.Add(Ui.Text(change,12,Ui.PageInk));
            body.Children.Add(new Expander {Header=PluginListPanel.T("files"),Content=files,IsExpanded=candidate.Changes.Length<=6});

            var actions=new WrapPanel {Margin=new Thickness(0,12,0,0)};
            var notice=Ui.Text("",12,Ui.Muted);
            var install=LocalizedUi.Button(()=>PluginListPanel.T(candidate.Target==null?"install":"update"),true);
            install.Name="ConfirmPluginInstall";
            var dismiss=LocalizedUi.Button(()=>PluginListPanel.T(candidate.Installed?"done":"cancel"));
            dismiss.Name="DiscardWorkPluginDraft";
            var export=LocalizedUi.Button(()=>PluginListPanel.T("export"));
            export.Name="ExportWorkPluginDraft";
            install.IsEnabled=!candidate.Installed;
            if(candidate.Installed)notice.Text=PluginListPanel.T("installed");
            Action<Action> guard=operation=>
            {
                try{if(ReferenceEquals(candidate,session.PluginCandidate(message.Id)))operation();}
                catch(Exception error)
                {
                    if(!(error is IOException||error is UnauthorizedAccessException||error is InvalidOperationException||error is ArgumentException))throw;
                    notice.Text=error.Message;
                }
            };
            install.Click+=delegate{guard(()=>{
                candidate.Install(pet.Plugins);
                install.IsEnabled=false;
                LocalizedUi.Set(dismiss,"Content",()=>PluginListPanel.T("done"));
                notice.Text=PluginListPanel.T("installed");
            });};
            export.Click+=delegate{guard(()=>{
                var picker=new Microsoft.Win32.SaveFileDialog{Filter="ZIP|*.zip",FileName=preview.Manifest.name+".zip"};
                if(picker.ShowDialog(host)==true)PluginLibrary.ExportDirectory(preview.DirectoryPath,picker.FileName);
            });};
            dismiss.Click+=delegate{
                session.DiscardPluginCandidate(message.Id,candidate);
                RefreshWorkPluginCandidate(message);
            };
            foreach(var button in new[]{install,export,dismiss})
            {
                button.Margin=new Thickness(0,0,8,5);
                actions.Children.Add(button);
            }
            body.Children.Add(actions);
            body.Children.Add(notice);
            workPluginPreviewHost.Content=new Border{Name="WorkPluginPreview",Child=body,Background=ThemeManager.Surface,
                BorderBrush=ThemeManager.CardBorder,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14),
                Padding=new Thickness(16),Margin=new Thickness(0,8,0,4)};
        }
    }
}
