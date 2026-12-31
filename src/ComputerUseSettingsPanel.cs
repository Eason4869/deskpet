using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dafeiyu
{
    internal sealed class ComputerUseSettingsPanel : StackPanel
    {
        readonly PetWindow pet;
        readonly CheckBox enabled,backgroundInput,showLaunchPreview,allowForeground;
        readonly StackPanel applications=new StackPanel();
        readonly TextBlock notice=Ui.Text("",12,Ui.Muted);
        readonly Button save,refresh;
        Button restore;
        bool saving;
        ComputerUseSettings baseline;
        Dictionary<string,ComboBox> grantControls=new Dictionary<string,ComboBox>(StringComparer.OrdinalIgnoreCase);

        static string[] GrantLabels(){return new[]{TextResources.Get("computerUse.ask"),TextResources.Get("computerUse.allow"),TextResources.Get("computerUse.deny")};}

        internal ComputerUseSettingsPanel(PetWindow pet)
        {
            this.pet=pet;baseline=(pet.Settings.ComputerUse??new ComputerUseSettings()).Copy();baseline.Normalize();Margin=new Thickness(0,24,0,8);
            var general=new StackPanel();
            enabled=Ui.Toggle("",baseline.Enabled,delegate{DraftChanged();});enabled.Name="ComputerUseEnabled";
            general.Children.Add(Ui.SettingRow(()=>TextResources.Get("computerUse.enabled"),()=>TextResources.Get("computerUse.enabledHelp"),enabled));
            backgroundInput=Ui.Toggle("",baseline.BackgroundInput,delegate{DraftChanged();});backgroundInput.Name="ComputerUseBackgroundInput";
            general.Children.Add(Ui.SettingRow(()=>TextResources.Get("computerUse.backgroundInput"),()=>TextResources.Get("computerUse.backgroundInputHelp"),backgroundInput));
            showLaunchPreview=Ui.Toggle("",baseline.ShowLaunchPreview,delegate{DraftChanged();});showLaunchPreview.Name="ComputerUseShowLaunchPreview";
            general.Children.Add(Ui.SettingRow(()=>TextResources.Get("computerUse.showLaunchPreview"),()=>TextResources.Get("computerUse.showLaunchPreviewHelp"),showLaunchPreview));
            allowForeground=Ui.Toggle("",baseline.AllowForeground,delegate{DraftChanged();});allowForeground.Name="ComputerUseAllowForeground";
            general.Children.Add(Ui.SettingRow(()=>TextResources.Get("computerUse.allowForeground"),()=>TextResources.Get("computerUse.allowForegroundHelp"),allowForeground));
            SettingsSurface.Section(this,()=>TextResources.Get("computerUse.general"),general);

            var appHeader=new Grid{Margin=new Thickness(0,28,0,12)};
            appHeader.ColumnDefinitions.Add(new ColumnDefinition());
            appHeader.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var appTitle=LocalizedUi.Text(()=>TextResources.Get("computerUse.applications"),14,Ui.Ink);appTitle.FontWeight=FontWeights.SemiBold;
            appHeader.Children.Add(appTitle);
            refresh=LocalizedUi.Button(()=>TextResources.Get("computerUse.refresh"));refresh.Name="RefreshComputerUseApplications";refresh.Margin=new Thickness(10,0,0,0);
            refresh.Click+=delegate{RefreshApplications();DraftChanged();};Grid.SetColumn(refresh,1);appHeader.Children.Add(refresh);
            Children.Add(appHeader);
            applications.Name="ComputerUseApplications";Children.Add(applications);
            Children.Add(LocalizedUi.Text(()=>TextResources.Get("computerUse.permissionsHelp"),11,Ui.Muted));
            Children.Add(notice);
            save=LocalizedUi.Button(()=>TextResources.Get("computerUse.save"),true);save.Name="SaveComputerUse";save.HorizontalAlignment=HorizontalAlignment.Left;save.Margin=new Thickness(0,10,0,0);Children.Add(save);
            save.Click+=async delegate{
                if(saving)return;saving=true;save.IsEnabled=false;if(restore!=null)restore.IsEnabled=false;
                try{var draft=Read();if(await pet.RunSettingsEditAsync(this,()=>pet.PersistSettingsAsync(target=>target.ComputerUse=draft.Copy()),"computer-use")){RefreshSaved();notice.Text=TextResources.Get("computerUse.saved");}else notice.Text=pet.Notice;}
                catch(Exception error){if(!(error is InvalidOperationException||error is ArgumentException))throw;notice.Text=error.Message;}
                finally{saving=false;save.IsEnabled=true;if(restore!=null)restore.IsEnabled=true;}
            };
            RefreshApplications();DraftChanged();
        }

        void RefreshApplications()
        {
            applications.Children.Clear();grantControls.Clear();
            var rows=new List<ComputerUseApplicationInfo>();
            try{rows.AddRange(ComputerUseApplicationCatalog.Discover());}catch{ }
            foreach(string id in (baseline.ApplicationGrants??new Dictionary<string,bool>()).Keys.OrderBy(v=>v,StringComparer.OrdinalIgnoreCase))
                if(!rows.Any(row=>String.Equals(row.Id,id,StringComparison.OrdinalIgnoreCase)))rows.Add(new ComputerUseApplicationInfo{Id=id,Name=id,Executable=id});
            if(rows.Count==0){applications.Children.Add(LocalizedUi.Text(()=>TextResources.Get("computerUse.noApplications"),12,Ui.Muted));return;}
            foreach(var row in rows.OrderBy(r=>r.Name??"",StringComparer.OrdinalIgnoreCase).ThenBy(r=>r.Id,StringComparer.OrdinalIgnoreCase))
            {
                bool allowed=false;bool hasGrant=baseline.ApplicationGrants!=null&&baseline.ApplicationGrants.TryGetValue(row.Id,out allowed);
                var card=new Border{Background=Ui.Pale,BorderBrush=Ui.Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Padding=new Thickness(12,9,12,9),Margin=new Thickness(0,0,0,8)};
                var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                var name=Ui.Text(String.IsNullOrWhiteSpace(row.Name)?row.Id:row.Name,13,Ui.Ink);name.FontWeight=FontWeights.SemiBold;text.Children.Add(name);
                var detail=Ui.Text(String.IsNullOrWhiteSpace(row.Executable)?row.Id:row.Executable,10,Ui.Muted);detail.TextTrimming=TextTrimming.CharacterEllipsis;text.Children.Add(detail);
                grid.Children.Add(text);
                var grant=LocalizedUi.Options(new ComboBox{Name="ComputerUseGrant",MinWidth=112,MinHeight=32,ItemsSource=GrantLabels(),SelectedIndex=hasGrant?(allowed?1:2):0},GrantLabels);
                grant.Tag=row.Id;grant.SelectionChanged+=delegate{DraftChanged();};grantControls[row.Id]=grant;Grid.SetColumn(grant,1);grid.Children.Add(grant);
                card.Child=grid;applications.Children.Add(card);
            }
        }

        internal ComputerUseSettings Read()
        {
            var value=baseline.Copy();value.Enabled=enabled.IsChecked==true;value.BackgroundInput=backgroundInput.IsChecked==true;
            value.ShowLaunchPreview=showLaunchPreview.IsChecked==true;value.AllowForeground=allowForeground.IsChecked==true;
            value.ApplicationGrants=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
            foreach(var pair in grantControls)
            {
                int selected=Math.Max(0,Math.Min(2,pair.Value.SelectedIndex));
                if(selected==0)continue;
                value.ApplicationGrants[pair.Key]=selected==1;
            }
            value.Normalize();return value;
        }

        internal bool HasUnsavedChanges
        {
            get
            {
                if(enabled.IsChecked!=baseline.Enabled||backgroundInput.IsChecked!=baseline.BackgroundInput||showLaunchPreview.IsChecked!=baseline.ShowLaunchPreview||allowForeground.IsChecked!=baseline.AllowForeground)return true;
                var current=Read().ApplicationGrants??new Dictionary<string,bool>();
                var previous=baseline.ApplicationGrants??new Dictionary<string,bool>();
                return current.Count!=previous.Count||current.Any(pair=>!previous.ContainsKey(pair.Key)||previous[pair.Key]!=pair.Value)||
                    previous.Any(pair=>!current.ContainsKey(pair.Key));
            }
        }

        void DraftChanged(){notice.Text=(HasUnsavedChanges?TextResources.Get("settingsLayout.unsaved"):TextResources.Get("settingsLayout.saved"));}

        internal FrameworkElement DetachSaveFooter()
        {
            Children.Remove(save);Children.Remove(notice);
            var footer=new DockPanel{Margin=new Thickness(0,14,0,0)};
            var actions=new StackPanel{Orientation=Orientation.Horizontal};
            restore=LocalizedUi.Button(()=>TextResources.Get("settingsLayout.restore"));restore.Name="RestoreComputerUse";restore.Margin=new Thickness(0,0,10,0);
            restore.Click+=delegate{RefreshSaved();enabled.IsChecked=baseline.Enabled;backgroundInput.IsChecked=baseline.BackgroundInput;showLaunchPreview.IsChecked=baseline.ShowLaunchPreview;allowForeground.IsChecked=baseline.AllowForeground;RefreshApplications();DraftChanged();};
            actions.Children.Add(restore);save.Margin=new Thickness(0);actions.Children.Add(save);DockPanel.SetDock(actions,Dock.Right);footer.Children.Add(actions);footer.Children.Add(notice);
            return new Border{Child=footer,BorderBrush=Ui.Line,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(0,12,0,0)};
        }

        internal void RefreshSaved(){baseline=(pet.Settings.ComputerUse??new ComputerUseSettings()).Copy();baseline.Normalize();}
    }
}
