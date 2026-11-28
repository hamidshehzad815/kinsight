using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kinsight.Core;

/// <summary>
/// Length-prefixed JSON messages over a local named pipe.
/// The background service is the server; the tracker and the dashboard are clients.
/// </summary>
public static class Ipc
{
    public const string PipeName = "Kinsight.Pipe.v1";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<JsonObject> SendAsync(JsonObject request, int connectTimeoutMs = 4000, CancellationToken ct = default)
    {
        await using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(connectTimeoutMs, ct).ConfigureAwait(false);
        await WriteAsync(pipe, request, ct).ConfigureAwait(false);
        var response = await ReadAsync(pipe, 64 * 1024 * 1024, ct).ConfigureAwait(false);
        return response ?? Error("No response from the Kinsight service.");
    }

    public static async Task WriteAsync(Stream stream, JsonNode message, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(message.ToJsonString());
        await stream.WriteAsync(BitConverter.GetBytes(body.Length), ct).ConfigureAwait(false);
        await stream.WriteAsync(body, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<JsonObject?> ReadAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        var header = new byte[4];
        if (!await ReadExactAsync(stream, header, ct).ConfigureAwait(false)) return null;
        var length = BitConverter.ToInt32(header);
        if (length <= 0 || length > maxBytes) throw new InvalidDataException($"Invalid message length {length}.");
        var body = new byte[length];
        if (!await ReadExactAsync(stream, body, ct).ConfigureAwait(false)) return null;
        return JsonNode.Parse(body) as JsonObject;
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), ct).ConfigureAwait(false);
            if (read == 0) return false;
            offset += read;
        }
        return true;
    }

    public static JsonObject Error(string message) => new() { ["ok"] = false, ["error"] = message };

    public static JsonObject Ok(object? payload = null)
    {
        var obj = payload is null ? new JsonObject() : JsonSerializer.SerializeToNode(payload, Json) as JsonObject ?? new JsonObject();
        obj["ok"] = true;
        return obj;
    }
}
