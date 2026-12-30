using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal sealed class CodexWorkRun
    {
        const string TokenVariable = "DESKPET_CODEX_ACCESS_TOKEN";
        internal const int ToolsetVersion = 393;
        internal static int ToolsetVersionFor(AgentWorkspace workspace)
        {
            int version=(workspace.HasWorkMailTools?ToolsetVersion:ToolsetVersion-1)+(workspace.HasWorkPluginDraftTool?2:0);
            return version+(workspace.HasWorkCompletion?4:0)+(workspace.QuestionProvider!=null?8:0)+
                (workspace.RepositoryToolAvailable("github_clone_repository")?16:0)+(workspace.HasWorkSkills?32:0)+
                (workspace.CanOfferProjectRepositoryLink?64:0)+workspace.LocalSubagentMask;
        }
        const string ProjectExecutionInstructions =
            "This is a DeskPet Work conversation. Use DeskPet's deskpet_list_files, deskpet_read_file, deskpet_write_file and deskpet_edit_file for project files. " +
            "If the user asks for a runnable EXE, create the actual source and build entry in the workspace. Use deskpet_build_project, inspect its exit code and verify the produced EXE. " +
            "An empty directory needs a project file or Build.ps1 before it can build. Resolve tool failures and retry when possible. " +
            "If a user approval is needed, request it through the tool. Only report a runnable artifact when you have verified its real path. Do not substitute a pasted build script for the requested artifact. " +
            "For a request to verify or play an app visually, call deskpet_launch_app with playtest=true. Use the initial window image if returned, and deskpet_capture_app for fresh frames. " +
            "Read the control tree with deskpet_inspect_app; window handles are valid only for this task. Work snapshots are independent of pet screen observation. " +
            "Only call deskpet_capture_screen when the user explicitly requests the entire desktop. It needs separate one-time approval.";
        readonly AgentWorkspace workspace;
        readonly AgentSessionModel session;
        readonly CodexAccessLease lease;
        readonly IAgentApprovalProvider approvals;
        readonly IAgentQuestionProvider questions;
        readonly PetSettings settings;
        readonly Action<string> text;
        readonly Action<AgentToolEvent> tool;
        readonly Action<int,int> contextUsage;
        readonly HashSet<string> finished = new HashSet<string>(StringComparer.Ordinal);
        readonly Dictionary<string, string> activeItems = new Dictionary<string, string>(StringComparer.Ordinal);
        TaskCompletionSource<IDictionary<string, object>> completion = NewTurnCompletion();
        readonly StringBuilder answer = new StringBuilder();
        readonly HashSet<string> streamed = new HashSet<string>(StringComparer.Ordinal);
        readonly SemaphoreSlim developmentCalls = new SemaphoreSlim(1,1);
        readonly ConcurrentDictionary<string,byte> retiredTurns=new ConcurrentDictionary<string,byte>(StringComparer.Ordinal);
        string threadId, turnId, taskId, activeRunId;
        volatile bool unresolvedBuildFailure;

        static TaskCompletionSource<IDictionary<string,object>> NewTurnCompletion()
        {return new TaskCompletionSource<IDictionary<string,object>>(TaskCreationOptions.RunContinuationsAsynchronously);}

        internal CodexWorkRun(AgentWorkspace workspace, AgentSessionModel session, CodexAccessLease lease,
            IAgentApprovalProvider approvals, IAgentQuestionProvider questions, PetSettings settings,
            Action<string> text, Action<AgentToolEvent> tool, Action<int,int> contextUsage)
        {
            this.workspace = workspace;
            this.session = session;
            this.lease = lease;
            this.approvals = approvals;
            this.questions = questions;
            this.settings = settings;
            this.text = text;
            this.tool = tool;
            this.contextUsage = contextUsage;
        }

        internal static bool ThreadMatchesDirectory(CodexWorkBinding binding, string directory)
        {
            return binding != null && ProjectCatalogStore.SameWorkDirectory(binding.WorkDirectory, directory);
        }

        internal async Task<string> RunAsync(CodexWorkBinding binding, string input, IList<ChatMessage> messages,
            int modelCapacity, string applicationData, Action<string> saveThread, Action<string> setIssue, CancellationToken cancel)
        {
            // Starting a new thread copies local conversation context while
            // binding the remote process and tools to the newly selected root.
            bool firstTurn = !settings.SaveChatHistory || String.IsNullOrEmpty(binding.ThreadId) ||
                binding.ToolsetVersion != ToolsetVersionFor(workspace) || !ThreadMatchesDirectory(binding, workspace.Root);
            var dynamicTools = firstTurn ? workspace.DevelopmentToolsForCodex() : new object[0];
            string instructions = firstTurn ? ProjectExecutionInstructions + workspace.DevelopmentExecutionGuidance(true) + workspace.PluginDraftGuidance(true) +
                workspace.WorkExecutionGuidance(true)+workspace.RepositoryGuidance(true)+"\n\n" +
                String.Join("\n\n", messages.Where(message => message.Role == "system").Select(message => message.Content)) : "";
            int overheadTokens = firstTurn ? AgentContextBudget.EstimateTokens(dynamicTools.Concat(new object[] { instructions })) : 0;
            var data = BuildInput(input, messages, firstTurn, modelCapacity, overheadTokens);
            bool allowShell = settings.AgentTerminalPolicy == AgentTerminalPolicy.Sandboxed;
            object approvalPolicy = settings.AgentPlanMode ? (object)"never" :
                new { granular = new { sandbox_approval = false, rules = true, mcp_elicitations = false, request_permissions = false, skill_approval = false } };
            CodexRpcPeer launched;
            using (var verified = CodexRuntimeLocator.FindVerified())
            {
                if (verified == null) throw new ApiException(TextResources.Get("codexWork.runtimeUnavailable"));
                launched = new CodexRpcPeer(StartInfo(verified.Path, workspace.Root, applicationData, binding.RegistrationId, lease, allowShell));
            }
            using (var peer = launched)
            {
                using (var startup = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    startup.CancelAfter(TimeSpan.FromSeconds(35));
                    await InitializeAsync(peer, startup.Token).ConfigureAwait(false);
                    object arguments = firstTurn ? (object)new
                    {
                        model = binding.Model, cwd = workspace.Root,
                        developerInstructions = instructions,
                        sandbox = settings.AgentPlanMode ? "read-only" : "workspace-write",
                        approvalPolicy,
                        dynamicTools,
                        ephemeral = !settings.SaveChatHistory
                    } : new { threadId = binding.ThreadId, cwd = workspace.Root, model = binding.Model, excludeTurns = true };
                    var loaded = await peer.CallAsync(firstTurn ? "thread/start" : "thread/resume", arguments, startup.Token).ConfigureAwait(false);
                    threadId = CodexRpcPeer.String(CodexRpcPeer.Object(loaded, "thread"), "id");
                    if (String.IsNullOrEmpty(threadId) || !firstTurn && threadId != binding.ThreadId) throw ProtocolError();
                    if (firstTurn && settings.SaveChatHistory) saveThread(threadId);
                }

                return await RunPreparedTurnsAsync(peer,threadId,binding,data,approvalPolicy,setIssue,cancel).ConfigureAwait(false);
            }
        }

        internal async Task<string> RunPreparedTurnsAsync(CodexRpcPeer peer,string initializedThreadId,CodexWorkBinding binding,
            IList<object> data,object approvalPolicy,Action<string> setIssue,CancellationToken cancel)
        {
            threadId=initializedThreadId;
            taskId=workspace.TaskState.Id;
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                using(var turnCancellation=CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    string continuation=await RunTurnAsync(peer,binding,data,approvalPolicy,setIssue,turnCancellation,cancel).ConfigureAwait(false);
                    if(continuation==null)return answer.ToString();
                    retiredTurns.TryAdd(turnId,0);
                    turnId=null;
                    completion=NewTurnCompletion();
                    if(answer.Length>0)Append("\n\n");
                    data=new object[]{new {type="text",text=continuation}};
                }
            }
        }

        async Task<string> RunTurnAsync(CodexRpcPeer peer,CodexWorkBinding binding,IList<object> data,object approvalPolicy,
            Action<string> setIssue,CancellationTokenSource turnCancellation,CancellationToken cancel)
        {
            string runId = "turn-" + Guid.NewGuid().ToString("N");
            activeRunId = runId;
            peer.Notification = ReadNotification;
            peer.ServerRequest = async (method, parameters, requestCancel) =>
            {
                using (var prompt = CancellationTokenSource.CreateLinkedTokenSource(turnCancellation.Token, requestCancel))
                    return await AnswerRequest(method, parameters, prompt.Token).ConfigureAwait(false);
            };
            workspace.RecordModelRequest();
            workspace.RecordCodexOperation(session, taskId, runId, "codex.turn", null, false);
            // The native Windows sandbox supports OS-account reads plus project writes.
            // Restricted-read legacy fields are rejected by supported Windows runtimes.
            object sandbox = settings.AgentPlanMode ? (object)new { type = "readOnly", networkAccess = false } :
                new { type = "workspaceWrite", writableRoots = new[] { workspace.Root }, networkAccess = false, excludeTmpdirEnvVar = true, excludeSlashTmp = true };
            using (var startTurn = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                startTurn.CancelAfter(TimeSpan.FromSeconds(35));
                IDictionary<string, object> response;
                try
                {
                    response = await peer.CallAsync("turn/start", new
                    {
                        threadId, input = data, cwd = workspace.Root, model = binding.Model,
                        approvalPolicy, sandboxPolicy = sandbox, effort = ThinkingStrengthSetting.CodexEffort(settings.ThinkingStrength)
                    }, startTurn.Token).ConfigureAwait(false);
                }
                catch (ApiException error)
                {
                    // A correlated rejection before any turn event is definitive.
                    if (error.Code == "codex_rpc_rejected" && turnId == null)
                        workspace.RecordCodexOperation(session, taskId, runId, "codex.turn", null, true, true);
                    throw;
                }
                string confirmed = CodexRpcPeer.String(CodexRpcPeer.Object(response, "turn"), "id");
                if (String.IsNullOrEmpty(confirmed) || turnId != null && turnId != confirmed) throw ProtocolError();
                turnId = confirmed;
            }

            var canceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (cancel.Register(() => canceled.TrySetResult(true)))
            {
                while (!completion.Task.IsCompleted)
                {
                    var tick = Task.Delay(600);
                    var next = await Task.WhenAny(completion.Task, peer.Closed, canceled.Task, tick).ConfigureAwait(false);
                    if (next == completion.Task) break;
                    if (next == peer.Closed) throw CodexRpcPeer.ReplyConnectionClosed();
                    if (next == canceled.Task)
                    {
                        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                        {
                            await peer.CallAsync("turn/interrupt", new { threadId, turnId }, stop.Token).ConfigureAwait(false);
                            await Task.WhenAny(completion.Task, peer.Closed, Task.Delay(TimeSpan.FromSeconds(8))).ConfigureAwait(false);
                        }
                        if (!completion.Task.IsCompleted) throw new OperationCanceledException(cancel);
                        break;
                    }
                    var guidance = workspace.TakeGuidanceAsync == null ? null : await workspace.TakeGuidanceAsync(cancel).ConfigureAwait(false);
                    if (guidance != null)
                    {
                        foreach (var followUp in guidance.Where(message => message.Role == "user"))
                            await peer.CallAsync("turn/steer", new { threadId, expectedTurnId = turnId, input = BuildInput(followUp.Content, new[] { followUp }) }, cancel).ConfigureAwait(false);
                    }
                }
            }
            turnCancellation.Cancel();
            var final = await completion.Task.ConfigureAwait(false);
            string outcome = CodexRpcPeer.String(final, "status");
            workspace.RecordCodexOperation(session, taskId, runId, "codex.turn", null, true, outcome != "completed");
            if (workspace.HasCodexPending(taskId)) throw new ApiException(TextResources.Get("workTaskStatus.reconciliation"));
            cancel.ThrowIfCancellationRequested();
            if(outcome=="interrupted")
            {
                var continuation=await workspace.WorkContinuationAsync(cancel,
                    "The provider interrupted the turn. Reuse verified progress and continue the same task.").ConfigureAwait(false);
                if(continuation!=null)return continuation;
                throw new ApiException(TextResources.Get("codexWork.turnFailed"),AgentWorkCompletion.InterruptedCode);
            }
            if (outcome != "completed" || unresolvedBuildFailure)
            {
                var error = CodexRpcPeer.Object(final, "error");
                string kind = CodexRpcPeer.String(error, "codexErrorInfo");
                if (kind == "unauthorized") { setIssue("reauthorize"); throw new ApiException(TextResources.Get("codexWork.connect")); }
                if (kind == "usageLimitExceeded") { setIssue("limit"); throw new ApiException(TextResources.Get("codexWork.limit")); }
                var continuation=await workspace.WorkContinuationAsync(cancel,unresolvedBuildFailure?
                    "The build tool last reported a failure. Inspect the error, fix it and build again when feasible.":
                    "The provider turn failed before delivery. Reuse verified progress and try a different approach.").ConfigureAwait(false);
                if(continuation!=null)return continuation;
                throw new ApiException(TextResources.Get("codexWork.turnFailed"));
            }
            return await workspace.WorkContinuationAsync(cancel).ConfigureAwait(false);
        }

        internal static async Task InitializeAsync(CodexRpcPeer peer, CancellationToken cancel)
        {
            // The server gates granular approvals on this per-connection capability.
            await peer.CallAsync("initialize", new {
                clientInfo = new { name = "deskpet", title = "DeskPet", version = ReleaseInfo.DisplayVersion },
                capabilities = new { experimentalApi = true }
            }, cancel).ConfigureAwait(false);
            peer.Notify("initialized");
        }

        internal IList<object> BuildInput(string input, IList<ChatMessage> messages, bool includePriorMessages = false,
            int modelCapacity = 0, int overheadTokens = 0)
        {
            var entries = new List<object>();
            var builder = new StringBuilder(input ?? "");
            var facts = new AgentTaskMemory(workspace.Root).ForPrompt();
            if (facts.Length > 0) builder.Append("\n\n").Append(facts);
            var user = messages.LastOrDefault(item => item.Role == "user");
            if (user != null && user.Attachments != null)
                foreach (var file in user.Attachments)
                {
                    if (file.IsImage && !String.IsNullOrEmpty(file.Data))
                        entries.Add(new { type = "image", url = "data:" + file.MediaType + ";base64," + file.Data });
                    else if (!String.IsNullOrEmpty(file.Text))
                        builder.Append("\n\n").Append(file.Name).Append("\n").Append(file.Text);
                    else throw new ApiException(TextResources.Get("codexWork.attachment"));
                }
            entries.Insert(0, new { type = "text", text = builder.ToString() });
            if (includePriorMessages) IncludePriorContext(entries, builder.ToString(), messages, user, modelCapacity, overheadTokens);
            return entries;
        }

        void IncludePriorContext(List<object> entries, string current, IList<ChatMessage> messages, ChatMessage user,
            int modelCapacity, int overheadTokens)
        {
            var lines = new List<KeyValuePair<string, string>>();
            foreach (var message in messages)
            {
                if (ReferenceEquals(message, user)) break;
                if (message.Role != "user" && message.Role != "assistant") continue;
                lines.Add(new KeyValuePair<string, string>(message.Role + ": ", Redact(message.Content ?? "", Int32.MaxValue)));
                if (message.Attachments == null) continue;
                foreach (var file in message.Attachments)
                    lines.Add(new KeyValuePair<string, string>("  Attachment " + Redact(file.Name ?? "", Int32.MaxValue) + ": ",
                        String.IsNullOrEmpty(file.Text) ? "[original file not included]" : Redact(file.Text, Int32.MaxValue)));
            }
            if (lines.Count == 0) return;

            int capacity = modelCapacity > 0 ? modelCapacity : settings.AgentContextTokenLimit;
            int remainingTokens = AgentContextPolicy.Resolve(capacity, overheadTokens).InputBudget - AgentContextBudget.EstimateTokens(entries);
            if (remainingTokens <= 0) return;
            var json = new JavaScriptSerializer { MaxJsonLength = CodexRpcPeer.MaximumJsonLength };
            int remainingWire;
            try { remainingWire = CodexRpcPeer.MaximumJsonLength - json.Serialize(entries).Length - 4096; }
            catch (InvalidOperationException) { return; }
            if (remainingWire <= 0) return;

            Func<string, bool> fits = context =>
            {
                if (Encoding.UTF8.GetByteCount(context) > remainingTokens * 3) return false;
                try { return json.Serialize(context).Length - 2 <= remainingWire; }
                catch (InvalidOperationException) { return false; }
            };
            Func<int, bool, string> format = (limit, compacted) =>
                "Prior messages in this work session:\n" + (compacted ? "[History shortened to fit the model context.]\n" : "") +
                String.Join("\n", lines.Select(line => line.Key + PreviewHistoryLine(line.Value, limit))) + "\n\nCurrent request:\n";

            string history = format(Int32.MaxValue, false);
            if (!fits(history))
            {
                const int minimumExcerpt = 16;
                while (lines.Count > 0 && !fits(format(minimumExcerpt, true))) lines.RemoveAt(0);
                if (lines.Count == 0) return;
                int low = minimumExcerpt, high = lines.Max(line => line.Value.Length);
                while (low < high)
                {
                    int middle = low + (high - low + 1) / 2;
                    if (fits(format(middle, true))) low = middle;
                    else high = middle - 1;
                }
                history = format(low, true);
            }
            entries[0] = new { type = "text", text = history + current };
        }

        static string PreviewHistoryLine(string value, int limit)
        {
            if (value.Length <= limit) return value;
            const string gap = " […] ";
            int head = (limit - gap.Length) / 2;
            int tail = value.Length - (limit - gap.Length - head);
            if (Char.IsHighSurrogate(value[head - 1])) head--;
            if (Char.IsLowSurrogate(value[tail])) tail++;
            return value.Substring(0, head) + gap + value.Substring(tail);
        }

        void ReadNotification(string method, IDictionary<string, object> data)
        {
            if (CodexRpcPeer.String(data, "threadId") != threadId || completion.Task.IsCompleted) return;
            var turn = CodexRpcPeer.Object(data, "turn");
            string turnKey = turn == null ? CodexRpcPeer.String(data, "turnId") : CodexRpcPeer.String(turn, "id");
            if (String.IsNullOrEmpty(turnKey) || retiredTurns.ContainsKey(turnKey) || turnId != null && turnId != turnKey) return;
            if (method == "thread/tokenUsage/updated")
            {
                int tokens, capacity;
                if (turnId != null && contextUsage != null && TryReadContextUsage(data, out tokens, out capacity))
                    contextUsage(tokens, capacity);
                return;
            }
            if (turnId == null) turnId = turnKey;
            if (method == "turn/completed") { completion.TrySetResult(turn); return; }
            if (method == "item/agentMessage/delta")
            {
                streamed.Add(CodexRpcPeer.String(data, "itemId"));
                Append(CodexRpcPeer.String(data, "delta"));
                return;
            }
            if (method == "turn/plan/updated")
            {
                var plan = Values(data, "plan").Select(value => value as IDictionary<string, object>)
                    .Where(step => step != null).Take(20)
                    .Select(step => new AgentPlanStep { Text = Redact(CodexRpcPeer.String(step, "step"), 250), Status = PlanStep(CodexRpcPeer.String(step, "status")) });
                workspace.SetCodexPlan(plan);
                return;
            }
            if (method != "item/started" && method != "item/completed") return;
            var item = CodexRpcPeer.Object(data, "item");
            string kind = CodexRpcPeer.String(item, "type"), id = CodexRpcPeer.String(item, "id");
            if (id.Length == 0 || id.Length > 256) return;
            bool terminal = method == "item/completed";
            if (terminal && !finished.Add(id) || !terminal && finished.Contains(id)) return;
            if (kind == "agentMessage" && terminal && !streamed.Contains(id)) Append(CodexRpcPeer.String(item, "text"));
            if (kind != "commandExecution" && kind != "fileChange" && kind != "webSearch") return;
            string label = kind == "commandExecution" ? Redact(CodexRpcPeer.String(item, "command"), 2000) :
                kind == "webSearch" ? Redact(CodexRpcPeer.String(item, "query"), 500) :
                String.Join(", ", Values(item, "changes").Select(change => SafePath(CodexRpcPeer.String(change as IDictionary<string, object>, "path"))).Where(path => path != null).Take(4).Select(Path.GetFileName));
            if (!terminal && activeItems.ContainsKey(id)) return;
            if (terminal) activeItems.Remove(id);
            else activeItems.Add(id, kind);
            string status=CodexRpcPeer.String(item,"status");
            bool successful=status=="completed" || kind=="webSearch" && status.Length==0;
            workspace.RecordCodexOperation(session, taskId, id, "codex." + kind, label, terminal, !successful);
            string activityStatus=!terminal?"running":successful?"complete":status=="declined"?"skipped":status=="cancelled"?"cancelled":"error";
            var activity = new AgentToolEvent { Id = id, Name = "codex." + kind, Summary = label, Status = activityStatus };
            workspace.RecordTool(activity, terminal ? Redact(CodexRpcPeer.String(item, "aggregatedOutput"), 24000) : null);
            tool(activity);
            if (terminal && kind == "commandExecution")
            {
                object reportedExit = CodexRpcPeer.Value(item, "exitCode");
                workspace.RecordDeliveryCommand(new AgentDeliveryRecord
                {
                    Id = id, Label = label.Length > 0 ? label : "Codex", ExitCode = reportedExit is int ? (int?)reportedExit : null,
                    FinishedUtc = DateTime.UtcNow, NotRun = CodexRpcPeer.String(item, "status") == "declined"
                });
            }
            if (terminal && successful && kind == "fileChange")
                foreach (var change in Values(item, "changes"))
                {
                    var file = change as IDictionary<string, object>;
                    string path = SafePath(CodexRpcPeer.String(file, "path"));
                    if (path != null) workspace.RecordCodexChange(path, id, Redact(CodexRpcPeer.String(file, "diff"), 8192));
                }
        }

        internal static bool TryReadContextUsage(IDictionary<string,object> data,out int tokens,out int capacity)
        {
            var usage=CodexRpcPeer.Object(data,"tokenUsage");
            var last=CodexRpcPeer.Object(usage,"last");
            if(!ContextUsageSnapshot.TryReadCount(CodexRpcPeer.Value(usage,"modelContextWindow"),out capacity))capacity=0;
            return ContextUsageSnapshot.TryReadCount(CodexRpcPeer.Value(last,"totalTokens"),out tokens);
        }

        void Append(string delta)
        {
            delta = Redact(delta, Math.Max(0, 50000 - answer.Length));
            if (delta.Length == 0) return;
            answer.Append(delta);
            text(delta);
        }

        async Task<object> AnswerRequest(string method, IDictionary<string, object> data, CancellationToken cancel)
        {
            string requestThread = CodexRpcPeer.String(data, "threadId"), requestTurn = CodexRpcPeer.String(data, "turnId");
            if(method=="item/tool/call")
            {
                if(requestThread!=threadId||requestTurn!=turnId||completion.Task.IsCompleted)
                    return DevelopmentReply(TextResources.Get("workDevice.development.unavailable"),false,null);
                await developmentCalls.WaitAsync(cancel).ConfigureAwait(false);
                try
                {
                    cancel.ThrowIfCancellationRequested();
                    return await AnswerDevelopmentToolAsync(data,cancel).ConfigureAwait(false);
                }
                finally{developmentCalls.Release();}
            }
            if (requestThread != threadId || requestTurn != turnId || completion.Task.IsCompleted) return new { decision = "cancel" };
            if (method == "item/tool/requestUserInput" && questions != null)
            {
                var answers = new Dictionary<string, object>();
                foreach (var raw in Values(data, "questions").Take(8))
                {
                    var question = raw as IDictionary<string, object>;
                    string id = CodexRpcPeer.String(question, "id");
                    if (String.IsNullOrEmpty(id) || answers.ContainsKey(id)) continue;
                    var choices = Values(question, "options").Select(option=>option as IDictionary<string,object>)
                        .Where(option=>CodexRpcPeer.String(option,"label").Length>0).Take(16).ToArray();
                    var labels = choices.Select(option=>Redact(CodexRpcPeer.String(option,"label"),500)).ToArray();
                    int recommended=Array.FindIndex(labels,label=>label.EndsWith("(Recommended)",StringComparison.OrdinalIgnoreCase)||
                        label.EndsWith("（推荐）",StringComparison.Ordinal));
                    var answer = await questions.AskAsync(new AgentQuestionRequest
                    {
                        SessionId = session.SessionId, TaskId = taskId, CallId = CodexRpcPeer.String(data, "itemId") + "." + id,
                        Question = Redact(CodexRpcPeer.String(question, "question"), 2048), Options = labels,
                        OptionDescriptions=choices.Select(option=>Redact(CodexRpcPeer.String(option,"description"),500)).ToArray(),
                        RecommendedOptionIndex=recommended<0?(int?)null:recommended,
                        IsSecret = Equals(CodexRpcPeer.Value(question, "isSecret"), true),
                        AllowFreeInput = Equals(CodexRpcPeer.Value(question, "isOther"), true) || choices.Length == 0
                    }, cancel).ConfigureAwait(false);
                    if(answer.Skipped)
                    {
                        answers[id]=new {answers=new string[0]};
                        continue;
                    }
                    string selected = answer.OptionIndex.HasValue ? CodexRpcPeer.String(choices[answer.OptionIndex.Value],"label") : answer.Text;
                    workspace.ConfirmRepositoryUserAnswer(selected,CodexRpcPeer.String(question,"question"));
                    answers[id] = new { answers = new[] { selected } };
                }
                return new { answers };
            }
            if (method != "item/commandExecution/requestApproval" && method != "item/fileChange/requestApproval") throw ProtocolError();
            string itemId = CodexRpcPeer.String(data, "itemId"), command = Redact(CodexRpcPeer.String(data, "command"), 2000);
            string cwd = CodexRpcPeer.String(data, "cwd"), grant = CodexRpcPeer.String(data, "grantRoot");
            if (settings.AgentPlanMode || approvals == null || String.IsNullOrEmpty(itemId) ||
                CodexRpcPeer.Value(data, "networkApprovalContext") != null || CodexRpcPeer.Value(data, "additionalPermissions") != null ||
                cwd.Length > 0 && SafePath(cwd) == null || grant.Length > 0 && SafePath(grant) == null ||
                method == "item/commandExecution/requestApproval" && settings.AgentTerminalPolicy != AgentTerminalPolicy.Sandboxed)
                return new { decision = "decline" };
            var decisions = Values(data, "availableDecisions").ToArray();
            if (decisions.Length > 0 && !decisions.Any(decision => Equals(decision, "accept"))) return new { decision = "decline" };
            var request = new AgentApprovalRequest
            {
                Id = String.IsNullOrEmpty(itemId) ? Guid.NewGuid().ToString("N") : itemId, SessionId = session.SessionId,
                ProjectId = session.ProjectId, TaskId = taskId, CallId = itemId, ToolName = "Codex",
                Action = method == "item/commandExecution/requestApproval" ? "command" : "file.write",
                Resource = cwd.Length == 0 ? workspace.Root : cwd, Arguments = command,
                ReviewReason = Redact(CodexRpcPeer.String(data, "reason"), 2048),
                IsolationDescription = TextResources.Get("codexWork.sandbox")
            };
            var cancellable = approvals as ICancellableAgentApprovalProvider;
            bool accepted = cancellable == null ?
                await AgentAuthorizationService.AwaitCancellation(approvals.ApproveAsync(request), cancel).ConfigureAwait(false) :
                await cancellable.ApproveAsync(request, cancel).ConfigureAwait(false);
            return new { decision = accepted ? "accept" : "decline" };
        }

        async Task<object> AnswerDevelopmentToolAsync(IDictionary<string,object> data,CancellationToken cancel)
        {
            string toolName=CodexRpcPeer.String(data,"tool"),id=CodexRpcPeer.String(data,"callId");
            var args=CodexRpcPeer.Object(data,"arguments");
            string prefix=AgentDevelopmentTools.CodexPrefix;
            if(!toolName.StartsWith(prefix,StringComparison.Ordinal)||CodexRpcPeer.String(data,"namespace").Length!=0||
                args==null||id.Length==0||id.Length>160)
                return DevelopmentReply(TextResources.Get("workDevice.development.invalidArguments"),false,null);
            string name=toolName.Substring(prefix.Length),callId="codex-dev-"+id;
            if(!AgentDevelopmentTools.Contains(name)&&!AgentDevelopmentTools.IsCodexWorkspaceTool(name)&&!AgentMailTools.Contains(name)&&
                name!=AgentPluginDraftTool.Name&&!AgentDevelopmentTools.IsCodexWorkServiceTool(name))
                return DevelopmentReply(TextResources.Get("workDevice.development.unavailable"),false,null);
            var item=new AgentToolEvent{Id=callId,Name=name,Summary=name==AgentPluginDraftTool.Name?AgentPluginDraftTool.Caption:name,Status="running"};
            workspace.RecordTool(item);
            tool(item.Copy());
            string result;
            try
            {
                result=await workspace.ExecuteCodexProjectToolAsync(name,new Dictionary<string,object>(args),callId,cancel,activeRunId).ConfigureAwait(false);
            }
            catch(ApiException error)
            {result=TextResources.Format("agentWorkspace.executeAsync.taskFromResult",error.Message);}
            catch(ArgumentException)
            {result=TextResources.Format("agentWorkspace.executeAsync.taskFromResult",TextResources.Get("workDevice.development.invalidArguments"));}
            catch(InvalidOperationException)
            {result=TextResources.Format("agentWorkspace.executeAsync.taskFromResult",TextResources.Get("workDevice.development.unavailable"));}
            catch(UnauthorizedAccessException)
            {result=TextResources.Format("agentWorkspace.executeAsync.taskFromResult",TextResources.Get("workDevice.development.invalidTarget"));}
            catch(IOException)
            {result=TextResources.Format("agentWorkspace.executeAsync.taskFromResult",TextResources.Get("workDevice.development.invalidTarget"));}
            bool success=!TextResources.IsToolError(result);
            if(name=="build_project")unresolvedBuildFailure=!success;
            item.Status=success?"complete":"error";
            workspace.RecordTool(item,result);
            tool(item.Copy());
            return DevelopmentReply(result,success,workspace.TakeInspectionResult(callId));
        }

        internal static object DevelopmentReply(string result,bool success,AgentImageInspection image)
        {
            var content=new List<object>{new {type="inputText",text=result??""}};
            if(image!=null)content.Add(new {type="inputImage",imageUrl=image.DataUri});
            return new {success,contentItems=content};
        }

        string SafePath(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            try
            {
                string root = workspace.Root.TrimEnd('\\', '/');
                string full = Path.GetFullPath(Path.Combine(root, value));
                if (!String.Equals(root, full, StringComparison.OrdinalIgnoreCase) &&
                    !full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
                AgentInstructions.RejectLinks(full);
                return full;
            }
            catch (Exception error)
            {
                if (error is ArgumentException || error is NotSupportedException || error is IOException || error is UnauthorizedAccessException) return null;
                throw;
            }
        }

        string Redact(string value, int max)
        {
            if (!String.IsNullOrEmpty(lease.AccessToken)) value = value.Replace(lease.AccessToken, "[redacted]");
            return value.Length <= max ? value : value.Substring(0, max);
        }

        static string PlanStep(string status) { return status == "completed" ? "complete" : status == "inProgress" ? "in_progress" : "pending"; }
        static object[] Values(IDictionary<string, object> data, string key) { return CodexRpcPeer.Value(data, key) as object[] ?? new object[0]; }
        static ApiException ProtocolError() { return new ApiException(TextResources.Get("codexWork.protocolError")); }

        internal static ProcessStartInfo StartInfo(string executable, string project, string applicationData, string registration, CodexAccessLease lease, bool allowShell)
        {
            string key;
            using (var sha = SHA256.Create()) key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(registration))).Replace("-", "");
            string home = Path.Combine(applicationData, "codex-work", key);
            AgentInstructions.RejectLinks(home);
            Directory.CreateDirectory(home);
            var arguments = "app-server --listen stdio:// " +
                "-c model_provider=\"openai_chatgpt_plan\" " +
                "-c model_providers.openai_chatgpt_plan.name=\"DeskPet\" " +
                "-c model_providers.openai_chatgpt_plan.base_url=\"https://api.openai.com/v1\" " +
                "-c model_providers.openai_chatgpt_plan.env_key=\"" + TokenVariable + "\" " +
                "-c model_providers.openai_chatgpt_plan.wire_api=\"responses\" " +
                "-c model_providers.openai_chatgpt_plan.requires_openai_auth=false " +
                "-c model_providers.openai_chatgpt_plan.supports_websockets=false " +
                "-c windows.sandbox=unelevated " +
                "-c sandbox_workspace_write.exclude_tmpdir_env_var=true -c sandbox_workspace_write.exclude_slash_tmp=true " +
                "-c sandbox_workspace_write.network_access=false " +
                "-c shell_environment_policy.inherit=core " +
                "-c shell_environment_policy.ignore_default_excludes=false " +
                "-c shell_environment_policy.exclude=['DESKPET_CODEX_ACCESS_TOKEN','HTTP_PROXY','HTTPS_PROXY'] " +
                "-c allow_login_shell=false " +
                "-c features.shell_tool=" + (allowShell ? "true" : "false") + " " +
                "-c features.shell_snapshot=false -c features.apps=false -c features.hooks=false -c features.remote_plugin=false " +
                "-c features.respect_system_proxy=" + (lease.ProxyMode == "system" ? "true" : "false") + " " +
                "-c features.system_proxy_fallback=false";
            var start = new ProcessStartInfo(executable, arguments) { WorkingDirectory = project, UseShellExecute = false };
            foreach (string variable in new[] { "OPENAI_API_KEY", "CODEX_API_KEY", "CODEX_ACCESS_TOKEN", "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY" })
                start.EnvironmentVariables.Remove(variable);
            start.EnvironmentVariables["CODEX_HOME"] = home;
            start.EnvironmentVariables[TokenVariable] = lease.AccessToken;
            if (lease.ProxyMode == "manual")
            {
                string proxy = ProxyConfiguration.Endpoint(lease.ProxyAddress).AbsoluteUri;
                start.EnvironmentVariables["HTTP_PROXY"] = proxy;
                start.EnvironmentVariables["HTTPS_PROXY"] = proxy;
            }
            return start;
        }
    }

    public sealed partial class AgentWorkspace
    {
        bool codexOperations;
        internal void RecordCodexOperation(AgentSessionModel session, string taskId, string eventId, string tool, string target, bool terminal, bool failed = false)
        {
            codexOperations = true;
            if (runJournal == null) runJournal = OpenRunJournal(RunJournalPath(Root));
            runJournal.RecordExternalOperation(session.SessionId, session.ProjectId, taskId, eventId, tool, target, terminal, failed);
        }

        internal bool HasCodexPending(string taskId) { return runJournal != null && runJournal.HasPending(taskId); }

        internal bool CheckCodexRecovery()
        {
            if (!codexOperations) return false;
            try { return HasCodexPending(TaskState.Id); }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }

        internal void SetCodexPlan(IEnumerable<AgentPlanStep> plan)
        {
            lock (taskGate) task.Plan = plan.ToList();
            PublishTask();
        }

        internal void RecordCodexChange(string path, string eventId, string diff)
        {
            lock (changes)
            {
                var change = changes.FirstOrDefault(entry => String.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase));
                if (change == null)
                {
                    if (changes.Count >= 256) return;
                    changes.Add(new AgentChange { Path = path, Status = "modified", RecordedEventId = eventId, RecordedDiff = diff });
                }
                else
                {
                    change.RecordedEventId = eventId;
                    string combined = (change.RecordedDiff ?? "") + "\n" + diff;
                    change.RecordedDiff = combined.Length > 8192 ? combined.Substring(0,8192) : combined;
                }
            }
            PublishTask();
        }
    }
}
