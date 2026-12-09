using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace Dafeiyu
{
    public sealed partial class ConversationSession
    {
        internal CodexOAuth SubscriptionService = CodexOAuth.Default;
        string codexIssue = "";
        internal string CodexIssue { get { lock (gate) return codexIssue; } }
        internal void SetCodexChatBinding(TextProviderSettings provider, string model)
        {
            using (Maintenance.EnterActivity())
            lock (gate)
            {
                if (active != null || disposed || kernelSession == null || kernelReadFailed)
                    throw new ApiException(TextResources.Get("codexWork.sessionUnavailable"));
                if (provider != null && (!CodexOAuth.IsCodex(provider.Connection) ||
                    String.IsNullOrEmpty(provider.Connection.OAuthRegistrationId) || !provider.Models.Contains(model)))
                    throw new ApiException(TextResources.Get("codexWork.connect"));
                var previous = kernelSession.CodexChat;
                kernelSession.CodexChat = provider == null ? null : new CodexWorkBinding
                {
                    ProviderId = provider.Id, RegistrationId = provider.Connection.OAuthRegistrationId, Model = model
                };
                try { if (kernelStore != null && saveEnabled()) kernelStore.Save(kernelSession); }
                catch { kernelSession.CodexChat = previous; throw; }
            }
            var changed = StateChanged;
            if (changed != null) changed();
        }

        internal TextProviderSettings SelectedSubscription(PetSettings settings, CodexWorkBinding binding)
        {
            var provider=settings.TextProviders==null?null:settings.TextProviders.FirstOrDefault(candidate =>
                candidate!=null && candidate.Id==binding.ProviderId && CodexOAuth.IsCodex(candidate.Connection));
            if(provider==null)return null;
            if(provider.Connection.OAuthRegistrationId==binding.RegistrationId && provider.Models!=null && provider.Models.Contains(binding.Model))
                return provider;
            if(String.IsNullOrEmpty(binding.ThreadId))return null;
            var account=AuthorizationAccounts.Default.Accounts(provider).FirstOrDefault(item=>item.Id==binding.RegistrationId && item.SignedIn && item.PlanAllowed);
            if(account==null)return null;
            var retained=provider.Copy();
            AuthorizationAccounts.Bind(retained,account);
            return retained;
        }

        CodexWorkBinding BindDefaultCodex(PetSettings settings)
        {
            lock(gate) {
                if(kernelSession==null) throw new ApiException(TextResources.Get("codexWork.sessionUnavailable"));
                var binding=new CodexWorkBinding {ProviderId=settings.Text.AccountProviderId,RegistrationId=settings.Text.OAuthRegistrationId,
                    Model=settings.Text.Model,ProjectId=kernelSession.ProjectId};
                if(SelectedSubscription(settings,binding)==null) throw new ApiException(TextResources.Get("codexWork.connect"));
                PersistCodexBinding(binding);
                return binding;
            }
        }

        async Task<string> RunCodexChatAsync(Operation op, IList<ChatMessage> messages, CancellationToken cancel)
        {
            var provider = SelectedSubscription(op.Snapshot, op.Codex);
            if (provider == null) throw new ApiException(TextResources.Get("codexWork.connect"));
            try
            {
                return await SubscriptionService.ChatAsync(provider, op.Codex.Model, messages,
                    delta => AppendDelta(op, delta), cancel,
                    tokens => PublishReportedContext(op, tokens, provider.ContextCapacity(op.Codex.Model))).ConfigureAwait(false);
            }
            catch (CodexOAuthException error) { throw new ApiException(error.Message); }
        }

        internal void SetCodexBinding(TextProviderSettings provider, string model)
        {
            using (Maintenance.EnterActivity())
            lock (gate)
            {
                if (active != null || disposed || kernelSession == null || kernelReadFailed)
                    throw new ApiException(TextResources.Get("codexWork.sessionUnavailable"));
                if (provider != null && (!CodexOAuth.IsCodex(provider.Connection) ||
                    String.IsNullOrEmpty(provider.Connection.OAuthRegistrationId) || provider.Models == null || !provider.Models.Contains(model)))
                    throw new ApiException(TextResources.Get("codexWork.connect"));
                var previous = kernelSession.Codex;
                bool hasThread = previous != null && !String.IsNullOrEmpty(previous.ThreadId);
                if (hasThread && (provider == null || provider.Id != previous.ProviderId ||
                    provider.Connection.OAuthRegistrationId != previous.RegistrationId || previous.ProjectId != kernelSession.ProjectId))
                    throw new ApiException(TextResources.Get("codexWork.newConversation"));
                var binding = provider == null ? null : new CodexWorkBinding
                {
                    ProviderId = provider.Id, RegistrationId = provider.Connection.OAuthRegistrationId, Model = model,
                    ThreadId = previous == null ? null : previous.ThreadId, ProjectId = kernelSession.ProjectId,
                    ToolsetVersion = previous == null ? 0 : previous.ToolsetVersion,
                    WorkDirectory = previous == null ? null : previous.WorkDirectory
                };
                PersistCodexBinding(binding);
                codexIssue = "";
            }
            var changed = StateChanged;
            if (changed != null) changed();
        }

        void PersistCodexBinding(CodexWorkBinding updated)
        {
            var previous = kernelSession.Codex;
            kernelSession.Codex = updated;
            try { if (kernelStore != null && saveEnabled()) kernelStore.Save(kernelSession); }
            catch { kernelSession.Codex = previous; throw; }
        }

        void SetCodexIssue(string issue)
        {
            lock (gate)
            {
                if (codexIssue == issue) return;
                codexIssue = issue;
            }
            var changed = StateChanged;
            if (changed != null) changed();
        }

        async Task<string> RunCodexWorkAsync(Operation op, CodexWorkBinding binding, string input,
            IList<ChatMessage> messages, CancellationToken cancel)
        {
            if(op.Workspace==null||op.Workspace.LocalSubagentMask==0)
                return await RunCodexWorkCoreAsync(op,binding,input,messages,cancel).ConfigureAwait(false);
            string reply=null;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo failure=null;
            try { reply=await RunCodexWorkCoreAsync(op,binding,input,messages,cancel).ConfigureAwait(false); }
            catch(Exception error) { failure=System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error); }
            await op.Workspace.StopChildWorkersAsync().ConfigureAwait(false);
            if(failure!=null)failure.Throw();
            return reply;
        }

        async Task<string> RunCodexWorkCoreAsync(Operation op, CodexWorkBinding binding, string input,
            IList<ChatMessage> messages, CancellationToken cancel)
        {
            SetCodexIssue("");
            var selected = SelectedSubscription(op.Snapshot, binding);
            if (selected == null)
            {
                SetCodexIssue("reauthorize");
                throw new ApiException(TextResources.Get("codexWork.connect"));
            }
            if (op.Workspace == null || kernelSession == null || binding.ProjectId != kernelSession.ProjectId)
                throw new ApiException(TextResources.Get("codexWork.sessionUnavailable"));
            try
            {
                var credentials = await CodexOAuth.AcquireAsync(selected, binding.RegistrationId, cancel).ConfigureAwait(false);
                var approvals=TrackWorkApprovals(op);
                for(;;)
                {
                    CodexWorkBinding currentBinding;
                    lock(gate)currentBinding=kernelSession.Codex??binding;
                    ApiException interrupted;
                    try
                    {
                        var run = new CodexWorkRun(op.Workspace, kernelSession, credentials, approvals, op.Workspace.QuestionProvider,
                            op.Snapshot, delta => AppendDelta(op, delta), item => AppendToolEvent(op, item),
                            (tokens, capacity) => PublishReportedContext(op, tokens, capacity));
                        return await run.RunAsync(currentBinding, input, messages, selected.ContextCapacity(binding.Model), AttachmentDataRoot, threadId =>
                        {
                            lock (gate)
                            {
                                if (active != op || kernelSession.Codex == null ||
                                    kernelSession.Codex.RegistrationId != binding.RegistrationId || kernelSession.ProjectId != binding.ProjectId)
                                    throw new ApiException(TextResources.Get("codexWork.sessionUnavailable"));
                                var updated = binding.Copy();
                                updated.ThreadId = threadId;
                                updated.ToolsetVersion = CodexWorkRun.ToolsetVersionFor(op.Workspace);
                                updated.WorkDirectory = op.Workspace.Root;
                                PersistCodexBinding(updated);
                            }
                        }, SetCodexIssue, cancel).ConfigureAwait(false);
                    }
                    catch(ApiException error)
                    {
                        if(!AgentWorkCompletion.IsReplyInterruption(error) || op.Workspace.CheckCodexRecovery() ||
                            op.Workspace.NeedsReconciliation)throw;
                        interrupted=error;
                    }
                    catch(OperationCanceledException)
                    {
                        if(cancel.IsCancellationRequested || op.Workspace.CheckCodexRecovery() || op.Workspace.NeedsReconciliation)throw;
                        interrupted=new ApiException(TextResources.Get("codexWork.protocolError"),"timeout");
                    }
                    if(!await op.Workspace.RetryWorkReplyAsync(cancel).ConfigureAwait(false))
                        throw new ApiException(interrupted.Message,AgentWorkCompletion.InterruptedCode);
                }
            }
            catch (CodexOAuthException error)
            {
                if (error.Kind == CodexOAuthError.Reauthorize || error.Kind == CodexOAuthError.PlanPermission)
                    SetCodexIssue("reauthorize");
                else if (error.Kind == CodexOAuthError.UsageLimit) SetCodexIssue("limit");
                throw new ApiException(error.Message);
            }
        }
    }
}
