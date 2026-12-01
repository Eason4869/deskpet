using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    internal delegate Task<string> AgentMailToolHandler(string tool, IDictionary<string,object> arguments,
        Action beforeEffect, CancellationToken cancel);

    internal sealed class AgentMailAttachment
    {
        internal readonly string Name;
        internal readonly byte[] Content;

        internal AgentMailAttachment(string name, byte[] content)
        {
            Name = name;
            Content = content;
        }
    }

    internal static class AgentMailTools
    {
        internal const int MaximumAttachments = 8, MaximumAttachmentBytes = 8 * 1024 * 1024;
        const int MaximumRecipients = 25, MaximumSubject = 500, MaximumBody = 64000;
        static readonly string[] providers = { "gmail", "qq", "netease" };

        internal static bool Contains(string name)
        {
            return name == "list_mailboxes" || name == "list_mail" || name == "read_mail" || name == "send_mail";
        }

        internal static bool IsProvider(string value)
        {
            return providers.Contains(value, StringComparer.Ordinal);
        }

        internal static AgentToolDefinition[] Definitions()
        {
            var provider = new { type = "string", @enum = providers };
            var address = new { type = "string", maxLength = 254 };
            var copies = new { type = "array", items = address, maxItems = MaximumRecipients };
            return new[]
            {
                Define("list_mailboxes", TextResources.Get("workMail.tool.listMailboxes"), new Dictionary<string,object>()),
                Define("list_mail", TextResources.Get("workMail.tool.listMail"), new Dictionary<string,object>
                {
                    { "provider", provider }, { "query", new { type = "string", maxLength = 512 } },
                    { "max_results", new { type = "integer", minimum = 1, maximum = 25 } }
                }, "provider"),
                Define("read_mail", TextResources.Get("workMail.tool.readMail"), new Dictionary<string,object>
                {
                    { "provider", provider }, { "message_id", new { type = "string", minLength = 32, maxLength = 32 } }
                }, "provider", "message_id"),
                Define("send_mail", TextResources.Get("workMail.tool.sendMail"), new Dictionary<string,object>
                {
                    { "provider", provider }, { "to", new { type = "array", items = address, minItems = 1, maxItems = MaximumRecipients } },
                    { "cc", copies }, { "bcc", copies },
                    { "subject", new { type = "string", maxLength = MaximumSubject } },
                    { "body", new { type = "string", maxLength = MaximumBody } },
                    { "attachments", new { type = "array", items = new { type = "string", maxLength = 240 }, maxItems = MaximumAttachments } }
                }, "provider", "to", "subject", "body")
            };
        }

        static AgentToolDefinition Define(string name, string description, Dictionary<string,object> fields, params string[] required)
        {
            return new AgentToolDefinition { Name = name, Description = description, Properties = fields,
                Required = required, ReadOnly = name != "send_mail" };
        }

        internal static bool Validate(string name, Dictionary<string,object> args)
        {
            if (args == null) return false;
            if (name == "list_mailboxes") return args.Count == 0;
            object provider;
            if (!args.TryGetValue("provider", out provider) || !IsProvider(provider as string)) return false;
            object value;
            switch (name)
            {
                case "list_mail":
                    return args.Keys.All(key => key == "provider" || key == "query" || key == "max_results") &&
                        (!args.TryGetValue("query", out value) || value is string && ((string)value).Length <= 512 && !((string)value).Any(Char.IsControl)) &&
                        (!args.TryGetValue("max_results", out value) || value is int && (int)value >= 1 && (int)value <= 25);
                case "read_mail":
                    Guid ignored;
                    return args.Count == 2 && args.TryGetValue("message_id", out value) &&
                        value is string && ((string)value).Length == 32 && Guid.TryParseExact((string)value, "N", out ignored);
                case "send_mail":
                    return ValidDraft(args);
                default:
                    return false;
            }
        }

        static bool ValidDraft(Dictionary<string,object> args)
        {
            if (!args.Keys.All(key => key == "provider" || key == "to" || key == "cc" || key == "bcc" ||
                key == "subject" || key == "body" || key == "attachments")) return false;
            string[] to, cc, bcc, attachments;
            if (!StringArray(args, "to", MaximumRecipients, 254, out to) || to.Length == 0 ||
                !StringArray(args, "cc", MaximumRecipients, 254, out cc) ||
                !StringArray(args, "bcc", MaximumRecipients, 254, out bcc) ||
                to.Length + cc.Length + bcc.Length > MaximumRecipients ||
                !StringArray(args, "attachments", MaximumAttachments, 240, out attachments)) return false;
            object subject, body;
            if (!args.TryGetValue("subject", out subject) || !(subject is string) ||
                !args.TryGetValue("body", out body) || !(body is string)) return false;
            string header = (string)subject, text = (string)body;
            return header.Length <= MaximumSubject && !header.Any(Char.IsControl) && text.Length <= MaximumBody &&
                text.IndexOf('\0') < 0 && !(String.IsNullOrWhiteSpace(header) && String.IsNullOrWhiteSpace(text));
        }

        static bool StringArray(Dictionary<string,object> args, string field, int limit, int length, out string[] values)
        {
            values = new string[0];
            object value;
            if (!args.TryGetValue(field, out value)) return true;
            var list = value as IList;
            if (list == null || list.Count > limit) return false;
            values = new string[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                string item = list[i] as string;
                if (String.IsNullOrWhiteSpace(item) || item.Length > length || item.Any(Char.IsControl)) return false;
                values[i] = item;
            }
            return true;
        }

        internal static string[] AttachmentPaths(Dictionary<string,object> args)
        {
            string[] paths;
            StringArray(args, "attachments", MaximumAttachments, 240, out paths);
            return paths;
        }
    }

    public sealed partial class AgentWorkspace
    {
        AgentMailToolHandler workMail;
        internal bool HasWorkMailTools { get { return MailToolAvailable("list_mailboxes"); } }

        internal void ConfigureWorkMail(AgentMailToolHandler handler)
        {
            workMail = handler;
            dynamicTools.RemoveAll(tool => AgentMailTools.Contains(tool.Name));
            if (HasWorkMailTools) dynamicTools.AddRange(AgentMailTools.Definitions());
            BuildSchemas();
        }

        bool MailToolAvailable(string name)
        {
            return workMail != null && desktopSession && WindowsCommandRunner.IsWindowsHost &&
                (kernelProfile == null || kernelProfile.Mode == "primary") && (!readOnly || name != "send_mail");
        }

        async Task<string> ExecuteWorkMailAsync(AgentToolInvocation invocation, Action beforeEffect, CancellationToken cancel)
        {
            string name = invocation.ToolName;
            if (!MailToolAvailable(name) || name == "send_mail" && beforeEffect == null)
                return WorkMailError(TextResources.Get("workMail.tool.unavailable"));
            var args = invocation.ReadArguments();
            if (!AgentMailTools.Validate(name, args)) return WorkMailError(TextResources.Get("workMail.tool.invalidArguments"));
            if (name == "send_mail")
            {
                try { args["attachments"] = SnapshotMailAttachments(AgentMailTools.AttachmentPaths(args), cancel); }
                catch (Exception error)
                {
                    if (!(error is ArgumentException || error is IOException || error is UnauthorizedAccessException || error is NotSupportedException)) throw;
                    return WorkMailError(TextResources.Get("workMail.tool.invalidAttachment"));
                }
            }
            cancel.ThrowIfCancellationRequested();
            return await workMail(name, args, beforeEffect, cancel).ConfigureAwait(false);
        }

        AgentMailAttachment[] SnapshotMailAttachments(string[] paths, CancellationToken cancel)
        {
            var snapshots = new List<AgentMailAttachment>(paths.Length);
            int remaining = AgentMailTools.MaximumAttachmentBytes;
            foreach (string item in paths)
            {
                cancel.ThrowIfCancellationRequested();
                ValidateSyntax(item, true, false);
                string path = Resolve(item);
                if (!IsWithin(path, Root) || Relative(path).Split('/').Any(part =>
                    String.Equals(part, ".git", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(part, ".deskpet-agent-kernel", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(part, BackupFolder, StringComparison.OrdinalIgnoreCase)))
                    throw new UnauthorizedAccessException();
                using (LockDirectories(Path.GetDirectoryName(path), false))
                {
                    var data = ReadBytes(path, cancel, remaining);
                    remaining -= data.Length;
                    snapshots.Add(new AgentMailAttachment(Path.GetFileName(path), data));
                }
            }
            return snapshots.ToArray();
        }

        static string WorkMailError(string message)
        {
            return TextResources.Format("agentWorkspace.executeAsync.taskFromResult", message);
        }
    }
}
