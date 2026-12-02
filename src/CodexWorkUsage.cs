using System.Diagnostics;

namespace Dafeiyu
{
    internal static class CodexWorkUsage
    {
        internal static void Open()
        {
            try { Process.Start(new ProcessStartInfo("https://chatgpt.com/#settings/Usage") { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
