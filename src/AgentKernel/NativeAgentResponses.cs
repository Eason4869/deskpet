using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    public sealed partial class ApiClient
    {
        static bool UseAgentResponses(ConnectionSettings settings, object[] tools)
        {
            if(ResponsesProtocol(settings))return true;
            if (tools.Length == 0 || settings.Model != "gpt-6.2-sol" && settings.Model != "gpt-6.2-astra") return false;
            if (!String.IsNullOrEmpty(settings.Protocol) && settings.Protocol != "auto" && settings.Protocol != "openai") return false;
            try { return Endpoint(settings, "responses").AbsoluteUri == "https://api.openai.com/v1/responses"; }
            catch (ApiException) { return false; }
        }

        // Keep exact Responses items attached to their canonical history records.
        // Existing compaction can then retain or remove a complete tool batch together.
        sealed class AgentResponsesHistory
        {
            readonly ConditionalWeakTable<object, object[]> responseItems = new ConditionalWeakTable<object, object[]>();
            readonly ConditionalWeakTable<object, AgentImageInspection> observations = new ConditionalWeakTable<object, AgentImageInspection>();

            internal void Remember(AgentReply reply) { responseItems.Add(reply.Message, reply.ResponsesOutput); }

            internal object ToolResult(string id, string content, AgentImageInspection inspection = null)
            {
                var result = new Dictionary<string,object> { { "role", "tool" }, { "tool_call_id", id }, { "content", content } };
                if (inspection != null) observations.Add(result, inspection);
                return result;
            }

            internal Dictionary<string,object> Body(ConnectionSettings settings, IList<object> history, object[] tools, bool stream)
            {
                var input = new List<object>();
                foreach (object source in history)
                {
                    object[] original;
                    if (responseItems.TryGetValue(source, out original)) { input.AddRange(original); continue; }
                    var message = ResponsesFields(source);
                    string role = AgentString(message, "role");
                    object content = ResponsesField(message, "content");
                    if (role == "tool")
                    {
                        AgentImageInspection image;
                        var output = observations.TryGetValue(source, out image) ?
                            ResponseInputContent(image.Content(content as string ?? "", false)) : content ?? "";
                        input.Add(new { type = "function_call_output", call_id = AgentString(message, "tool_call_id"), output = output });
                    }
                    else
                    {
                        if (role == "system") role = "developer";
                        if (role != "developer" && role != "user" && role != "assistant") throw AgentInvalid();
                        input.Add(new { type = "message", role = role, content = ResponseInputContent(content) });
                    }
                }
                var body=new Dictionary<string,object>
                {
                    { "model", settings.Model }, { "input", input }, { "tools", tools.Select(ResponseFunctionDefinition).ToArray() },
                    { "stream", stream }, { "store", false }, { "include", new[] { "reasoning.encrypted_content" } }
                };
                ThinkingStrengthSetting.ApplyResponses(settings,body);
                return body;
            }

            static object ResponseFunctionDefinition(object source)
            {
                var wrapper = ResponsesFields(source);
                if (AgentString(wrapper, "type") != "function") throw AgentInvalid();
                var function = ResponsesFields(ResponsesField(wrapper, "function"));
                return new { type = "function", name = AgentString(function, "name"), description = AgentString(function, "description"),
                    parameters = ResponsesField(function, "parameters"), @strict = false };
            }
        }

        static object[] ResponseInputContent(object content)
        {
            string plain = content as string;
            if (plain != null || content == null) return new[] { ResponseInputText(plain ?? "") };
            var parts = content as IEnumerable;
            if (parts == null) throw AgentInvalid();
            var output = new List<object>();
            foreach (object part in parts)
            {
                var fields = ResponsesFields(part);
                switch (AgentString(fields, "type"))
                {
                    case "text":
                        output.Add(ResponseInputText(AgentString(fields, "text") ?? ""));
                        break;
                    case "image_url":
                        var image = ResponsesFields(ResponsesField(fields, "image_url"));
                        output.Add(new { type = "input_image", image_url = AgentString(image, "url"), detail = AgentString(image, "detail") ?? "auto" });
                        break;
                    case "file":
                        var file = ResponsesFields(ResponsesField(fields, "file"));
                        output.Add(new { type = "input_file", filename = AgentString(file, "filename"), file_data = AgentString(file, "file_data") });
                        break;
                    default:
                        throw AgentInvalid();
                }
            }
            return output.ToArray();
        }

        static object ResponseInputText(string text)
        {
            return new { type = "input_text", text = text };
        }

        static void ValidateAdvertisedResponseCalls(AgentReply reply, object[] definitions)
        {
            var allowed = new HashSet<string>(definitions.Select(definition => AgentString(ResponsesFields(definition), "name")), StringComparer.Ordinal);
            if (reply.Calls.Any(call => !allowed.Contains(call.Name))) throw AgentInvalid();
        }

        static Dictionary<string,object> ResponsesFields(object source)
        {
            if (source == null) throw AgentInvalid();
            return source as Dictionary<string,object> ?? source.GetType().GetProperties().ToDictionary(property => property.Name, property => property.GetValue(source, null));
        }

        static object ResponsesField(Dictionary<string,object> data, string key)
        {
            object value;
            return data.TryGetValue(key, out value) ? value : null;
        }

        static AgentReply ParseAgentResponses(byte[] bytes)
        {
            try { return ParseAgentResponses(ObjectJson(bytes)); }
            catch (Exception error) { if (!Malformed(error)) throw; throw AgentInvalid(); }
        }

        static long ObserveAgentResponsesUsage(Dictionary<string,object> root)
        {
            var usage = ResponsesField(root, "usage") as Dictionary<string,object>;
            if (usage == null) return 0;
            var normalized = new Dictionary<string,object>
            {
                { "prompt_tokens", ResponsesField(usage, "input_tokens") }, { "completion_tokens", ResponsesField(usage, "output_tokens") },
                { "total_tokens", ResponsesField(usage, "total_tokens") }, { "prompt_tokens_details", ResponsesField(usage, "input_tokens_details") },
                { "completion_tokens_details", ResponsesField(usage, "output_tokens_details") }
            };
            UsageTracking.Observe(new Dictionary<string,object> { { "usage", normalized } }, false);
            return AgentUsage(normalized, false);
        }

        static AgentReply ParseAgentResponses(Dictionary<string,object> root)
        {
            var reply = new AgentReply { Tokens = ObserveAgentResponsesUsage(root) };
            string status = AgentString(root, "status");
            if (status == "incomplete") throw new ApiException(TextResources.Get("nativeAgentClient.agentValidateCalls.text"));
            var output = ResponsesField(root, "output") as object[];
            if (status != "completed" || ResponsesField(root, "error") != null || ResponsesField(root, "incomplete_details") != null || output == null) throw AgentInvalid();
            var text = new StringBuilder();
            var reasoning = new StringBuilder();
            bool refused = false;
            foreach (object raw in output)
            {
                var item = raw as Dictionary<string,object>;
                if (item == null) throw AgentInvalid();
                string itemStatus = AgentString(item, "status");
                if (itemStatus != null && itemStatus != "completed") throw AgentInvalid();
                switch (AgentString(item, "type"))
                {
                    case "message":
                        var content = ResponsesField(item, "content") as object[];
                        if (AgentString(item, "role") != "assistant" || content == null) throw AgentInvalid();
                        foreach (object value in content)
                        {
                            var part = value as Dictionary<string,object>;
                            if (part == null) throw AgentInvalid();
                            string kind = AgentString(part, "type");
                            if (kind == "refusal") refused = true;
                            else if (kind != "output_text") throw AgentInvalid();
                            string block = AgentString(part, kind == "refusal" ? "refusal" : "text");
                            if (block == null) throw AgentInvalid();
                            text.Append(block);
                        }
                        break;
                    case "reasoning":
                        var summary = ResponsesField(item, "summary");
                        if (summary != null && !(summary is object[])) throw AgentInvalid();
                        foreach (object value in (object[])summary ?? new object[0])
                        {
                            var part = value as Dictionary<string,object>;
                            if (part == null) throw AgentInvalid();
                            if (AgentString(part, "type") == "summary_text") reasoning.Append(AgentString(part, "text"));
                        }
                        break;
                    case "function_call":
                        if (!String.IsNullOrEmpty(AgentString(item, "namespace"))) throw AgentInvalid();
                        var call = new AgentCall { Id = AgentString(item, "call_id"), Name = AgentString(item, "name") };
                        call.Arguments.Append(AgentString(item, "arguments"));
                        reply.Calls.Add(call);
                        break;
                    default:
                        throw AgentInvalid();
                }
            }
            if (refused && reply.Calls.Count > 0) throw AgentInvalid();
            reply.Text = text.ToString();
            reply.Reasoning = reasoning.ToString();
            reply.Stop = reply.Calls.Count == 0 ? "stop" : "tool_calls";
            AgentValidateCalls(reply, false);
            var message = new Dictionary<string,object> { { "role", "assistant" }, { "content", reply.Text } };
            if (reply.Calls.Count != 0) message.Add("tool_calls", reply.Calls.Select(call => call.OpenAI()).ToArray());
            reply.Message = message;
            reply.ResponsesOutput = output;
            return reply;
        }

        private sealed partial class AgentEventReader
        {
            void DispatchResponses()
            {
                if (eventName == "error") throw AgentInvalid();
                if (data.Length == 0 || eventName == "ping") return;
                string value = data.ToString(0, data.Length - 1);
                // A sentinel or item-completion event cannot authorize tool execution.
                if (value.Trim() == "[DONE]") return;
                try
                {
                    var evt = new JavaScriptSerializer { MaxJsonLength = MaxJsonBytes }.DeserializeObject(value) as Dictionary<string,object>;
                    if (evt == null) throw AgentInvalid();
                    string type = AgentString(evt, "type");
                    if (String.IsNullOrEmpty(type) || eventName.Length > 0 && eventName != "message" && eventName != type) throw AgentInvalid();
                    switch (type)
                    {
                        case "response.output_text.delta":
                        case "response.refusal.delta":
                            Append(AgentString(evt, "delta"), false);
                            break;
                        case "response.reasoning_summary_text.delta":
                            Append(AgentString(evt, "delta"), true);
                            break;
                        case "response.completed":
                            var response = ResponsesField(evt, "response") as Dictionary<string,object>;
                            if (response == null) throw AgentInvalid();
                            completedResponse = ParseAgentResponses(response);
                            // When a proxy omits delta events, publish the terminal text once.
                            CompleteResponseText(completedResponse.Text, text, false);
                            CompleteResponseText(completedResponse.Reasoning, reasoning, true);
                            completed = true;
                            break;
                        case "response.incomplete":
                        case "response.failed":
                        case "response.cancelled":
                            var failed = ResponsesField(evt, "response") as Dictionary<string,object>;
                            if (failed != null) ObserveAgentResponsesUsage(failed);
                            if (type == "response.incomplete") throw new ApiException(TextResources.Get("nativeAgentClient.agentValidateCalls.text"));
                            throw AgentInvalid();
                        case "error":
                            throw AgentInvalid();
                    }
                }
                catch (Exception error) { if (!Malformed(error)) throw; throw AgentInvalid(); }
            }

            void CompleteResponseText(string accepted, StringBuilder streamed, bool thinking)
            {
                if (!accepted.StartsWith(streamed.ToString(), StringComparison.Ordinal)) throw AgentInvalid();
                if (accepted.Length > streamed.Length) Append(accepted.Substring(streamed.Length), thinking);
            }
        }
    }
}
