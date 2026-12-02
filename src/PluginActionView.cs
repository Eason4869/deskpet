using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    internal static class PluginActionView
    {
        sealed class DeliveryChoice {public AgentTaskState Task;public string Label {get{return String.Join(", ",Task.Changes.Take(2).Select(change=>System.IO.Path.GetFileName(change.Path)).DefaultIfEmpty(Task.Id))+" · "+Task.Status;}}}
        internal static void Show(PetWindow pet,Window owner,ConversationSession session,ConversationQueue queue,string pluginId,string actionId,AgentTaskState delivery=null)
        {
            var settings=pet.ConversationSettings(session);
            if(!settings.AgentEnabled||session.SubscriptionBinding(true)!=null)return;
            var plugin=pet.Plugins.Find(pluginId);
            var action=(plugin==null||!plugin.Enabled||plugin.Manifest==null?new PluginAction[0]:
                plugin.Manifest.DeskPet.actions??new PluginAction[0]).FirstOrDefault(a=>a.id==actionId);
            if(action==null)return;
            var dialog=new Window{Owner=owner};Ui.Window(dialog,action.title,620,560);dialog.MinWidth=420;dialog.MinHeight=360;
            var body=new StackPanel{Margin=new Thickness(24)};body.Children.Add(Ui.Text(action.title,20,Ui.PageInk));body.Children.Add(Ui.Text(settings.Text.Model,12,Ui.Muted));
            var input=Ui.Field("",true);input.MinHeight=120;input.MaxHeight=240;
            input.Name="PluginActionInput";input.IsReadOnly=action.input=="delivery";body.Children.Add(input);
            if(!String.IsNullOrWhiteSpace(action.description))body.Children.Add(Ui.Text(action.description,13,Ui.Muted));
            if(action.input=="request"&&!String.IsNullOrWhiteSpace(action.parameterHint))
                body.Children.Add(Ui.Text(action.parameterHint,12,Ui.Muted));
            PluginActionRequest request=null;var error=Ui.Text("",12,Ui.Muted);
            Action bind=delegate{
                if(delivery!=null&&!session.History.Messages.Any(m=>m.Role=="assistant"&&m.AgentTaskId==delivery.Id))throw new InvalidOperationException("Select a delivery belonging to this conversation.");
                request=PluginActionRuntime.Prepare(pet.Plugins,pluginId,actionId,session.ImageConversationId,settings.AgentWorkspace,input.Text,delivery);
                if(action.input=="delivery")input.Text=request.Input;
            };
            if(action.input=="delivery"&&delivery==null){
                var records=session.History.Messages.Where(m=>m.Role=="assistant"&&m.ChangeSummary!=null).Select(m=>m.ChangeSummary.ToTask()).Where(t=>t.Status=="complete").Select(t=>new DeliveryChoice{Task=t}).ToArray();
                var picker=new ComboBox{Name="PluginDeliveryPicker",ItemsSource=records,DisplayMemberPath="Label",Margin=new Thickness(0,12,0,12)};picker.SelectionChanged+=delegate{var choice=picker.SelectedItem as DeliveryChoice;delivery=choice==null?null:choice.Task;request=null;input.Clear();error.Text="";if(delivery!=null)try{bind();}catch(Exception e){error.Text=e.Message;}};body.Children.Insert(2,picker);
            }else try{bind();}catch(Exception e){error.Text=e.Message;}
            body.Children.Add(Ui.Text(String.Join(", ",action.tools??new string[0]),12,Ui.Muted));body.Children.Add(error);
            var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0)};buttons.Children.Add(PluginListPanel.Button("cancel",()=>dialog.Close()));
            buttons.Children.Add(PluginListPanel.Button("run",delegate{try{if(request==null)throw new InvalidOperationException("Select an action input first.");InstalledPlugin activePlugin;PluginActionRuntime.Resolve(request,session.ImageConversationId,settings.AgentWorkspace,out activePlugin);if(action.input=="request")request.Input=input.Text;queue.Enqueue(action.title,null,false,request);dialog.Close();}catch(Exception e){error.Text=e.Message;}}));body.Children.Add(buttons);DialogUi.Apply(dialog,Ui.Scroll(body));dialog.ShowDialog();
        }
    }
    public sealed partial class ConversationSession
    {
        internal void RevokePluginRequest()
        {
            lock(gate){if(active==null||active.PluginRequest==null)return;try{InstalledPlugin ignored;PluginActionRuntime.Resolve(active.PluginRequest,ImageConversationId,active.Snapshot.AgentWorkspace,out ignored);}catch(InvalidOperationException){active.Cancel.Cancel();}}
        }
    }
}
