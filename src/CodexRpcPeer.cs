using System;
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
        readonly Process process;
        readonly object gate = new object();
        readonly Dictionary<string, TaskCompletionSource<IDictionary<string, object>>> calls = new Dictionary<string, TaskCompletionSource<IDictionary<string, object>>>();
        readonly TaskCompletionSource<bool> closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception failure;
        int nextId, disposed;
        internal Action<string, IDictionary<string, object>> Notification;
        internal Func<string, IDictionary<string, object>, Task<object>> ServerRequest;
        internal Task Closed { get { return closed.Task; } }

        internal CodexRpcPeer(ProcessStartInfo start)
        {
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardInput = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            start.StandardOutputEncoding = new UTF8Encoding(false);
            start.StandardErrorEncoding = new UTF8Encoding(false);
            process = new Process { StartInfo = start };
            try
            {
                process.ErrorDataReceived += delegate { };
                if (!process.Start()) throw Error();
                process.BeginErrorReadLine();
                var read = Task.Run(() => ReadAsync());
            }
            catch
            {
                process.Dispose();
                throw;
            }
        }

        static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }; }
        static ApiException Error() { return new ApiException(TextResources.Get("codexWork.protocolError")); }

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
                process.StandardInput.WriteLine(Serializer().Serialize(message));
                process.StandardInput.Flush();
            }
        }

        async Task ReadAsync()
        {
            try
            {
                for (;;)
                {
                    string line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false);
                    if (line == null) break;
                    var item = Serializer().DeserializeObject(line) as IDictionary<string, object>;
                    if (item == null) throw Error();
                    string method = String(item, "method");
                    object id = Value(item, "id");
                    var parameters = Object(item, "params");
                    if (method.Length > 0)
                    {
                        if (id != null) { var response = AnswerAsync(id, method, parameters); }
                        else if (Notification != null) Notification(method, parameters);
                        continue;
                    }
                    if (id == null) continue;
                    TaskCompletionSource<IDictionary<string, object>> call;
                    lock (gate) calls.TryGetValue(Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture), out call);
                    if (call == null) continue;
                    if (Value(item, "error") != null) call.TrySetException(Error());
                    else call.TrySetResult(Object(item, "result"));
                }
                Fail(Error());
            }
            catch (Exception error) { Fail(error is ApiException ? error : Error()); }
        }

        async Task AnswerAsync(object id, string method, IDictionary<string, object> parameters)
        {
            try
            {
                var handler = ServerRequest;
                if (handler == null)
                    Write(new { id, error = new { code = -32601, message = "Unsupported client request" } });
                else
                    Write(new { id, result = await handler(method, parameters).ConfigureAwait(false) });
            }
            catch (OperationCanceledException)
            {
                try { Write(new { id, result = new { decision = "cancel" } }); }
                catch (Exception) { Fail(Error()); }
            }
            catch (Exception) { Fail(Error()); }
        }

        void Fail(Exception error)
        {
            lock (gate)
            {
                if (failure != null) return;
                failure = error;
                foreach (var pending in calls.Values) pending.TrySetException(error);
            }
            closed.TrySetResult(true);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            Fail(Error());
            try
            {
                process.StandardInput.Close();
                if (!process.WaitForExit(1500)) process.Kill();
            }
            catch (InvalidOperationException) { }
            catch (IOException) { }
            catch (System.ComponentModel.Win32Exception) { }
            finally { process.Dispose(); }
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
