using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal sealed class CodexRpcPeer : IDisposable
    {
        internal const int MaximumJsonLength = 8 * 1024 * 1024;
        internal const string AuthenticationError = "acp_auth_required";
        internal const string UnsupportedMethodError = "acp_unsupported_method";
        internal const string CodexUsageUnauthorized = "codex_usage_unauthorized";
        internal const string CodexUsageLoginRequired = "codex_usage_login_required";
        readonly WindowsCommandRunner.StdioProcess process;
        readonly TextWriter input;
        readonly TextReader output;
#if PORTABLE
        readonly Process portableProcess;
#endif
        readonly object gate = new object();
        readonly Dictionary<string, TaskCompletionSource<IDictionary<string, object>>> calls = new Dictionary<string, TaskCompletionSource<IDictionary<string, object>>>();
        readonly Dictionary<string, CancellationTokenSource> requests = new Dictionary<string, CancellationTokenSource>();
        readonly TaskCompletionSource<bool> closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception failure;
        int nextId, disposed;
        internal Action<string, IDictionary<string, object>> Notification;
        internal Func<string, IDictionary<string, object>, CancellationToken, Task<object>> ServerRequest;
        internal Task Closed { get { return closed.Task; } }

        readonly bool jsonRpc2;
        internal CodexRpcPeer(ProcessStartInfo start, bool jsonRpc2=false)
        {
            this.jsonRpc2=jsonRpc2;
#if PORTABLE
            if (!WindowsCommandRunner.IsWindowsHost)
            {
                start.UseShellExecute = false;
                start.RedirectStandardInput = true;
                start.RedirectStandardOutput = true;
                start.RedirectStandardError = true;
                start.StandardInputEncoding = new UTF8Encoding(false);
                start.StandardOutputEncoding = new UTF8Encoding(false);
                portableProcess = Process.Start(start) ?? throw Error();
                input = portableProcess.StandardInput;
                output = portableProcess.StandardOutput;
                portableProcess.BeginErrorReadLine();
            }
            else
#endif
            {
                // .NET Framework's implicit Console.InputEncoding writer can send a UTF-8
                // preamble before application code writes to StandardInput.
                var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (DictionaryEntry entry in start.EnvironmentVariables)
                    environment[(string)entry.Key] = (string)entry.Value;
                process = WindowsCommandRunner.StartStdioRaw(start.FileName, start.Arguments, start.WorkingDirectory, environment);
                input = process.Input;
                output = process.Output;
            }
            var read = Task.Run(() => ReadAsync());
        }

        static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = MaximumJsonLength }; }
        static ApiException Error() { return new ApiException(TextResources.Get("codexWork.protocolError")); }

        internal static ApiException ReplyConnectionClosed()
        { return new ApiException(TextResources.Get("codexWork.protocolError"),"transient"); }

        internal async Task<IDictionary<string, object>> CallAsync(string method, object parameters, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            int id = Interlocked.Increment(ref nextId);
            string key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var reply = new TaskCompletionSource<IDictionary<string, object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (gate)
            {
                if (failure != null) throw failure;
                calls.Add(key, reply);
            }
            try
            {
                Write(new { id, method, @params = parameters });
                using (cancel.Register(() => reply.TrySetCanceled())) return await reply.Task.ConfigureAwait(false);
            }
            finally { lock (gate) calls.Remove(key); }
        }

        internal void Notify(string method) { Write(new { method }); }

        void Write(object message)
        {
            lock (gate)
            {
                if (failure != null) throw failure;
                var json = Serializer().Serialize(message);
                if (jsonRpc2) json = "{\"jsonrpc\":\"2.0\"," + json.Substring(1);
                try { input.WriteLine(json); input.Flush(); }
                catch(IOException) { throw ReplyConnectionClosed(); }
            }
        }

        async Task ReadAsync()
        {
            try
            {
                for (;;)
                {
                    string line = await output.ReadLineAsync().ConfigureAwait(false);
                    if (line == null) break;
                    var item = Serializer().DeserializeObject(line) as IDictionary<string, object>;
                    if (item == null) throw Error();
                    string method = String(item, "method");
                    object id = Value(item, "id");
                    var parameters = Object(item, "params");
                    if (method.Length > 0)
                    {
                        if (id != null) { var response = AnswerAsync(id, method, parameters); }
                        else
                        {
                            if (method == "serverRequest/resolved") CancelRequest(Value(parameters, "requestId"));
                            if (Notification != null) Notification(method, parameters);
                        }
                        continue;
                    }
                    if (id == null) continue;
                    TaskCompletionSource<IDictionary<string, object>> call;
                    lock (gate) calls.TryGetValue(Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture), out call);
                    if (call == null) continue;
                    if (Value(item, "error") != null) {
                        if(jsonRpc2) {
                            var problem=Object(item,"error");
                            int code;
                            int.TryParse(Convert.ToString(Value(problem,"code"),System.Globalization.CultureInfo.InvariantCulture),out code);
                            string message=code==-32000?TextResources.Get("modelSettings.subscription.signIn"):code==-32601?TextResources.Get("modelSettings.subscription.unsupportedOperation"):TextResources.Get("modelSettings.subscription.requestRejected");
                            string category=code==-32000?AuthenticationError:code==-32601?UnsupportedMethodError:"acp_rejected";
                            call.TrySetException(new ApiException(message+(code==0?"":" (ACP "+code+")"),category));
                        }
                        else call.TrySetException(new ApiException(TextResources.Get("codexWork.protocolError"), CodexErrorCode(Object(item,"error"))));
                    }
                    else call.TrySetResult(Object(item, "result"));
                }
                Fail(ReplyConnectionClosed());
            }
            catch (IOException) { Fail(ReplyConnectionClosed()); }
            catch (Exception error) { Fail(error is ApiException ? error : Error()); }
        }

        static string CodexErrorCode(IDictionary<string,object> problem)
        {
            string message=String(problem,"message");
            object code=Value(problem,"code");
            if(Equals(code,-32600) && (message=="codex account authentication required to read rate limits" ||
                message=="chatgpt authentication required to read rate limits"))return CodexUsageLoginRequired;
            const string prefix="failed to fetch codex rate limits: GET ";
            const string unauthorized=" failed: 401 Unauthorized";
            // Read only the runtime's leading HTTP status. The rest can contain a private response body.
            if(Equals(code,-32603) && message.StartsWith(prefix,StringComparison.Ordinal))
            {
                int endOfUrl=message.IndexOf(' ',prefix.Length);
                if(endOfUrl>prefix.Length && string.CompareOrdinal(message,endOfUrl,unauthorized,0,unauthorized.Length)==0)
                    return CodexUsageUnauthorized;
            }
            return "codex_rpc_rejected";
        }

        async Task AnswerAsync(object id, string method, IDictionary<string, object> parameters)
        {
            string key = RequestKey(id);
            using (var lifetime = new CancellationTokenSource())
            {
                lock (gate)
                {
                    if (failure != null || requests.ContainsKey(key)) return;
                    requests[key] = lifetime;
                }
            try
            {
                var handler = ServerRequest;
                if (handler == null)
                    Write(new { id, error = new { code = -32601, message = "Unsupported client request" } });
                else
                {
                    var decision = await handler(method, parameters, lifetime.Token).ConfigureAwait(false);
                    if (!lifetime.IsCancellationRequested) Write(new { id, result = decision });
                }
            }
            catch (OperationCanceledException)
            {
                try
                {
                    if(!lifetime.IsCancellationRequested)
                    {
                        object result=new {decision="cancel"};
#if !PORTABLE
                        if (method=="item/tool/call") result=CodexWorkRun.DevelopmentReply("",false,null);
#endif
                        Write(new {id,result});
                    }
                }
                catch (Exception) { Fail(Error()); }
            }
            catch (NotSupportedException) {
                try { Write(new {id,error=new {code=-32601,message="Unsupported client request"}}); }
                catch(Exception) { Fail(Error()); }
            }
            catch (Exception) { Fail(Error()); }
            finally { lock (gate) requests.Remove(key); }
            }
        }

        static string RequestKey(object id)
        {
            return (id is string ? "s:" : "n:") + Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture);
        }

        void CancelRequest(object id)
        {
            CancellationTokenSource pending;
            lock (gate) requests.TryGetValue(RequestKey(id), out pending);
            Stop(pending);
        }

        static void Stop(CancellationTokenSource pending)
        {
            if (pending == null) return;
            try { pending.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        void Fail(Exception error)
        {
            CancellationTokenSource[] unanswered;
            lock (gate)
            {
                if (failure != null) return;
                failure = error;
                foreach (var pending in calls.Values) pending.TrySetException(error);
                unanswered = new List<CancellationTokenSource>(requests.Values).ToArray();
            }
            foreach (var pending in unanswered) Stop(pending);
            closed.TrySetResult(true);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            Fail(Error());
            try
            {
                input.Dispose();
#if PORTABLE
                if (portableProcess != null && !portableProcess.WaitForExit(1500)) portableProcess.Kill(true);
#endif
                if (process != null) process.WaitForExit(1500);
            }
            catch (InvalidOperationException) { }
            catch (IOException) { }
            catch (System.ComponentModel.Win32Exception) { }
            finally
            {
                if (process != null) process.Dispose();
#if PORTABLE
                if (portableProcess != null) portableProcess.Dispose();
#endif
            }
        }

        internal static object Value(IDictionary<string, object> data, string key)
        {
            object result;
            return data != null && data.TryGetValue(key, out result) ? result : null;
        }

        internal static IDictionary<string, object> Object(IDictionary<string, object> data, string key)
        {
            return Value(data, key) as IDictionary<string, object>;
        }

        internal static string String(IDictionary<string, object> data, string key)
        {
            return Value(data, key) as string ?? "";
        }
    }
}
