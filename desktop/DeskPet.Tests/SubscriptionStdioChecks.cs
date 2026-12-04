using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu.Tests
{
    internal static class SubscriptionStdioChecks
    {
        const string FixtureFlag="--subscription-stdio-fixture";

        internal static int Run()
        {
            try { CheckAsync().GetAwaiter().GetResult(); return 0; }
            catch (Exception error) { Console.Error.WriteLine("FAIL subscription stdio: "+error); return 1; }
        }

        static async Task CheckAsync()
        {
            string host=Environment.ProcessPath;
            string arguments=Path.GetFileNameWithoutExtension(host).Equals("dotnet",StringComparison.OrdinalIgnoreCase)
                ?WindowsCommandRunner.Quote(Assembly.GetExecutingAssembly().Location)+" "+FixtureFlag:FixtureFlag;
            var start=new ProcessStartInfo(host,arguments) {WorkingDirectory=AppContext.BaseDirectory};
            using (var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            using (var peer=new CodexRpcPeer(start,true)) {
                var reply=await peer.CallAsync("initialize",new {text="网页登录"},timeout.Token).ConfigureAwait(false);
                if (CodexRpcPeer.String(reply,"echo")!="网页登录") throw new InvalidOperationException("ACP stdio did not round-trip UTF-8");
                try {
                    await peer.CallAsync("authenticate",new {},timeout.Token).ConfigureAwait(false);
                    throw new InvalidOperationException("ACP authentication error was not surfaced");
                } catch (ApiException error) {
                    if (error.Code!=CodexRpcPeer.AuthenticationError) throw;
                }
            }
            Console.WriteLine("PASS subscription stdio UTF-8 and typed authentication error");
        }

        internal static int Fixture()
        {
            Console.InputEncoding=new UTF8Encoding(false);
            Console.OutputEncoding=new UTF8Encoding(false);
            var serializer=new JavaScriptSerializer();
            for (var line=Console.ReadLine();line!=null;line=Console.ReadLine()) {
                var request=serializer.DeserializeObject(line) as IDictionary<string,object>;
                if (CodexRpcPeer.String(request,"jsonrpc")!="2.0") return 2;
                object id=CodexRpcPeer.Value(request,"id");
                bool initialize=CodexRpcPeer.String(request,"method")=="initialize";
                object response=initialize?(object)new {jsonrpc="2.0",id,result=new {echo=CodexRpcPeer.String(CodexRpcPeer.Object(request,"params"),"text")}}
                    :new {jsonrpc="2.0",id,error=new {code=-32000,message="fixture auth error"}};
                Console.WriteLine(serializer.Serialize(response));
            }
            return 0;
        }
    }
}
