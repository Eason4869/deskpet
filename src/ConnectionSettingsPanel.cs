using System;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Dafeiyu
{
    public sealed class ConnectionSettingsPanel : Grid
    {
        readonly PetWindow pet;TextProviderEditor text,recognition,synthesis,live;
        ImageGenerationSettings images;
        string draftVoiceMode;readonly TextBlock notice;readonly ContentControl page=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,ClipToBounds=true};readonly UIElement[] sections;
        int currentSection;StackPanel changeActions;
        internal int SpeechTestRevision {get;private set;}
        internal bool SpeechTestSucceeded {get;private set;}
        int speechTestGeneration;
        public bool HasUnsavedChanges
        {
            get{return accountsChanged || subscriptionRemovals.Count>0 || (images!=null&&images.HasUnsavedChanges) ||
                new[]{text,recognition,synthesis,live}.Any(editor=>editor!=null&&editor.HasDraftChanges()) ||
                (draftVoiceMode!=null && draftVoiceMode!=pet.Settings.VoiceMode);}
        }
        void RefreshChangeActions()
        {
            if(changeActions!=null)changeActions.Visibility=HasUnsavedChanges?Visibility.Visible:Visibility.Collapsed;
        }
        public ConnectionSettingsPanel(PetWindow companion,int initialSection=0)
        {
            SettingsConstructionTrace.Mark("panel.ctor.enter");
            pet=companion;Margin=new Thickness(24,22,24,20);RowDefinitions.Add(new RowDefinition());RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Children.Add(page);
            foreach(var account in pet.Settings.TextProviders.Where(p=>IsAccount(p.Connection)))accounts[account.Id]=TextProviderEditor.SharedProviderWithoutModels(account);
            sections=new UIElement[5];SettingsConstructionTrace.Mark("panel.section.before");ShowSection(initialSection);SettingsConstructionTrace.Mark("panel.section.after");
            var footer=new StackPanel{Margin=new Thickness(0,10,0,0)};
            changeActions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            var undo=LocalizedUi.Button(()=>TextResources.Get("agentChangeSummaryCard.refresh.agentUiNav.alternativeB"));undo.Name="UndoConnections";
            undo.Click+=delegate{DiscardChanges();};changeActions.Children.Add(undo);
            var save=LocalizedUi.Button(()=>TextResources.Get("connectionSettingsPanel.connectionSettingsPanel.text.alternativeI"),true);
            save.Name="SaveConnections";save.Margin=new Thickness(8,0,0,0);save.Click+=async delegate{await SaveAsync();};changeActions.Children.Add(save);
            footer.Children.Add(changeActions);notice=Ui.Text("",11,Ui.Muted);notice.Name="ConnectionNotice";footer.Children.Add(notice);
            Grid.SetRow(footer,1);Children.Add(footer);RefreshChangeActions();SettingsConstructionTrace.Mark("panel.ctor.done");
            SettingsSurface.SetFixedFooter(this,footer);
        }
        void DiscardChanges()
        {
            DisposeImageGeneration();Array.Clear(sections,0,sections.Length);Array.Clear(sectionScrolls,0,sectionScrolls.Length);
            text=recognition=synthesis=live=null;images=null;draftVoiceMode=null;accounts.Clear();removedAccounts.Clear();editedAccounts.Clear();accountsChanged=false;
            subscriptionRemovals.Clear();
            foreach(var account in pet.Settings.TextProviders.Where(p=>IsAccount(p.Connection)))accounts[account.Id]=TextProviderEditor.SharedProviderWithoutModels(account);
            ShowSection(currentSection);notice.Text="";RefreshChangeActions();
        }
        readonly HashSet<string> removedAccounts=new HashSet<string>();
        readonly HashSet<string> editedAccounts=new HashSet<string>();
        readonly Dictionary<string,TextProviderSettings> accounts=new Dictionary<string,TextProviderSettings>();
        readonly List<SubscriptionRemoval> subscriptionRemovals=new List<SubscriptionRemoval>();
        bool accountsChanged;
        sealed class SubscriptionRemoval
        {
            internal readonly TextProviderSettings Provider;
            internal readonly AuthorizationAccount Account;
            internal readonly HashSet<string> ProviderIds=new HashSet<string>(StringComparer.Ordinal);
            internal string Protocol {get{return Provider.Connection.Protocol;}}
            internal SubscriptionRemoval(TextProviderSettings provider,AuthorizationAccount account)
            {
                Provider=provider.Copy();Account=account;
                AuthorizationAccounts.Bind(Provider,account);
            }
        }
        bool ConfirmSubscriptionRemoval(TextProviderSettings provider,string title,string description)
        {
            var account=String.IsNullOrEmpty(provider.Connection.OAuthRegistrationId)?null:
                AuthorizationAccounts.Default.Accounts(provider).FirstOrDefault(entry=>AuthorizationAccounts.IsBound(provider,entry));
            if(account!=null)description+=Environment.NewLine+Environment.NewLine+TextResources.Format("modelSettings.disconnectSubscriptionOnSave",account.Label);
            if(!PermissionChangeDialog.Confirm(Window.GetWindow(this),title,description))return false;
            if(account!=null){
                var pending=subscriptionRemovals.Find(item=>item.Protocol==provider.Connection.Protocol && item.Account.ProviderId==account.ProviderId && item.Account.Id==account.Id);
                if(pending==null){pending=new SubscriptionRemoval(provider,account);subscriptionRemovals.Add(pending);}
                pending.ProviderIds.Add(String.IsNullOrEmpty(provider.Connection.AccountProviderId)?provider.Id:provider.Connection.AccountProviderId);
            }
            return true;
        }
        static void ApplySubscriptionRemovals(PetSettings target,SubscriptionRemoval[] submitted,ICollection<SubscriptionRemoval> ready)
        {
            ready.Clear();
            foreach(var item in submitted){
                if(AuthorizationAccounts.HasBindingOutsideRemoval(target,item.Protocol,item.Account,item.ProviderIds))continue;
                AuthorizationAccounts.RemoveBindings(target,item.Protocol,item.Account);
                ready.Add(item);
            }
        }
        void RefreshCachedSubscriptionBindings(ICollection<SubscriptionRemoval> ready)
        {
            foreach(var item in ready)
                foreach(var cached in accounts.Values)AuthorizationAccounts.RemoveBinding(cached,item.Protocol,item.Account);
            if(images!=null && ready.Count>0)images.SetSharedAccounts(accounts.Values);
        }
        async Task<bool> CompleteSubscriptionRemovalsAsync(SubscriptionRemoval[] submitted,ICollection<SubscriptionRemoval> ready,
            string successNotice,bool synchronous)
        {
            bool completed=true;
            var notices=new List<string>();
            foreach(var item in submitted){
                if(ready.Contains(item)){
                    bool confirmed;
                    try{
                        var operation=AuthorizationAccounts.Default.DisconnectAsync(item.Provider,item.Account.Id,System.Threading.CancellationToken.None);
                        confirmed=synchronous?operation.GetAwaiter().GetResult():await operation;
                    }catch(Exception){
                        completed=false;
                        notices.Add(TextResources.Format("modelSettings.subscriptionDisconnectFailed",item.Account.Label));
                        continue;
                    }
                    pet.RefreshSubscriptionRemoval(item.Protocol,item.Account);
                    if(!confirmed)notices.Add(AuthorizationAccounts.LocalDisconnectNotice(item.Protocol));
                }
                subscriptionRemovals.Remove(item);
            }
            RefreshChangeActions();
            notice.Text=notices.Count>0?String.Join(Environment.NewLine,notices.Distinct()):successNotice;
            return completed;
        }
        void UpdateSharedAccount(TextProviderEditor source,TextProviderSettings account,bool remove)
        {
            if(!String.IsNullOrEmpty(account.Connection.AccountProviderId) && account.Connection.AccountProviderId!=account.Id){
                account=account.Copy();account.Id=account.Connection.AccountProviderId;
            }
            var shared=TextProviderEditor.SharedProviderWithoutModels(account);
            if(remove){
                accounts.Remove(shared.Id);removedAccounts.Add(shared.Id);editedAccounts.Remove(shared.Id);
            }else{
                TextProviderSettings current;
                if(accounts.TryGetValue(shared.Id,out current) &&
                    TextProviderEditor.AccountFingerprint(current)==TextProviderEditor.AccountFingerprint(shared))return;
                accounts[shared.Id]=shared;removedAccounts.Remove(shared.Id);editedAccounts.Add(shared.Id);
            }
            accountsChanged=true;
            foreach(var editor in new[]{text,recognition,synthesis,live})
                if(editor!=null && editor!=source)editor.SyncSharedAccount(shared,remove);
            if(images!=null)images.SetSharedAccounts(accounts.Values);RefreshChangeActions();
        }
        TextProviderSettings CreateImageAccount(ServicePreset preset)
        {
            EnsureSection(0);var account=text.CreateProviderDraft(preset);
            if(account!=null)UpdateSharedAccount(null,account,false);
            return account;
        }
        void EnsureSection(int index)
        {
            if(index<0 || index>=sections.Length)throw new ArgumentOutOfRangeException("index");
            if(sections[index]!=null)return;
            if(index==0){text=new TextProviderEditor(pet.Settings);text.SaveConnectionAsync=SaveTextConnectionAsync;text.ModelsRefreshed=pet.RefreshObservationModels;var textSection=new StackPanel();textSection.Children.Add(text);sections[index]=textSection;}
            else if(index==1){recognition=new TextProviderEditor(pet.Settings,"asr");sections[index]=recognition;}
            else if(index==2){CreateSpeechEditor();sections[index]=synthesis;}
            else if(index==3){CreateLiveEditor();sections[index]=live;}
            else{images=new ImageGenerationSettings(pet);images.DraftChanged+=RefreshChangeActions;images.CreateSharedAccount=CreateImageAccount;
                images.EditSharedAccount=account=>{EnsureSection(0);var draft=account.Copy();if(text.EditConnection(draft))UpdateSharedAccount(null,draft,false);};
                images.RemoveSharedAccount=account=>{EnsureSection(0);UpdateSharedAccount(null,account,true);};images.SetSharedAccounts(accounts.Values);sections[index]=images;}
            var editor=index==0?text:index==1?recognition:index==2?synthesis:index==3?live:null;
            if(editor!=null){
                foreach(var account in accounts.Values)editor.SyncSharedAccount(account,false);
                editor.ReuseSubscriptionAccountAsync=(owner,provider)=>BindAvailableSubscriptionAsync(pet,owner,provider);
                editor.SaveSubscriptionAccountAsync=async (owner,provider,account)=>{
                    string protocol=provider.Connection.Protocol;
                    string sharedId=provider.Connection.AccountProviderId??provider.Id;
                    var saved=pet.Settings.TextProviders.Find(item=>item.Id==sharedId && item.Connection.Protocol==protocol);
                    if(saved!=null && AuthorizationAccounts.IsBound(provider,account) && !AuthorizationAccounts.IsBound(saved,account))
                        await PersistSubscriptionBindingAsync(pet,owner,protocol,account,saved.Id);
                    await BindAuthorizedSubscriptionAsync(pet,owner,protocol,account,provider);
                };
                editor.DisconnectSubscriptionAccountAsync=(owner,provider,account,token)=>DisconnectSubscriptionAsync(pet,owner,provider,account,token);
                editor.ConfirmSubscriptionRemoval=ConfirmSubscriptionRemoval;
                editor.SharedAccountChanged=(account,remove)=>UpdateSharedAccount(editor,account,remove);editor.Changed+=RefreshChangeActions;
            }
        }
        void CreateSpeechEditor()
        {
            synthesis=new TextProviderEditor(pet.Settings,"speech");
            synthesis.AddModelActions=(fields,read,status)=>{
                var test=LocalizedUi.Button(()=>TextResources.Get("connectionSettingsPanel.connectionSettingsPanel.text.alternativeE"),true);
                test.Name="PreviewSpeech";test.IsEnabled=pet.GuideAllowsMediaPreview("speech");test.Click+=async delegate{
                    if(pet.DialogueBusy){status.Text=TextResources.Get("connectionSettingsPanel.connectionSettingsPanel.notice.alternativeA");return;}
                    test.IsEnabled=false;int generation=++speechTestGeneration;SpeechTestSucceeded=false;
                    try{
                        if(!await pet.BeginGuideMediaPreviewAsync("speech") || generation!=speechTestGeneration)return;
                        var provider=read();var draft=pet.Settings.Copy();draft.UseCloudVoice=provider.Connection.Protocol!="system-speech";
                        draft.ApplyProviders("speech",new List<TextProviderSettings>{provider},provider.Id,provider.Connection.Copy());
                        bool succeeded=await pet.Conversation.PreviewSpeechAsync(draft,pet.Skin.Name);
                        status.Text=pet.Conversation.LastNotice;SpeechTestSucceeded=generation==speechTestGeneration&&succeeded;
                    }catch(Exception e){status.Text=e.Message;}finally{SpeechTestRevision++;test.IsEnabled=true;}
                };
                var row=new WrapPanel{Margin=new Thickness(0,12,0,0)};row.Children.Add(test);
                var stop=LocalizedUi.Button(()=>TextResources.Get("connectionSettingsPanel.connectionSettingsPanel.text.alternativeF"));
                stop.Name="StopPreviewSpeech";stop.Click+=delegate{speechTestGeneration++;SpeechTestSucceeded=false;pet.StopReplySpeech();};row.Children.Add(stop);fields.Children.Add(row);
            };
        }
        void CreateLiveEditor()
        {
            live=new TextProviderEditor(pet.Settings,"live");draftVoiceMode=pet.Settings.VoiceMode;
            live.AddModelActions=(fields,read,status)=>{
                Func<string[]> labels=()=>new[]{TextResources.Get("connectionSettingsPanel.connectionSettingsPanel.itemsSource"),TextResources.Get("connectionSettingsPanel.connectionSettingsPanel.itemsSource.alternativeA")};
                var modes=LocalizedUi.Options(new ComboBox{Name="VoiceMode",ItemsSource=labels(),SelectedIndex=draftVoiceMode=="live"?1:0,MinHeight=34},labels);
                LocalizedUi.Label(fields,()=>TextResources.Get("connectionSettingsPanel.connectionSettingsPanel.text.alternativeD"),modes);
                live.AcceptModelOptions=delegate{draftVoiceMode=modes.SelectedIndex==1?"live":"pipeline";RefreshChangeActions();};
                var test=LocalizedUi.Button(()=>TextResources.Get("modelSettings.test"));test.Name="PreviewLive";test.IsEnabled=pet.GuideAllowsMediaPreview("live");test.HorizontalAlignment=HorizontalAlignment.Left;
                test.Margin=new Thickness(0,12,0,0);test.Click+=async delegate{
                    if(pet.DialogueBusy){status.Text=TextResources.Get("connectionSettingsPanel.connectionSettingsPanel.notice.alternativeB");return;}
                    test.IsEnabled=false;
                    try{
                        if(!await pet.BeginGuideMediaPreviewAsync("live"))return;var provider=read();var draft=pet.Settings.Copy();draft.ApplyProviders("live",new List<TextProviderSettings>{provider},provider.Id,provider.Connection.Copy());
                        await pet.Live.StartAsync(draft,draft.SystemPrompt.Replace("{pet_name}",pet.Skin.Name));await pet.Live.StopAsync();
                        status.Text=TextResources.Get("codexOAuth.probeOK");
                    }catch(Exception e){status.Text=e.Message;}finally{test.IsEnabled=true;}
                };fields.Children.Add(test);
            };
        }
        readonly ScrollViewer[] sectionScrolls=new ScrollViewer[5];
        public void ShowSection(int index)
        {
            currentSection=index;EnsureSection(index);
            if(sectionScrolls[index]==null){sectionScrolls[index]=SettingsSurface.Scroll(sections[index]);sectionScrolls[index].MaxWidth=Double.PositiveInfinity;}
            if(!ReferenceEquals(page.Content,sectionScrolls[index]))page.Content=sectionScrolls[index];
        }
        internal void DisposeImageGeneration(){if(images!=null)images.Dispose();foreach(var editor in new[]{text,recognition,synthesis,live})if(editor!=null)editor.DisposeCodexDrafts();}
        public void RefreshTextProviders()
        {
            var changedAccounts=new List<TextProviderSettings>();
            foreach(var provider in pet.Settings.TextProviders.Where(p=>IsAccount(p.Connection))){
                if(removedAccounts.Contains(provider.Id))continue;
                TextProviderSettings cached;
                if(!accounts.TryGetValue(provider.Id,out cached)){
                    cached=TextProviderEditor.SharedProviderWithoutModels(provider);
                    accounts.Add(provider.Id,cached);
                }else{
                    if(cached.Connection.Protocol!=provider.Connection.Protocol || AuthorizationAccounts.SameBinding(cached.Connection,provider.Connection))continue;
                    if(editedAccounts.Contains(provider.Id) && !String.IsNullOrEmpty(cached.Connection.OAuthRegistrationId))continue;
                    AuthorizationAccounts.CopyBinding(cached.Connection,provider.Connection);
                }
                changedAccounts.Add(cached);
            }
            if(changedAccounts.Count>0){
                RefreshCreatedEditors();
                foreach(var editor in new[]{recognition,synthesis,live})
                    if(editor!=null)foreach(var account in changedAccounts)editor.SyncSharedAccount(account,false);
                if(images!=null)images.SetSharedAccounts(accounts.Values);
            }else if(text!=null)text.RefreshSaved(pet.Settings);
            RefreshChangeActions();
        }
        internal void RemoveDraftSubscriptionBinding(string protocol,AuthorizationAccount account)
        {
            bool changed=false;
            foreach(var cached in accounts.Values)changed|=AuthorizationAccounts.RemoveBinding(cached,protocol,account);
            if(changed && images!=null)images.SetSharedAccounts(accounts.Values);
            foreach(var editor in new[]{text,recognition,synthesis,live})
                if(editor!=null)editor.RemoveDraftSubscriptionBinding(protocol,account);
        }
        public void ExpandTextConnection(){EnsureSection(0);text.ExpandConnection();}
        public void ExpandConnectionFor(string name){if(name.StartsWith("TextService")){EnsureSection(0);text.ExpandConnection();}else if(name.StartsWith("Transcription")){EnsureSection(1);recognition.ExpandConnection();}else if(name.StartsWith("Speech") && name!="SpeechVoice"){EnsureSection(2);synthesis.ExpandConnection();}else if(name.StartsWith("LiveService")){EnsureSection(3);live.ExpandConnection();}}
        Task<bool> SaveTextConnectionAsync(){return pet.RunSettingsEditAsync(this,()=>SaveTextConnectionCoreAsync(change=>pet.PersistSettingsAsync(change)),"connection");}
        async Task<bool> SaveTextConnectionCoreAsync(Func<Action<PetSettings>,Task<bool>> commit)
        {
            try{
                var selected=text.ReadConnectionProvider();ValidateAddress(selected.Connection,ApiClient.ChatPath(selected.Connection));
                bool saved=await commit(target=>{
                    var previous=target.TextProviders.Find(p=>p.Id==selected.Id);var provider=previous==null?new TextProviderSettings{Id=selected.Id}:previous.Copy();
                    string model=provider.Connection.Model;provider.Name=selected.Name;provider.BrandId=selected.BrandId;provider.Connection=selected.Connection.Copy();provider.Connection.Model=model;
                    if(previous==null)target.TextProviders.Add(provider);else target.TextProviders[target.TextProviders.IndexOf(previous)]=provider;
                    target.ActiveTextProviderId=provider.Id;target.Text=provider.Connection.Copy();target.Text.ThinkingStrength=target.ThinkingStrength;
                });
                if(!saved){notice.Text=pet.Notice;return false;}text.ConnectionSaved(pet.Settings);pet.RefreshChatAppearance();
                notice.Text=TextResources.Get("connectionSettingsPanel.saveTextConnection.noticeStringIsNullOrEmpty");return true;
            }catch(Exception e){ShowError(e);return false;}
        }
        public void RefreshPersonaVoices(){RefreshCreatedEditors();}
        // Synchronous entry remains for the compatibility host and existing automation.
        public bool Save(){return SaveCoreAsync(change=>Task.FromResult(pet.CommitSettingsNow(change)),true).GetAwaiter().GetResult();}
        public Task<bool> SaveAsync(){return pet.RunSettingsEditAsync(this,()=>SaveCoreAsync(change=>pet.PersistSettingsAsync(change)));}
        async Task<bool> SaveCoreAsync(Func<Action<PetSettings>,Task<bool>> commit,bool synchronous=false)
        {
            try
            {
                Action imageAcknowledge=null;Action<PetSettings> imageChange=images!=null&&images.HasUnsavedChanges?images.PrepareSave(out imageAcknowledge):null;
                var nextProviders=text==null?pet.Settings.TextProviders.Select(p=>p.Copy()).ToList():text.ReadProviders();
                if(accountsChanged){
                    nextProviders.RemoveAll(p=>IsAccount(p.Connection)&&!accounts.ContainsKey(p.Id));
                    foreach(var id in editedAccounts){
                        var account=accounts[id];var canonical=nextProviders.Find(p=>p.Id==id);
                        if(canonical==null)nextProviders.Add(account.Copy());
                        else{canonical.Name=account.Name;TextProviderEditor.CopySharedAuthentication(account,canonical.Connection);}
                    }
                }
                var nextAsrProviders=recognition==null?null:recognition.ReadProviders();var nextSpeechProviders=synthesis==null?null:synthesis.ReadProviders();var nextLiveProviders=live==null?null:live.ReadProviders();
                var nextText=text==null?pet.Settings.Text:text.Read();var nextAsr=recognition==null?pet.Settings.Transcription:recognition.Read();var nextSpeech=synthesis==null?pet.Settings.Speech:synthesis.Read();var nextLive=live==null?pet.Settings.Live:live.Read();
                foreach(var provider in nextProviders)ValidateAddress(provider.Connection,ApiClient.ChatPath(provider.Connection));ValidateAddress(nextAsr,ApiClient.AsrPath(nextAsr));ValidateAddress(nextSpeech,ApiClient.SpeechPath(nextSpeech));
                var probe=nextLive.Copy();if(!IsAccount(probe) && !String.IsNullOrWhiteSpace(probe.BaseUrl)){if(String.IsNullOrWhiteSpace(probe.Model))probe.Model="validation";if(String.IsNullOrEmpty(probe.ApiKey))probe.ApiKey="validation";GeminiLiveSocket.Endpoint(probe);}
                int mask=(accountsChanged||text!=null&&text.HasDraftChanges()?1:0)|(recognition!=null&&recognition.HasDraftChanges()?2:0)|(synthesis!=null?4:0)|(live!=null?8:0);
                var draft=pet.Settings.Copy();PersonaProfiles.SaveVoices(draft);
                if(text==null && accountsChanged){draft.TextProviders=nextProviders;draft.EnsureTextProviders(true);}
                if(text!=null){draft.TextProviders=nextProviders;draft.ActiveTextProviderId=text.SelectedProviderId;draft.Text=nextText;draft.EnsureTextProviders(true);}
                if(recognition!=null)draft.ApplyProviders("asr",nextAsrProviders,recognition.SelectedProviderId,nextAsr);
                if(synthesis!=null){draft.UseCloudVoice=!synthesis.UsesSystemSpeech;draft.ApplyProviders("speech",nextSpeechProviders,synthesis.SelectedProviderId,nextSpeech);}
                if(live!=null){draft.VoiceMode=draftVoiceMode;draft.ApplyProviders("live",nextLiveProviders,live.SelectedProviderId,nextLive);}

                var submittedEditors=new[]{text,recognition,synthesis,live}.Where(editor=>editor!=null).ToDictionary(editor=>editor,editor=>editor.DraftFingerprint());
                var submittedAccounts=editedAccounts.ToDictionary(id=>id,id=>accounts[id]);
                var savedAccounts=submittedAccounts.Values.Select(account=>account.Copy()).ToArray();
                var savedRemovals=removedAccounts.ToArray();
                var submittedSubscriptions=subscriptionRemovals.ToArray();
                var subscriptionsToDisconnect=new List<SubscriptionRemoval>();
                bool saved=await commit(target=>{
                    if(imageChange!=null)imageChange(target);
                    ApplyConnectionDraft(draft,target,mask);
                    if(savedAccounts.Length>0 || savedRemovals.Length>0)ApplySharedAccounts(target,savedAccounts,savedRemovals);
                    ApplySubscriptionRemovals(target,submittedSubscriptions,subscriptionsToDisconnect);
                    for(int index=0;index<4;index++)InvalidateGuideTest(target,index);
                });
                if(!saved){notice.Text=pet.Notice;return false;}
                foreach(var item in submittedAccounts){
                    TextProviderSettings current;
                    if(accounts.TryGetValue(item.Key,out current)&&ReferenceEquals(current,item.Value))editedAccounts.Remove(item.Key);
                }
                removedAccounts.ExceptWith(savedRemovals);
                accountsChanged=editedAccounts.Count>0 || removedAccounts.Count>0;
                RefreshCachedSubscriptionBindings(subscriptionsToDisconnect);
                if(imageAcknowledge!=null)imageAcknowledge();
                foreach(var item in submittedEditors){
                    item.Key.AcceptSaved(pet.Settings,item.Value);
                    foreach(var account in accounts.Values)item.Key.SyncSharedAccount(account,false);
                }
                pet.RefreshChatAppearance();
                return await CompleteSubscriptionRemovalsAsync(submittedSubscriptions,subscriptionsToDisconnect,
                    TextResources.Get("connectionSettingsPanel.save.noticeStringIsNullOrEmpty"),synchronous);
            }
            catch(Exception e){ShowError(e);return false;}
        }
        void RefreshCreatedEditors(){if(text!=null)text.RefreshSaved(pet.Settings);if(recognition!=null)recognition.RefreshSaved(pet.Settings);if(synthesis!=null)synthesis.RefreshSaved(pet.Settings);if(live!=null)live.RefreshSaved(pet.Settings);}
        public bool ValidateGuideSection(int index,out string error)
        {
            try
            {
                EnsureSection(index);var draft=pet.Settings.Copy();ConnectionSettings service;
                if(index==0){var provider=text.ReadConnectionProvider();service=provider.Connection;if(IsAccount(service)){error="";return !String.IsNullOrWhiteSpace(service.Model);}ProxyConfiguration.Endpoint(ProxyConfiguration.Normalize(service.ProxyAddress));var probe=service.Copy();probe.Model="guide-validation";ApiClient.ValidateConnection(probe,ApiClient.ChatPath(probe));if(String.IsNullOrWhiteSpace(service.Model) || !provider.Models.Contains(service.Model))throw new InvalidOperationException(TextResources.Get("connectionSettingsPanel.validateGuideSection.text"));}
                else if(index==1){draft.Transcription=recognition.Read();service=draft.TranscriptionConnection();if(!IsAccount(service))ApiClient.ValidateConnection(service,ApiClient.AsrPath(service));}
                else if(index==2 && !synthesis.UsesSystemSpeech){draft.Speech=synthesis.Read();service=draft.SpeechConnection();if(!IsAccount(service))ApiClient.ValidateConnection(service,ApiClient.SpeechPath(service));}
                else if(index==3){service=live.Read();if(!IsAccount(service))GeminiLiveSocket.Endpoint(service);}
                error="";return true;
            }
            catch(Exception e){error=e is ApiException || e is InvalidOperationException?e.Message:TextResources.Get("connectionSettingsPanel.validateGuideSection.invalidOperationExceptionEMessage");return false;}
        }
        void InvalidateGuideTest(PetSettings target,int index)
        {
            string id=new[]{"text.test","chat.dictation","speech.test","live.test"}[index];
            target.OnboardingVerifiedLessons.Remove(id);target.OnboardingCompletedLessons.Remove(id);
        }
        public bool SaveGuideSection(int index){return SaveGuideCoreAsync(index,change=>Task.FromResult(pet.CommitSettingsNow(change)),true).GetAwaiter().GetResult();}
        public Task<bool> SaveGuideSectionAsync(int index){return pet.RunSettingsEditAsync(this,()=>SaveGuideCoreAsync(index,change=>pet.PersistSettingsAsync(change)),"guide:"+index);}
        async Task<bool> SaveGuideCoreAsync(int index,Func<Action<PetSettings>,Task<bool>> commit,bool synchronous=false)
        {
            string error;if(!ValidateGuideSection(index,out error)){notice.Text=error;return false;}
            try
            {
                var draft=pet.Settings.Copy();
                if(index==0){draft.Text=text.Read();if(!IsAccount(draft.Text))ApiClient.ValidateConnection(draft.Text,ApiClient.ChatPath(draft.Text));draft.TextProviders=text.ReadProviders();draft.ActiveTextProviderId=text.SelectedProviderId;}
                else if(index==1)
                {
                    draft.Transcription=recognition.Read();var service=draft.TranscriptionConnection();if(!IsAccount(service))ApiClient.ValidateConnection(service,ApiClient.AsrPath(service));
                    draft.ApplyProviders("asr",recognition.ReadProviders(),recognition.SelectedProviderId,draft.Transcription);
                }
                else if(index==2)
                {
                    draft.UseCloudVoice=!synthesis.UsesSystemSpeech;draft.Speech=synthesis.Read();
                    if(draft.UseCloudVoice){var service=draft.SpeechConnection();if(!IsAccount(service))ApiClient.ValidateConnection(service,ApiClient.SpeechPath(service));}
                    draft.ApplyProviders("speech",synthesis.ReadProviders(),synthesis.SelectedProviderId,draft.Speech);
                }
                else
                {
                    draft.VoiceMode=draftVoiceMode;draft.Live=live.Read();if(!IsAccount(draft.Live))GeminiLiveSocket.Endpoint(draft.Live);
                    draft.ApplyProviders("live",live.ReadProviders(),live.SelectedProviderId,draft.Live);
                }
                InvalidateGuideTest(draft,index);
                var submittedSubscriptions=index==0?subscriptionRemovals.ToArray():new SubscriptionRemoval[0];
                var subscriptionsToDisconnect=new List<SubscriptionRemoval>();
                bool saved=await commit(target=>{
                    ApplyConnectionDraft(draft,target,1<<index);
                    ApplySubscriptionRemovals(target,submittedSubscriptions,subscriptionsToDisconnect);
                    InvalidateGuideTest(target,index);
                });
                if(!saved){notice.Text=pet.Notice;return false;}
                RefreshCachedSubscriptionBindings(subscriptionsToDisconnect);
                RefreshCreatedEditors();pet.RefreshChatAppearance();
                return await CompleteSubscriptionRemovalsAsync(submittedSubscriptions,subscriptionsToDisconnect,
                    TextResources.Get("connectionSettingsPanel.saveGuideSection.noticeStringIsNullOrEmpty"),synchronous);
            }
            catch(Exception e){ShowError(e);return false;}
        }
        internal static Task BindAvailableSubscriptionAsync(PetWindow pet,FrameworkElement owner,TextProviderSettings provider)
        {
            string protocol=provider.Connection.Protocol;
            if(!pet.Settings.TextProviders.Any(item=>AuthorizationAccounts.NeedsAccount(item,protocol)))
                return Task.CompletedTask;
            var account=AuthorizationAccounts.OnlyEligibleAccount(AuthorizationAccounts.Default.Accounts(provider));
            return account==null?Task.CompletedTask:PersistSubscriptionBindingAsync(pet,owner,protocol,account);
        }
        internal static Task BindAuthorizedSubscriptionAsync(PetWindow pet,FrameworkElement owner,string protocol,AuthorizationAccount account,
            TextProviderSettings authorizedProvider=null)
        {
            if(!account.SignedIn || !account.PlanAllowed)return Task.CompletedTask;
            var providers=pet.Settings.TextProviders;
            if(providers.Any(item=>item.Connection.Protocol==protocol && AuthorizationAccounts.IsBound(item,account)) &&
                !providers.Any(item=>AuthorizationAccounts.NeedsAccount(item,protocol,true)))return Task.CompletedTask;
            var fallback=TextProviderEditor.SharedProviderWithoutModels(authorizedProvider??AuthorizationAccounts.DefaultProvider(protocol));
            if(providers.Any(item=>item.Id==fallback.Id)){
                fallback.Id=Guid.NewGuid().ToString("N");
                fallback.Connection.AccountProviderId=fallback.Id;
            }
            return PersistSubscriptionBindingAsync(pet,owner,protocol,account,authorized:true,authorizedProvider:fallback);
        }
        internal static async Task DisconnectSubscriptionAsync(PetWindow pet,FrameworkElement owner,TextProviderSettings provider,
            AuthorizationAccount account,System.Threading.CancellationToken token)
        {
            string protocol=provider.Connection.Protocol;
            var selected=provider.Copy();
            AuthorizationAccounts.Bind(selected,account);
            bool confirmed=await AuthorizationAccounts.Default.DisconnectAsync(selected,account.Id,token);
            await PersistSubscriptionBindingAsync(pet,owner,protocol,account,remove:true);
            if(!confirmed)throw new ApiException(AuthorizationAccounts.LocalDisconnectNotice(protocol));
        }
        internal static async Task PersistSubscriptionBindingAsync(PetWindow pet,FrameworkElement owner,string protocol,AuthorizationAccount account,
            string providerId=null,bool remove=false,bool authorized=false,TextProviderSettings authorizedProvider=null)
        {
            if(remove && !AuthorizationAccounts.RemoveBindings(pet.Settings.Copy(),protocol,account)){
                pet.RefreshSubscriptionRemoval(protocol,account);
                return;
            }
            if(!await pet.RunSettingsEditAsync(owner,()=>pet.PersistSettingsAsync(settings=>{
                if(remove){
                    AuthorizationAccounts.RemoveBindings(settings,protocol,account);
                    return;
                }
                TextProviderSettings[] targets;
                if(providerId==null){
                    targets=settings.TextProviders.Where(item=>AuthorizationAccounts.TryBindUnassigned(item,protocol,account,authorized)).ToArray();
                    if(targets.Length==0 && authorizedProvider!=null &&
                        !settings.TextProviders.Any(item=>item.Connection.Protocol==protocol && AuthorizationAccounts.IsBound(item,account))){
                        settings.EnsureTextProviders();
                        if(settings.TextProviders.Count>=32)throw new InvalidOperationException(TextResources.Get("textProviderEditor.addProvider.feedback"));
                        var entry=authorizedProvider.Copy();
                        entry.Name=ProviderIdentity.UniqueName(entry.Name,settings.TextProviders);
                        AuthorizationAccounts.Bind(entry,account);
                        settings.TextProviders.Add(entry);
                    }
                }else{
                    var target=settings.TextProviders.Find(item=>item.Id==providerId && item.Connection.Protocol==protocol);
                    if(target==null)throw new InvalidOperationException(AuthorizationAccounts.Text("signedOut"));
                    AuthorizationAccounts.Bind(target,account);
                    targets=new[]{target};
                }
                if(targets.Length>0)ApplySharedAccounts(settings,targets,new string[0]);
            }),"authorization-binding"))throw new ApiException(pet.Notice);
            if(remove)pet.RefreshSubscriptionRemoval(protocol,account);
            else pet.RefreshChatAppearance();
            AuthorizationAccounts.Default.BindingChanged();
        }
        internal static void ApplySharedAccounts(PetSettings target,IEnumerable<TextProviderSettings> changes,ICollection<string> removed)
        {
            var edited=changes.ToDictionary(p=>p.Id,StringComparer.Ordinal);
            foreach(string kind in new[]{"asr","speech","live"}){
                ServiceProviderSettings group;
                if(target.AudioProviders==null || !target.AudioProviders.TryGetValue(kind,out group) || group==null || group.Providers==null)continue;
                bool affected=group.Providers.RemoveAll(provider=>removed.Contains(provider.Connection.AccountProviderId??provider.Id))!=0;
                foreach(var provider in group.Providers){
                    TextProviderSettings canonical;
                    if(!edited.TryGetValue(provider.Connection.AccountProviderId??provider.Id,out canonical))continue;
                    provider.Name=canonical.Name;TextProviderEditor.CopySharedAuthentication(canonical,provider.Connection);affected=true;
                }
                if(!affected)continue;
                var active=group.Providers.Find(provider=>provider.Id==group.ActiveProviderId)??group.Providers.FirstOrDefault();
                if(active==null){active=new TextProviderSettings();active.Normalize();group.Providers.Add(active);}
                target.ApplyProviders(kind,group.Providers,active.Id,active.Connection.Copy());
            }
            TextProviderSettings textAccount;
            if(!String.IsNullOrEmpty(target.ActiveTextProviderId) && edited.TryGetValue(target.ActiveTextProviderId,out textAccount))
                TextProviderEditor.CopySharedAuthentication(textAccount,target.Text);
            bool imageRemoved=target.ImageProviders.RemoveAll(image=>!String.IsNullOrEmpty(image.Connection.AccountProviderId)&&removed.Contains(image.Connection.AccountProviderId))!=0;
            foreach(var image in target.ImageProviders){
                TextProviderSettings canonical;string id=image.Connection.AccountProviderId;
                if(String.IsNullOrEmpty(id)||!edited.TryGetValue(id,out canonical))continue;
                image.Name=canonical.Name;TextProviderEditor.CopySharedAuthentication(canonical,image.Connection);
            }
            if(imageRemoved)target.EnsureImageProviders();
        }
        static void ApplyConnectionDraft(PetSettings source,PetSettings target,int mask)
        {
            if((mask&1)!=0){target.TextProviders=source.TextProviders.ConvertAll(p=>p.Copy());target.ActiveTextProviderId=source.ActiveTextProviderId;target.Text=source.Text.Copy();}
            foreach(var service in new[]{new{Bit=2,Kind="asr",Connection=source.Transcription},new{Bit=4,Kind="speech",Connection=source.Speech},new{Bit=8,Kind="live",Connection=source.Live}}){
                if((mask&service.Bit)==0)continue;var providers=source.AudioProviders[service.Kind];target.ApplyProviders(service.Kind,providers.Providers,providers.ActiveProviderId,service.Connection);
            }
            if((mask&4)!=0){target.UseCloudVoice=source.UseCloudVoice;target.VoiceName=source.VoiceName;}
            if((mask&8)!=0){target.LiveVoice=source.LiveVoice;target.VoiceMode=source.VoiceMode;}
            if((mask&12)!=0){target.VoiceProfileVersion=source.VoiceProfileVersion;PersonaVoiceProfile profile;if(source.VoiceProfiles.TryGetValue(source.SkinId,out profile))target.VoiceProfiles[source.SkinId]=profile.Copy();}
        }
        static bool IsAccount(ConnectionSettings value){return AuthorizationAccounts.Protocols.Contains(value.Protocol);}
        static void ValidateAddress(ConnectionSettings settings,string path)
        {if(CodexOAuth.IsCodex(settings)){if(CodexOAuth.Mode(settings)=="manual")ProxyConfiguration.Endpoint(settings.ProxyAddress);return;}if(IsAccount(settings)||String.IsNullOrWhiteSpace(settings.BaseUrl))return;var probe=settings.Copy();probe.Model="validation";ApiClient.Endpoint(probe,path);if(settings.ApiKey.IndexOfAny(new[]{'\r','\n'})>=0)throw new ApiException(TextResources.Get("connectionSettingsPanel.validateAddress.text"));}
        void ShowError(Exception e){LocalizedUi.Set(notice,"Text",()=>(e is OperationCanceledException?TextResources.Get("connectionSettingsPanel.showError.eIsCryptographicException"):e is ApiException || e is InvalidOperationException?e.Message:e is CryptographicException?TextResources.Get("connectionSettingsPanel.showError.eIsCryptographicException.alternativeA"):TextResources.Get("connectionSettingsPanel.showError.eIsCryptographicException.alternativeB")));}
        internal sealed class ConnectionEditor : StackPanel
        {
            readonly string kind,prefix;
            readonly ConnectionSettings initial;
            TextBox address,proxyAddress;
            PasswordBox key;
            ComboBox protocol;
            CheckBox proxy,streamReplies;

            public ConnectionEditor(string title,string prefix,string serviceKind,ConnectionSettings settings,bool deferFields=false)
            {
                this.prefix=prefix;kind=serviceKind;initial=settings.Copy();Name=prefix+"GuideSection";
                if(!deferFields)EnsureFields();
            }

            string[] Protocols()
            {
                if(kind=="text")return new[]{"auto","openai","anthropic","responses","gemini"};
                if(kind=="live")return new[]{"gemini-live","openai-realtime","qwen-realtime","grok-realtime","doubao-realtime"};
                if(kind=="image")return ImageServicePresets.Protocols;
                return new[]{"auto","openai","mimo",ApiClient.DeepSeekAudioProtocol};
            }

            string ProtocolLabel(string id)
            {
                switch(id){
                    case "openai":return kind=="text"?"OpenAI Chat Completions":kind=="image"?"OpenAI Images":"OpenAI Audio";
                    case "anthropic":return "Anthropic Messages";
                    case "responses":return "OpenAI Responses";
                    case "gemini":return "Google Gemini";
                    case "gemini-live":return "Gemini Live WebSocket";
                    case "openai-realtime":return "OpenAI Realtime";
                    case "qwen-realtime":return "Qwen Realtime";
                    case "grok-realtime":return "Grok Voice";
                    case "doubao-realtime":return "Doubao Realtime";
                    case "mimo":return "MiMo Chat Audio";
                    case ApiClient.DeepSeekAudioProtocol:return "DeepSeek Audio";
                    case "auto":return TextResources.Get("webSearch.auto");
                    default:return id;
                }
            }
            public void EnsureFields()
            {
                if(address!=null)return;
                var ids=new System.Collections.Generic.List<string>(Protocols());
                if(!ids.Contains(initial.Protocol))ids.Add(initial.Protocol);
                protocol=new ComboBox{Name=prefix+"Protocol",SelectedValuePath="Tag",MinHeight=36,Padding=new Thickness(8)};
                foreach(string id in ids){var item=new ComboBoxItem{Tag=id};string protocolId=id;LocalizedUi.Set(item,"Content",()=>ProtocolLabel(protocolId));protocol.Items.Add(item);}
                protocol.SelectedValue=initial.Protocol;
                LocalizedUi.Label(this,()=>TextResources.Get("modelSettings.protocol"),protocol);
                address=Ui.Field(initial.BaseUrl);address.Name=prefix+"Url";
                LocalizedUi.Label(this,()=>TextResources.Get("connectionSettingsPanel.connectionEditor.text.alternativeG"),address);
                key=new PasswordBox{Name=prefix+"Key",Password=initial.ApiKey,MinHeight=38,Padding=new Thickness(10,7,10,7),BorderBrush=Ui.Line,Background=ThemeManager.FieldSurface};
                LocalizedUi.Label(this,()=>TextResources.Get("modelSettings.apiKey"),new SecretField(key));
                string keyOrigin=address.Text;key.PasswordChanged+=delegate{keyOrigin=address.Text;};
                address.TextChanged+=delegate{if(key.Password.Length>0 && !ServicePresets.SameOrigin(keyOrigin,address.Text))key.Clear();};
                var proxyFields=new StackPanel();
                proxyAddress=Ui.Field(ProxyConfiguration.Normalize(initial.ProxyAddress));proxyAddress.Name=prefix+"ProxyAddress";
                LocalizedUi.Label(proxyFields,()=>TextResources.Get("connectionSettingsPanel.connectionEditor.text.alternativeI"),proxyAddress);
                proxyFields.Visibility=initial.UseProxy?Visibility.Visible:Visibility.Collapsed;
                proxy=SettingsSurface.Toggle(()=>TextResources.Get("connectionSettingsPanel.connectionEditor.toggle"),initial.UseProxy,
                    enabled=>proxyFields.Visibility=enabled?Visibility.Visible:Visibility.Collapsed);
                proxy.Name=prefix+"Proxy";Children.Add(proxy);Children.Add(proxyFields);
                if(kind=="text"){
                    streamReplies=SettingsSurface.Toggle(()=>TextResources.Get("connectionSettingsPanel.connectionEditor.toggle.alternativeA"),initial.StreamReplies,enabled=>{});
                    streamReplies.Name=prefix+"StreamReplies";Children.Add(streamReplies);
                }
            }
            public ConnectionSettings Preview(){return Draft();}
            public ConnectionSettings Read()
            {
                var value=Draft();if(value.UseProxy)ProxyConfiguration.Endpoint(value.ProxyAddress);return value;
            }
            public void SetModel(string value){initial.Model=value??"";}
            internal void UpdateAuthorizationBinding(ConnectionSettings settings){AuthorizationAccounts.CopyBinding(initial,settings);}
            public ConnectionSettings Draft()
            {
                var value=initial.Copy();if(address==null)return value;
                value.BaseUrl=address.Text.Trim();value.Protocol=(string)protocol.SelectedValue;
                if(value.ApiKey!=key.Password.Trim())value.ApiKey=key.Password.Trim();
                value.UseProxy=proxy.IsChecked==true;value.ProxyAddress=ProxyConfiguration.Normalize(proxyAddress.Text);
                if(streamReplies!=null)value.StreamReplies=streamReplies.IsChecked==true;
                return value;
            }
        }
    }
}
