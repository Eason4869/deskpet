using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Dafeiyu
{
    public sealed class ComputerUseApplicationInfo
    {
        public string Id {get;set;}
        public string Name {get;set;}
        public string Executable {get;set;}
        public int ProcessId {get;set;}
        public string WindowTitle {get;set;}
    }

    public static class ComputerUseApplicationCatalog
    {
        public static ComputerUseApplicationInfo[] Discover()
        {
            var rows=new List<ComputerUseApplicationInfo>();
            foreach(var process in Process.GetProcesses().OrderBy(p=>p.ProcessName,StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if(process.Id==System.Diagnostics.Process.GetCurrentProcess().Id||process.MainWindowHandle==IntPtr.Zero)continue;
                    string executable=Executable(process);
                    string id=String.IsNullOrWhiteSpace(executable)?"pid:"+process.Id:executable;
                    rows.Add(new ComputerUseApplicationInfo{Id=id,Name=process.ProcessName,Executable=executable,ProcessId=process.Id,WindowTitle=process.MainWindowTitle});
                }
                catch{ }
                finally{process.Dispose();}
            }
            rows.Sort(delegate(ComputerUseApplicationInfo a,ComputerUseApplicationInfo b){int ap=Priority(a)?0:1,bp=Priority(b)?0:1;return ap!=bp?ap.CompareTo(bp):StringComparer.OrdinalIgnoreCase.Compare(a.Name??"",b.Name??"");});
            return rows.ToArray();
        }

        public static ComputerUseApplicationInfo Find(string id)
        {
            var key=(id??"").Trim();
            if(key.Length==0)throw new ArgumentException("Application id is required.");
            if(key.StartsWith("pid:",StringComparison.OrdinalIgnoreCase))
            {
                int pid;if(!Int32.TryParse(key.Substring(4),out pid)||pid<=0)throw new ArgumentException("Invalid application id.");
                return Describe(Process.GetProcessById(pid));
            }
            var matches=Discover().Where(row=>String.Equals(row.Id,key,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(matches.Length==0)throw new InvalidOperationException("Application is no longer running.");
            if(matches.Length>1)throw new InvalidOperationException("Application id is ambiguous.");
            return matches[0];
        }

        static ComputerUseApplicationInfo Describe(Process process)
        {
            try
            {
                if(process.MainWindowHandle==IntPtr.Zero)throw new InvalidOperationException("Application has no main window.");
                string executable=Executable(process);
                return new ComputerUseApplicationInfo{Id=String.IsNullOrWhiteSpace(executable)?"pid:"+process.Id:executable,Name=process.ProcessName,Executable=executable,ProcessId=process.Id,WindowTitle=process.MainWindowTitle};
            }
            finally{process.Dispose();}
        }

        static bool Priority(ComputerUseApplicationInfo value)
        {
            var id=((value.Executable??value.Id)??"").ToLowerInvariant();
            return id.Contains("msedge")||id.Contains("microsoft edge")||id.Contains("chrome")||id.Contains("firefox");
        }

        static string Executable(Process process)
        {
            try{return process.MainModule==null?"":Path.GetFullPath(process.MainModule.FileName);}
            catch{return "";}
        }
    }
}
