namespace Dafeiyu
{
    public sealed partial class PetWindow
    {
        PluginLibrary pluginLibrary;
        public PluginLibrary Plugins
        {
            get{if(pluginLibrary==null){var library=new PluginLibrary(System.IO.Path.Combine(Store.DirectoryPath,"plugins"));PluginAssets.Register(library);pluginLibrary=library;library.Changed+=delegate{if(workspaces!=null)foreach(var workspace in workspaces.OpenWorkspaces)workspace.Session.RevokePluginRequest();if(quickWorkspace!=null)quickWorkspace.Session.RevokePluginRequest();ConversationChanged();};}return pluginLibrary;}
        }
    }
}
