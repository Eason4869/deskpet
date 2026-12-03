using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Dafeiyu
{
    public sealed partial class TextProviderEditor
    {
        bool IsEmptyInitial(TextProviderSettings provider){return emptyInitialIds.Contains(provider.Id)&&String.IsNullOrWhiteSpace(provider.Connection.BaseUrl)&&String.IsNullOrWhiteSpace(provider.Connection.ApiKey)&&provider.Models.Count==0;}
        void UpdateEmptyProviders(){if(providerDetail==null)return;bool empty=drafts.All(IsEmptyInitial);providerDetail.Visibility=empty?Visibility.Collapsed:Visibility.Visible;emptyProviderHint.Visibility=empty?Visibility.Visible:Visibility.Collapsed;}
        UIElement DiscoveryModelRow(string id)
        {
            var row=new DockPanel();var add=GlyphButton(0xE710,()=>(TextResources.Get("modelConfigurationUi.discoveryModelRow.uiIcons")));add.Name="AddDiscoveredModel";add.Tag=id;add.Width=add.Height=add.MinHeight=26;add.Padding=new Thickness(4);add.Margin=new Thickness(6,0,0,0);add.Click+=delegate{OpenModelEditor(id);};DockPanel.SetDock(add,Dock.Right);row.Children.Add(add);var info=new StackPanel();info.Children.Add(Ui.Text(id,12));int capacity=selected.ContextCapacity(id);info.Children.Add(LocalizedUi.Text(()=>(capacity>0?TextResources.Format("modelConfigurationUi.discoveryModelRow.template",capacity.ToString("N0")):TextResources.Get("modelConfigurationUi.discoveryModelRow.text")),10,Ui.Muted));row.Children.Add(info);return row;
        }
        void OpenModelEditor(string id)
        {
            EnsureModelForm();
            updating=true;newModel.IsReadOnly=id!=null;newModel.Text=id??"";
            modelDisplayName.Text=id==null?"":selected.DisplayName(id);RefreshContextField();updating=false;
            var owner=Window.GetWindow(this);var dialog=new Window{Name=N("TextModelDialog"),ShowInTaskbar=false};modelDialog=dialog;
            Ui.Window(dialog,id==null?TextResources.Get("modelConfigurationUi.openModelEditor.window.alternativeA"):TextResources.Get("modelSettings.modelOptions"),580,kind=="text"?650:380);
            if(owner!=null){dialog.Owner=owner;dialog.WindowStartupLocation=WindowStartupLocation.CenterOwner;}
            var body=new DockPanel();var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
            var cancel=LocalizedUi.Button(()=>TextResources.Get("common.cancel"));cancel.Name="CancelModelConfiguration";cancel.IsCancel=true;actions.Children.Add(cancel);
            var save=LocalizedUi.Button(()=>TextResources.Get("modelSettings.applyEdits"),true);save.Name=N("AddTextModel");save.IsDefault=true;save.Margin=new Thickness(8,0,0,0);
            save.Click+=delegate{
                try{ValidateContextCapacity();if(AddModel()){if(AcceptModelOptions!=null)AcceptModelOptions();dialog.DialogResult=true;}else modelDialogNotice.Text=feedback.Text;}
                catch(Exception e){modelDialogNotice.Text=e.Message;}
            };actions.Children.Add(save);DockPanel.SetDock(actions,Dock.Bottom);body.Children.Add(actions);
            modelDialogNotice=Ui.Text("",11,Ui.Brush("#B34F4F"));modelForm.Children.Add(modelDialogNotice);
            var extras=new StackPanel();
            if(AddModelActions!=null){
                AddModelActions(extras,delegate{
                    var provider=selected.Copy();string model=newModel.Text.Trim();provider.Connection.Model=model;
                    if(modelVoice!=null){if(String.IsNullOrWhiteSpace(modelVoice.Text))provider.ModelVoices.Remove(model);else provider.ModelVoices[model]=modelVoice.Text.Trim();}
                    if(!provider.Models.Contains(model))provider.Models.Add(model);return provider;
                },modelDialogNotice);
                modelForm.Children.Add(extras);
            }
            modelForm.Visibility=Visibility.Visible;var scroll=Ui.Scroll(modelForm);body.Children.Add(scroll);DialogUi.ApplyTitled(dialog,body,true);
            try{dialog.ShowDialog();}finally{
                scroll.Content=null;modelForm.Children.Remove(extras);modelForm.Children.Remove(modelDialogNotice);AcceptModelOptions=null;
                modelDialogNotice=null;modelDialog=null;modelForm.Visibility=Visibility.Collapsed;
                updating=true;RefreshModelForm(selected.Connection.Model);updating=false;
            }
        }
    }
}
