using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    internal sealed class GitHubCredentialManager
    {
        internal const string CredentialsError = "github_gcm_credentials";
        const int MaximumResponse = 8192;
        static readonly Regex AccountName = new Regex(@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z",RegexOptions.CultureInvariant);
        static readonly Regex CredentialValue = new Regex(@"\A[A-Za-z0-9_.-]{16,512}\z",RegexOptions.CultureInvariant);
        readonly string executable;

        GitHubCredentialManager(string executable) {this.executable=executable;}

        internal static GitHubCredentialManager Find()
        {
            if(!WindowsCommandRunner.IsWindowsHost)return null;
            var directories=new List<string>();
            foreach(var special in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86})
            {
                string root=Environment.GetFolderPath(special);
                if(String.IsNullOrEmpty(root))continue;
                directories.Add(Path.Combine(root,"Git","mingw64","bin"));
                directories.Add(Path.Combine(root,"Git","mingw32","bin"));
                directories.Add(Path.Combine(root,"Git Credential Manager"));
            }
            directories.AddRange((Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator));
            foreach(string entry in directories)
            {
                string directory=entry.Trim().Trim('"');
                if(!Regex.IsMatch(directory,@"\A[A-Za-z]:[\\/]"))continue;
                try
                {
                    string path=Path.GetFullPath(Path.Combine(directory,"git-credential-manager.exe"));
                    if(File.Exists(path))return new GitHubCredentialManager(path);
                }
                catch(ArgumentException){}
                catch(NotSupportedException){}
                catch(PathTooLongException){}
            }
            return null;
        }

        ProcessStartInfo StartInfo(string arguments,string proxyAddress,bool interactive)
        {
            var start=new ProcessStartInfo{FileName=executable,Arguments=arguments,WorkingDirectory=Path.GetDirectoryName(executable),
                UseShellExecute=false,CreateNoWindow=true};
            start.EnvironmentVariables.Clear();
            foreach(var pair in GitHubCliTransport.ConnectionEnvironment(proxyAddress))start.EnvironmentVariables[pair.Key]=pair.Value;
            start.EnvironmentVariables["GCM_PROVIDER"]="github";
            start.EnvironmentVariables["GCM_INTERACTIVE"]=interactive?"1":"0";
            start.EnvironmentVariables["GIT_TERMINAL_PROMPT"]="0";
            return start;
        }

        internal void OpenLogin(string proxyAddress)
        {
            using(var process=Process.Start(StartInfo("github login --browser",proxyAddress,true)))
                if(process==null)throw Unavailable();
        }

        internal async Task<string> GetCredentialAsync(string login,string proxyAddress,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if(!String.IsNullOrEmpty(login)&&!AccountName.IsMatch(login))throw Unavailable();
            var start=StartInfo("get",proxyAddress,false);
            start.RedirectStandardInput=start.RedirectStandardOutput=start.RedirectStandardError=true;
            string request="protocol=https\nhost=github.com\n"+(String.IsNullOrEmpty(login)?"":"username="+login+"\n")+"\n";
            byte[] input=Encoding.ASCII.GetBytes(request);
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using(var process=new Process{StartInfo=start})
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                try
                {
                    if(!process.Start())throw Unavailable();
                    using(timeout.Token.Register(()=>GitHubCliTransport.Stop(process)))
                    {
                        var output=ReadCredentialAsync(process.StandardOutput.BaseStream,timeout.Token);
                        var errors=process.StandardError.BaseStream.CopyToAsync(Stream.Null);
                        using(var stdin=process.StandardInput.BaseStream)
                            await stdin.WriteAsync(input,0,input.Length,timeout.Token).ConfigureAwait(false);
                        await Task.WhenAll(output,errors,Task.Run(()=>process.WaitForExit())).ConfigureAwait(false);
                        timeout.Token.ThrowIfCancellationRequested();
                        if(process.ExitCode!=0)throw Unavailable();
                        return await output.ConfigureAwait(false);
                    }
                }
                catch(OperationCanceledException){cancel.ThrowIfCancellationRequested();throw Unavailable();}
                catch(IOException){cancel.ThrowIfCancellationRequested();throw Unavailable();}
                catch(System.ComponentModel.Win32Exception){throw Unavailable();}
            }
        }

        static async Task<string> ReadCredentialAsync(Stream output,CancellationToken token)
        {
            var buffer=new byte[MaximumResponse+1];
            int length=0;
            try
            {
                while(length<buffer.Length)
                {
                    int count=await output.ReadAsync(buffer,length,buffer.Length-length,token).ConfigureAwait(false);
                    if(count==0)break;
                    length+=count;
                }
                if(length>MaximumResponse)throw Unavailable();
                var matches=Encoding.UTF8.GetString(buffer,0,length).Split('\n')
                    .Select(line=>line.TrimEnd('\r')).Where(line=>line.StartsWith("password=",StringComparison.Ordinal)).ToArray();
                if(matches.Length!=1||!CredentialValue.IsMatch(matches[0].Substring(9)))throw Unavailable();
                return matches[0].Substring(9);
            }
            finally{Array.Clear(buffer,0,buffer.Length);}
        }

        static ApiException Unavailable(){return new ApiException(TextResources.Get("gitHubApp.gcmCredentialsUnavailable"),CredentialsError);}
    }
}
