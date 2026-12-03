using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
namespace Dafeiyu
{
    public sealed class ProviderPickerWindow : Window
    {
        public ServicePreset SelectedProvider {get;private set;}
        public ImageServicePreset SelectedImageProvider {get;private set;}
        readonly StackPanel results=new StackPanel();
        readonly TextBox search;
        readonly List<ServicePreset> catalog=new List<ServicePreset>();
        readonly Dictionary<ServicePreset,ImageServicePreset> images=new Dictionary<ServicePreset,ImageServicePreset>();
        public ProviderPickerWindow(Window owner,string kind="text")
        {
            LocalizedUi.Window(this,()=>TextResources.Get("providerPickerWindow.providerPickerWindow.window"),660,710);
            MinWidth=400;MaxHeight=SystemParameters.WorkArea.Height-36;Owner=owner;ShowInTaskbar=false;
            WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
            var layout=new DockPanel{Margin=new Thickness(20)};
            var header=new StackPanel();
            var title=LocalizedUi.Text(()=>TextResources.Get("providerPickerWindow.providerPickerWindow.text"),18);title.FontWeight=FontWeights.SemiBold;header.Children.Add(title);
            search=Ui.Field();search.Name="ProviderPresetSearch";search.BorderThickness=new Thickness(0);search.MinHeight=34;search.Padding=new Thickness(0,6,22,6);search.Background=System.Windows.Media.Brushes.Transparent;
            LocalizedUi.Set(search,"ToolTip",()=>TextResources.Get("modelSettings.searchProviders"));
            var searchGrid=new Grid();searchGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(27)});searchGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var glyph=new TextBlock{Text="\uE721",FontFamily=new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=14,Foreground=Ui.Muted,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};searchGrid.Children.Add(glyph);
            Grid.SetColumn(search,1);searchGrid.Children.Add(search);
            var placeholder=LocalizedUi.Text(()=>TextResources.Get("modelSettings.searchProviders"),12,Ui.Muted);placeholder.IsHitTestVisible=false;placeholder.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(placeholder,1);searchGrid.Children.Add(placeholder);
            search.TextChanged+=delegate{placeholder.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;};
            header.Children.Add(new Border{Child=searchGrid,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),BorderBrush=Ui.Line,Background=ThemeManager.Surface,Margin=new Thickness(0,15,0,14)});
            DockPanel.SetDock(header,Dock.Top);layout.Children.Add(header);
            var cancel=LocalizedUi.Button(()=>TextResources.Get("common.cancel"));cancel.IsCancel=true;cancel.HorizontalAlignment=HorizontalAlignment.Right;cancel.Margin=new Thickness(0,12,0,0);cancel.Click+=delegate{DialogResult=false;};
            DockPanel.SetDock(cancel,Dock.Bottom);layout.Children.Add(cancel);
            catalog.AddRange(ServicePresets.Subscriptions());
            if(kind=="image"){
                foreach(var image in ImageServicePresets.All){
                    var item=new ServicePreset(image.Name,image.BaseUrl,image.Model,image.Protocol,image.Notes){Id=image.Id,BrandId=image.Id};
                    if(image.Id=="grok")item.BrandId="grok";
                    catalog.Add(item);images[item]=image;
                }
            }else catalog.AddRange(ServicePresets.For(kind));
            layout.Children.Add(Ui.Scroll(results));
            search.TextChanged+=delegate{Render();};Render();DialogUi.Apply(this,layout);
            Loaded+=delegate{search.Focus();};
        }
        void Render()
        {
            results.Children.Clear();string query=search.Text.Trim();
            var filtered=catalog.Where(p=>query.Length==0||(p.Name+" "+p.Protocol+" "+p.BrandId).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToList();
            foreach(string group in new[]{"subscription","api","local"}){
                var matches=filtered.Where(p=>p.Group==group).ToList();if(matches.Count==0)continue;
                var heading=LocalizedUi.Text(()=>group=="subscription"?TextResources.Get("modelSettings.subscriptions"):group=="local"?TextResources.Get("modelSettings.localServices"):TextResources.Get("modelSettings.apiProviders"),13);
                heading.FontWeight=FontWeights.SemiBold;heading.Margin=new Thickness(0,results.Children.Count>0?15:0,0,8);results.Children.Add(heading);
                if(group=="subscription"){
                    AddTiles(matches.Where(p=>p.Protocol=="codex-oauth"||p.Protocol=="copilot-cli").ToList(),true,TextResources.Get("modelSettings.accountAuthorization"));
                    AddTiles(matches.Where(p=>p.Protocol!="codex-oauth"&&p.Protocol!="copilot-cli").ToList(),true,TextResources.Get("modelSettings.officialCli"));
                }else AddTiles(matches,false,"");
            }
            if(results.Children.Count==0)results.Children.Add(LocalizedUi.Text(()=>TextResources.Get("modelSettings.noProviders"),12,Ui.Muted));
        }
        void AddTiles(IList<ServicePreset> items,bool account,string method)
        {
            if(items.Count==0)return;
            if(account){var label=Ui.Text(method,11,Ui.Muted);label.Margin=new Thickness(0,4,0,5);results.Children.Add(label);}
            var choices=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Stretch};
            foreach(var preset in items){
                var content=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
                content.Children.Add(ProviderLogo.Create(preset.Url,preset.Name,32,preset.BrandId));
                var label=Ui.Text(preset.Name,12);label.TextWrapping=TextWrapping.Wrap;label.TextAlignment=TextAlignment.Center;label.MaxWidth=128;label.Margin=new Thickness(0,5,0,0);content.Children.Add(label);
                UIElement tile=content;
                if(account){
                    var row=new DockPanel{Margin=new Thickness(3),LastChildFill=true};
                    var mark=ProviderLogo.Create(preset.Url,preset.Name,32,preset.BrandId);mark.Margin=new Thickness(0,0,10,0);DockPanel.SetDock(mark,Dock.Left);row.Children.Add(mark);
                    var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                    var name=Ui.Text(preset.Name,12);name.FontWeight=FontWeights.SemiBold;labels.Children.Add(name);
                    var caption=Ui.Text(preset.Protocol=="codex-oauth"?"ChatGPT OAuth":preset.Protocol=="copilot-cli"?"GitHub OAuth":"CLI · ACP",10,Ui.Muted);caption.Margin=new Thickness(0,3,0,0);labels.Children.Add(caption);row.Children.Add(labels);tile=row;
                }
                var choice=Ui.Button("");choice.Name="ChooseProvider_"+Identifier(preset.Id.Length>0?preset.Id:preset.Name);
                choice.Content=tile;choice.Width=account?280:136;choice.MinHeight=account?56:74;choice.Margin=new Thickness(3);choice.Padding=new Thickness(5);choice.ToolTip=preset.Name;
                choice.Click+=delegate{SelectedProvider=preset;ImageServicePreset image;if(images.TryGetValue(preset,out image))SelectedImageProvider=image;DialogResult=true;};
                choices.Children.Add(choice);
            }
            results.Children.Add(choices);
        }
        static string Identifier(string value){return new string(value.Select(c=>Char.IsLetterOrDigit(c)?c:'_').ToArray());}
    }
}
