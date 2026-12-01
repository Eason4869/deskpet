using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu.Tests
{
    public static class CodexWorkProtocolTests
    {
        public static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--codex-fixture") return Fixture();
            try { Run().GetAwaiter().GetResult(); Console.WriteLine("Codex work protocol: passed"); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        static async Task Run()
        {
            string scratch = Path.Combine(Directory.GetCurrentDirectory(), "work", "codex-protocol-" + Guid.NewGuid().ToString("N"));
            var credentials = new CodexAccessLease { AccessToken = "fixture-token-not-secret", ProxyMode = "manual", ProxyAddress = "127.0.0.1:3210" };
            var manual = CodexWorkRun.StartInfo("codex.exe", scratch, scratch, "fixture", credentials, false);
            if (manual.EnvironmentVariables["HTTPS_PROXY"] != "http://127.0.0.1:3210/" ||
                manual.EnvironmentVariables["DESKPET_CODEX_ACCESS_TOKEN"] != credentials.AccessToken ||
                manual.Arguments.Contains(credentials.AccessToken) || !manual.Arguments.Contains("features.shell_tool=false") ||
                !manual.Arguments.Contains("shell_environment_policy.inherit=none"))
                throw new Exception("Manual proxy, runtime-only token and disabled command policy must be enforced together.");
            credentials.ProxyMode = "direct";
            var direct = CodexWorkRun.StartInfo("codex.exe", scratch, scratch, "fixture", credentials, true);
            if (direct.EnvironmentVariables["HTTPS_PROXY"] != null || !direct.Arguments.Contains("features.system_proxy_fallback=false"))
                throw new Exception("Direct connection must not inherit a proxy from the shell.");
            var started = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--codex-fixture");
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            using (var peer = new CodexRpcPeer(started))
            {
                var notifications = new List<string>();
                var known = new TaskCompletionSource<bool>();
                peer.Notification = (method, data) =>
                {
                    notifications.Add(method);
                    if (method == "turn/completed") known.TrySetResult(true);
                };
                peer.ServerRequest = (method, data) => Task.FromResult<object>(new { decision = method == "item/fileChange/requestApproval" ? "decline" : "cancel" });
                var result = await peer.CallAsync("turn/start", new { threadId = "th-a" }, timeout.Token);
                if (CodexRpcPeer.String(result, "accepted") != "yes") throw new Exception("Reply must match the outgoing request id.");
                using (timeout.Token.Register(() => known.TrySetCanceled())) await known.Task;
                if (String.Join(",", notifications) != "item/started,turn/completed") throw new Exception("Notifications must be received in wire order.");
            }
        }

        static int Fixture()
        {
            var codec = new JavaScriptSerializer();
            var request = (Dictionary<string, object>)codec.DeserializeObject(Console.ReadLine());
            Console.WriteLine(codec.Serialize(new { method = "item/started", @params = new { threadId = "th-a", turnId = "turn-1" } }));
            Console.WriteLine(codec.Serialize(new { id = "approval-1", method = "item/fileChange/requestApproval", @params = new { threadId = "th-a" } }));
            Console.WriteLine(codec.Serialize(new { id = request["id"], result = new { accepted = "yes" } }));
            var decision = (Dictionary<string, object>)codec.DeserializeObject(Console.ReadLine());
            if (!Equals(decision["id"], "approval-1") || !codec.Serialize(decision).Contains("decline")) return 2;
            Console.WriteLine(codec.Serialize(new { method = "turn/completed", @params = new { threadId = "th-a", turnId = "turn-1" } }));
            if (Console.ReadLine() != null) return 3;
            return 0;
        }
    }
}
