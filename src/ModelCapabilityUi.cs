using System;
using System.Windows.Controls;
using System.Windows;
namespace Dafeiyu
{
    public sealed partial class TextProviderEditor
    {
        ComboBox toolSupport,imageSupport,textSupport,audioSupport;
        void AddCapabilityFields()
        {
            var section=new StackPanel();var titleRow=new DockPanel();var reset=LocalizedUi.Button(()=>TextResources.Get("modelSettings.restoreAuto"));
            reset.Foreground=Ui.Blue;reset.Background=System.Windows.Media.Brushes.Transparent;reset.BorderThickness=new Thickness(0);
            reset.MinHeight=26;reset.Padding=new Thickness(4,0,4,0);
            reset.Click+=delegate{foreach(var field in new[]{textSupport,imageSupport,audioSupport,toolSupport})field.SelectedIndex=0;};DockPanel.SetDock(reset,Dock.Right);titleRow.Children.Add(reset);
            var title=LocalizedUi.Text(()=>TextResources.Get("modelSettings.capabilities"),13);title.FontWeight=FontWeights.Bold;title.VerticalAlignment=VerticalAlignment.Center;
            titleRow.Children.Add(title);section.Children.Add(titleRow);
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition());grid.RowDefinitions.Add(new RowDefinition());
            textSupport=CapabilityField("TextModelTextSupport");imageSupport=CapabilityField("TextModelImageSupport");
            audioSupport=CapabilityField("TextModelAudioSupport");toolSupport=CapabilityField("TextModelToolSupport");
            AddFormCell(grid,0,0,()=>TextResources.Get("modelSettings.textSupport"),textSupport);
            AddFormCell(grid,1,0,()=>TextResources.Get("modelCapabilityUi.addCapabilityFields.text.alternativeA"),imageSupport);
            AddFormCell(grid,0,1,()=>TextResources.Get("modelSettings.audioSupport"),audioSupport);
            AddFormCell(grid,1,1,()=>TextResources.Get("modelCapabilityUi.addCapabilityFields.text"),toolSupport);
            section.Children.Add(grid);modelForm.Children.Add(FormSection(section));
        }
        static ComboBox CapabilityField(string name){return new ComboBox{Name=name,MinHeight=33,Padding=new Thickness(6,3,6,3)};}
        static void SetCapabilities(ComboBox field,CapabilitySupport saved,CapabilitySupport detected)
        {
            Func<string[]> labels=delegate {
                string automatic=TextResources.Get("modelCapabilityUi.capabilityField.itemsSource");
                string supported=TextResources.Get("modelCapabilityUi.capabilityField.itemsSource.alternativeA");
                string unsupported=TextResources.Get("modelCapabilityUi.capabilityField.itemsSource.alternativeB");
                if(detected!=CapabilitySupport.Unknown)automatic+=" / "+(detected==CapabilitySupport.Supported?supported:unsupported);
                return new[]{automatic,supported,unsupported};
            };
            field.ItemsSource=labels();LocalizedUi.Options(field,labels);field.SelectedIndex=(int)saved;
        }
        void RefreshCapabilityFields()
        {
            if(toolSupport==null||selected==null)return;
            string id=newModel.Text.Trim();var caps=selected.Capabilities(id);ModelCapabilitySetting server;
            if(!selected.ServerCapabilities.TryGetValue(id,out server))server=new ModelCapabilitySetting();
            SetCapabilities(textSupport,caps.Text,server.Text);SetCapabilities(imageSupport,caps.Images,server.Images);
            SetCapabilities(audioSupport,caps.Audio,server.Audio);SetCapabilities(toolSupport,caps.Tools,server.Tools);
        }
        void SaveCapabilityFields(string id)
        {if(toolSupport==null)return;selected.ModelCapabilities[id]=new ModelCapabilitySetting{Tools=(CapabilitySupport)Math.Max(0,toolSupport.SelectedIndex),Images=(CapabilitySupport)Math.Max(0,imageSupport.SelectedIndex),Text=(CapabilitySupport)Math.Max(0,textSupport.SelectedIndex),Audio=(CapabilitySupport)Math.Max(0,audioSupport.SelectedIndex)};selected.ApplyModelCapabilities(selected.Connection);}
    }
}
