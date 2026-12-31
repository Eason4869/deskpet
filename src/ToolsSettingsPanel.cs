using System;
using System.Windows;
using System.Windows.Controls;
namespace Dafeiyu
{
    internal sealed class ToolsSettingsPanel : Grid,IDisposable
    {
        readonly PetWindow pet;readonly SettingsPageHeader header;readonly ContentControl body=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        WebSearchSettingsPanel web;ComputerUseSettingsPanel computerUse;ImChannelSettingsPanel channels;
        UIElement webPage,computerUsePage,channelPage;
        FrameworkElement webFooter,computerUseFooter;
        internal event Action SelectionChanged;
        internal int SelectedSection{get{return header.SelectedIndex==2?2:header.SelectedIndex==1?1:0;}}
        internal bool HasUnsavedChanges{get{return web!=null&&web.HasUnsavedChanges||computerUse!=null&&computerUse.HasUnsavedChanges||channels!=null&&channels.HasUnsavedChanges;}}
        internal ToolsSettingsPanel(PetWindow pet)
        {
            this.pet=pet;Name="ToolsSettingsPanel";Margin=new Thickness(24,22,24,20);RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});RowDefinitions.Add(new RowDefinition());
            header=new SettingsPageHeader(()=>TextResources.Get("settingsLayout.toolsTitle"),()=>TextResources.Get("extensions.settingsToolsDescription"),()=>new[]{TextResources.Get("webSearch.title"),TextResources.Get("computerUse.title"),TextResources.Get("settingsLayout.channelsTab")},new[]{"ToolsWebSearchTab","ToolsComputerUseTab","ToolsChannelsTab"}){Margin=new Thickness(0,0,0,28)};
            Children.Add(header);Grid.SetRow(body,1);Children.Add(body);header.SelectionChanged+=index=>{Show(index);if(SelectionChanged!=null)SelectionChanged();};SelectSection(0);
        }
        void Show(int index)
        {
            if(index==0){if(web==null){web=new WebSearchSettingsPanel(pet,false);var surface=new DockPanel();webFooter=web.DetachSaveFooter();DockPanel.SetDock(webFooter,Dock.Bottom);surface.Children.Add(webFooter);surface.Children.Add(SettingsSurface.Scroll(web));webPage=surface;}body.Content=webPage;}
            else if(index==1){if(computerUse==null){computerUse=new ComputerUseSettingsPanel(pet);var surface=new DockPanel();computerUseFooter=computerUse.DetachSaveFooter();DockPanel.SetDock(computerUseFooter,Dock.Bottom);surface.Children.Add(computerUseFooter);surface.Children.Add(SettingsSurface.Scroll(computerUse));computerUsePage=surface;}body.Content=computerUsePage;}
            else {if(channels==null){channels=new ImChannelSettingsPanel(pet){Margin=new Thickness(0,22,0,20)};channelPage=SettingsSurface.Scroll(channels);}body.Content=channelPage;}
            SettingsSurface.SetFixedFooter(this,index==0?webFooter:index==1?computerUseFooter:null);
        }
        internal void SelectSection(int index){header.Select(index==2?2:index==1?1:0);}
        public void Dispose(){if(channels!=null)channels.Dispose();}
    }
}
