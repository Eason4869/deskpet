using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Microsoft.Extensions.AI;

Console.InputEncoding = new UTF8Encoding(false);
Console.OutputEncoding = new UTF8Encoding(false);
var outputLock = new object();
var responses = new ConcurrentDictionary<string, TaskCompletionSource<JsonElement>>();
var line = await Console.In.ReadLineAsync();
if (line is null || line.Length > 8 * 1024 * 1024) return 1;

using var document = JsonDocument.Parse(line);
var request = document.RootElement;
var id = request.GetProperty("id").GetInt32();
try
{
    var arguments = request.GetProperty("params");
    string access = Required(arguments, "access");
    string working = Required(arguments, "working");
    string method = Required(request, "method");
    bool work = method == "work";
    using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
    await using var client = new CopilotClient(new CopilotClientOptions
    {
        GitHubToken = access,
        UseLoggedInUser = false,
        WorkingDirectory = working,
        BaseDirectory = working,
        Mode = work ? CopilotClientMode.Empty : CopilotClientMode.CopilotCli
    });
    await client.StartAsync(deadline.Token);
    if (work) _ = Task.Run(() => ReadHostRepliesAsync(deadline));
    object result = method switch
    {
        "models" => new { models = (await client.ListModelsAsync(deadline.Token)).Select(model => model.Id).ToArray() },
        "quota" => await client.Rpc.Account.GetQuotaAsync(gitHubToken: access, cancellationToken: deadline.Token),
        "chat" or "work" => await RunSessionAsync(client, arguments.GetProperty("input"), working, work, deadline.Token),
        _ => throw new InvalidOperationException()
    };
    Send(new { jsonrpc = "2.0", id, result });
    return 0;
}
catch (Exception)
{
    Send(new { jsonrpc = "2.0", id, error = new { code = -32000, message = "Copilot request failed" } });
    return 1;
}

async Task<object> RunSessionAsync(CopilotClient client, JsonElement input, string working, bool work, CancellationToken cancellationToken)
{
    var tools = work ? input.GetProperty("tools").EnumerateArray()
        .Select(tool => new DeskPetTool(tool, CallHostAsync)).ToArray() : [];
    var config = new SessionConfig
    {
        Model = Required(input, "model"),
        WorkingDirectory = work ? Required(input, "project") : working,
        AvailableTools = tools.Select(tool => tool.Name).ToArray(),
        Tools = tools,
        ConfigDirectory = work ? working : null,
        EnableConfigDiscovery = work ? false : null,
        EnableSessionStore = work ? false : null,
        InfiniteSessions = new() { Enabled = false },
        Streaming = !work || input.GetProperty("stream").GetBoolean(),
        SystemMessage = new() { Content = Required(input, "system") },
#pragma warning disable GHCP001 // The pinned SDK exposes its deny decision through this API.
        OnPermissionRequest = (_, _) => Task.FromResult(PermissionDecision.Reject("DeskPet workspace tools own permissions"))
#pragma warning restore GHCP001
    };
    await using var session = await client.CreateSessionAsync(config, cancellationToken);
    bool emitted = false, paragraph = false;
    using var messageBoundary = work ? session.On<AssistantMessageEvent>(_ => paragraph = emitted) : null;
    using var subscription = session.On<AssistantMessageDeltaEvent>(message =>
    {
        if (!string.IsNullOrEmpty(message.Data.DeltaContent))
        {
            Send(new { jsonrpc = "2.0", method = "delta", @params = new { text = (paragraph ? "\n\n" : "") + message.Data.DeltaContent } });
            emitted = true;
            paragraph = false;
        }
    });
    string prompt = Required(input, "prompt");
    while (true)
    {
        var reply = await session.SendAndWaitAsync(prompt, cancellationToken: cancellationToken);
        string text = reply?.Data?.Content ?? "";
        if (work)
        {
            var followUp = await CallHostAsync("work/continue", "", "", null, cancellationToken);
            if (followUp.GetProperty("prompt").GetString() is { Length: > 0 } next)
            {
                prompt = next;
                continue;
            }
        }
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException();
        return new { text };
    }
}

async Task<JsonElement> CallHostAsync(string method, string name, string arguments, string? callId, CancellationToken token)
{
    token.ThrowIfCancellationRequested();
    string id = Guid.NewGuid().ToString("N");
    var pending = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
    if (!responses.TryAdd(id, pending)) throw new InvalidOperationException();
    try
    {
        Send(new { jsonrpc = "2.0", id, method, @params = new { callId = callId ?? id, name, arguments } });
        return await pending.Task.WaitAsync(token);
    }
    catch (OperationCanceledException)
    {
        // Stop any ongoing workspace approval when the SDK abandons this call.
        try { Send(new { jsonrpc = "2.0", method = "serverRequest/resolved", @params = new { requestId = id } }); }
        catch (IOException) { }
        throw;
    }
    finally { responses.TryRemove(id, out _); }
}

async Task ReadHostRepliesAsync(CancellationTokenSource lifetime)
{
    try
    {
        while (await Console.In.ReadLineAsync(lifetime.Token) is { Length: <= 8 * 1024 * 1024 } line)
        {
            using var payload = JsonDocument.Parse(line);
            var response = payload.RootElement;
            string id = Required(response, "id");
            if (!responses.TryGetValue(id, out var pending)) continue;
            if (response.TryGetProperty("result", out var result)) pending.TrySetResult(result.Clone());
            else pending.TrySetException(new InvalidOperationException("DeskPet could not respond to the Copilot callback."));
        }
    }
    catch (Exception error) when (error is IOException or JsonException or InvalidOperationException or OperationCanceledException)
    {
    }
    try { lifetime.Cancel(); }
    catch (ObjectDisposedException) { }
}

static string Required(JsonElement value, string property) => value.GetProperty(property).GetString()
    ?? throw new InvalidOperationException();

void Send(object value)
{
    lock (outputLock)
    {
        Console.Out.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Console.Out.Flush();
    }
}

sealed class DeskPetTool(JsonElement tool, Func<string, string, string, string?, CancellationToken, Task<JsonElement>> callHost) : AIFunction
{
    // This callback only asks DeskPet to execute the tool. Approval belongs to
    // the bound project workspace, so the SDK must let the callback reach it.
    static readonly IReadOnlyDictionary<string, object?> ToolOptions =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, object?>(new Dictionary<string, object?> { ["skip_permission"] = true });
    readonly string hostName = tool.GetProperty("name").GetString() ?? throw new InvalidOperationException();
    public override string Name => "deskpet_" + hostName;
    public override string Description { get; } = tool.GetProperty("description").GetString() ?? "";
    public override JsonElement JsonSchema { get; } = tool.GetProperty("input_schema").Clone();
    public override IReadOnlyDictionary<string, object?> AdditionalProperties => ToolOptions;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        string? callId = arguments.Context != null &&
            arguments.Context.TryGetValue(typeof(ToolInvocation), out var context) &&
            context is ToolInvocation { ToolCallId.Length: > 0 } invocation
            ? invocation.SessionId + "/" + invocation.ToolCallId : null;
        var result = await callHost("tool/call", hostName, JsonSerializer.Serialize(arguments), callId, cancellationToken);
        return new ToolResultAIContent(new ToolResultObject
        {
            TextResultForLlm = result.GetProperty("text").GetString() ?? "",
            ResultType = result.GetProperty("success").GetBoolean() ? "success" : "failure"
        });
    }
}
