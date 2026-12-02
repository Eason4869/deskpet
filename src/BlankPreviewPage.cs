using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
namespace Dafeiyu
{
    internal sealed class BlankPreviewPage:DockPanel
    {
        internal BlankPreviewPage(Action<string> browse,Action file,Action terminal,Action chat,Action changes)
        {
            Name="BlankPreviewPage";Background=Ui.Brush("#F8F9FB");
            var searchBox=new Grid{Margin=new Thickness(16,14,16,16)};
            var search=Ui.Field();search.Margin=new Thickness(0);search.Name="NewTabAddress";
            LocalizedUi.Set(search,"ToolTip",()=>(TextResources.Get("blankPreviewPage.blankPreviewPage.searchToolTip")));
            search.Height=search.MinHeight=40;search.FontSize=13;search.Padding=new Thickness(14,0,14,0);search.VerticalContentAlignment=VerticalAlignment.Center;
            search.Template=(ControlTemplate)ThemeManager.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TextBox'><Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='12'><ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center'/></Border></ControlTemplate>");
            var hintAddress=LocalizedUi.InlineText(()=>(TextResources.Get("blankPreviewPage.blankPreviewPage.inlineText")),13,AgentUi.Muted);
            hintAddress.Name="NewTabAddressPlaceholder";
            searchBox.Children.Add(search);searchBox.Children.Add(hintAddress);
            Ui.AlignFieldPlaceholder(searchBox,search,hintAddress);
            search.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Enter&&!String.IsNullOrWhiteSpace(search.Text)){e.Handled=true;browse(search.Text);}};
            DockPanel.SetDock(searchBox,Dock.Top);Children.Add(searchBox);
            var content=new StackPanel{Margin=new Thickness(24,18,24,24)};var heading=LocalizedUi.Text(()=>(TextResources.Get("blankPreviewPage.blankPreviewPage.text")),15,AgentUi.Ink);heading.FontWeight=FontWeights.SemiBold;heading.Margin=new Thickness(0,0,0,14);content.Children.Add(heading);var tools=new UniformGrid{Columns=2};tools.Children.Add(Tool(()=>(TextResources.Get("blankPreviewPage.blankPreviewPage.tool")),TextResources.Get("blankPreviewPage.blankPreviewPage.tool.alternativeA"),"file","NewTabChanges",changes));tools.Children.Add(Tool(()=>(TextResources.Get("blankPreviewPage.blankPreviewPage.tool.alternativeB")),TextResources.Get("blankPreviewPage.blankPreviewPage.tool.alternativeC"),"terminal","NewTabTerminal",terminal));tools.Children.Add(Tool(()=>(TextResources.Get("blankPreviewPage.blankPreviewPage.tool.alternativeD")),TextResources.Get("blankPreviewPage.blankPreviewPage.tool.alternativeE"),"folder","NewTabFile",file));tools.Children.Add(Tool(()=>(TextResources.Get("blankPreviewPage.blankPreviewPage.tool.alternativeF")),TextResources.Get("blankPreviewPage.blankPreviewPage.tool.alternativeG"),"chat","NewTabSideChat",chat));tools.Children.Add(Tool(()=>(TextResources.Get("blankPreviewPage.blankPreviewPage.tool.alternativeH")),TextResources.Get("blankPreviewPage.blankPreviewPage.tool.alternativeI"),"globe","NewTabBrowser",()=>browse(null)));content.Children.Add(tools);var hint=LocalizedUi.Text(()=>(TextResources.Get("blankPreviewPage.blankPreviewPage.text.alternativeA")),12,AgentUi.Muted);hint.Margin=new Thickness(4,20,4,0);content.Children.Add(hint);Children.Add(Ui.Scroll(content));SizeChanged+=delegate{tools.Columns=ActualWidth<560?1:2;};
        }
        static Button Tool(string title,string detail,string icon,string name,Action action){var row=new DockPanel();var image=UiIcons.Image(icon,AgentUi.Muted);image.Width=image.Height=19;image.VerticalAlignment=VerticalAlignment.Center;image.Margin=new Thickness(0,0,12,0);DockPanel.SetDock(image,Dock.Left);row.Children.Add(image);var text=new StackPanel();text.Children.Add(Ui.Text(title,13,AgentUi.Ink));text.Children.Add(Ui.Text(detail,11,AgentUi.Muted));row.Children.Add(text);var button=Ui.Button("");button.Name=name;button.Content=row;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Margin=new Thickness(0,0,10,10);button.Padding=new Thickness(14,12,14,12);button.Click+=delegate{action();};return button;}
static Button Tool(System.Func<string> title,string detail,string icon,string name,Action action){return LocalizedUi.With(Tool(title(),detail,icon,name,action),"Content",title);}    }
}
