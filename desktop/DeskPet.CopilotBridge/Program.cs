using System.Text;
using System.Text.Json;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;

Console.InputEncoding = new UTF8Encoding(false);
Console.OutputEncoding = new UTF8Encoding(false);
var outputLock = new object();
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
    using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
    await using var client = new CopilotClient(new CopilotClientOptions
    {
        GitHubToken = access,
        UseLoggedInUser = false,
        WorkingDirectory = working,
        BaseDirectory = working
    });
    await client.StartAsync(deadline.Token);
    object result = Required(request, "method") switch
    {
        "models" => new { models = (await client.ListModelsAsync(deadline.Token)).Select(model => model.Id).ToArray() },
        "quota" => await client.Rpc.Account.GetQuotaAsync(gitHubToken: access, cancellationToken: deadline.Token),
        "chat" => await ChatAsync(client, arguments.GetProperty("input"), working, deadline.Token),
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

async Task<object> ChatAsync(CopilotClient client, JsonElement input, string working, CancellationToken cancellationToken)
{
    var config = new SessionConfig
    {
        Model = Required(input, "model"),
        WorkingDirectory = working,
        AvailableTools = [],
        InfiniteSessions = new() { Enabled = false },
        Streaming = true,
        SystemMessage = new() { Content = Required(input, "system") },
#pragma warning disable GHCP001 // The pinned SDK exposes its deny decision through this API.
        OnPermissionRequest = (_, _) => Task.FromResult(PermissionDecision.Reject("DeskPet chat"))
#pragma warning restore GHCP001
    };
    await using var session = await client.CreateSessionAsync(config, cancellationToken);
    using var subscription = session.On<AssistantMessageDeltaEvent>(message =>
    {
        if (!string.IsNullOrEmpty(message.Data.DeltaContent))
            Send(new { jsonrpc = "2.0", method = "delta", @params = new { text = message.Data.DeltaContent } });
    });
    var reply = await session.SendAndWaitAsync(Required(input, "prompt"), cancellationToken: cancellationToken);
    string text = reply?.Data?.Content ?? "";
    if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException();
    return new { text };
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
