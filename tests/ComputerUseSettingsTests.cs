using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Dafeiyu.Tests
{
    public static class ComputerUseSettingsTests
    {
        static int checks;
        static void Check(bool value,string reason){if(!value)throw new Exception(reason);checks++;Console.WriteLine("PASS "+reason);}
        public static int Main()
        {
            try
            {
                var settings=new PetSettings();
                Check(settings.WebSearch.Enabled&&settings.WebSearch.Provider=="native","web search defaults to enabled model-native search");
                Check(settings.WebSearch.NativeProtocol=="auto","native search protocol defaults to auto detection");
                Check(settings.ComputerUse.Enabled&&settings.ComputerUse.BackgroundInput&&settings.ComputerUse.ShowLaunchPreview&&!settings.ComputerUse.AllowForeground,"computer control defaults are safe and useful");

                bool ignoredGrant;var grants=new ComputerUseSettings{Enabled=false,BackgroundInput=false,ShowLaunchPreview=false,AllowForeground=true};
                grants.SetGrant(@"C:\Apps\fixture.exe",true);
                grants.SetGrant(@"C:\Apps\blocked.exe",false);
                grants.Normalize();
                Check(!grants.Enabled&&!grants.BackgroundInput&&!grants.ShowLaunchPreview&&grants.AllowForeground,"computer control normalize preserves explicit switches");
                Check(grants.IsAllowed(@"c:\apps\FIXTURE.EXE")&&grants.IsDenied(@"C:\Apps\blocked.exe")&&!grants.TryGetGrant(@"C:\Apps\other.exe",out ignoredGrant),"application grants distinguish allow, deny and ask");
                var copy=grants.Copy();copy.SetGrant(@"C:\Apps\copy.exe",true);
                Check(grants.ApplicationGrants.Count==2&&copy.ApplicationGrants.Count==3,"computer control copy is isolated");

                var names=AgentDevelopmentTools.Definitions().Select(d=>d.Name).ToArray();
                foreach(string name in new[]{"list_apps","attach_app","launch_app","inspect_app","interact_app","activate_app","capture_app","capture_screen","key_app","type_app_text","click_app","scroll_app","drag_app"})
                    Check(names.Contains(name),"computer control tool is registered: "+name);
                Check(AgentDevelopmentTools.Contains("list_apps")&&AgentDevelopmentTools.IsComputerUseTool("attach_app")&&AgentDevelopmentTools.IsInputTool("drag_app"),"computer control tool classification is consistent");

                var apps=ComputerUseApplicationCatalog.Discover();
                Check(apps!=null&&apps.All(app=>app!=null&&!String.IsNullOrWhiteSpace(app.Id)),"application discovery returns stable ids");
                bool rejected=false;
                try{using(var target=AgentApplicationTarget.Attach(Process.GetCurrentProcess().Id)){ }}catch{rejected=true;}
                Check(rejected,"DeskPet cannot attach to its own process");

                var serializer=new JavaScriptSerializer();
                var restored=serializer.DeserializeObject(serializer.Serialize(settings)) as Dictionary<string,object>;
                Check(restored!=null&&restored.ContainsKey("WebSearch")&&restored.ContainsKey("ComputerUse"),"settings serialization keeps search and computer-control sections");
                Console.WriteLine("ComputerUseSettingsTests: "+checks+" passed");return 0;
            }
            catch(Exception error){Console.Error.WriteLine("FAIL ComputerUseSettingsTests: "+error);return 1;}
        }
    }
}
