using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Infrastructure.AI;
//Note: this class created as a workaround, because the model qwen2.5-coder:7b don't call the tools
/// <summary>
/// DelegatingChatClient fallback for local 7B models (like qwen2.5-coder:7b) that occasionally emit
/// raw JSON tool calls in assistant text without proper <tool_call></tool_call> tags.
/// Converts those JSON blocks into native FunctionCallContent so FunctionInvokingChatClient executes them.
/// </summary>
public sealed partial class QwenTextToolCallParserClient(IChatClient innerClient,
                ILogger<QwenTextToolCallParserClient>? logger = null) : DelegatingChatClient(innerClient) {
    private static readonly HashSet<string> KnownToolNames = new(StringComparer.Ordinal)
    {
        "GetRepositoryStructure",
        "ReadFileContent",
        "SearchCodebase",
        "CreateOrOverwriteFile",
        "EditFileBlock",
        "RunBuildAndTests"
    };

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
                    ChatOptions? options = null,
                    CancellationToken cancellationToken = default) {
        var response = await base.GetResponseAsync(messages, options, cancellationToken);

        // If native FunctionCallContent already exists, nothing to patch
        var nativeCalls = response.Messages
            .SelectMany(m => m.Contents)
            .OfType<FunctionCallContent>()
            .ToList();

        if (nativeCalls.Count > 0) {
            logger?.LogInformation("Model {ModelId} returned {Count} native tool call(s).", response.ModelId, nativeCalls.Count);
            return response;
        }

        if (options?.Tools is null || options.Tools.Count == 0 || string.IsNullOrWhiteSpace(response.Text))
            return response;

        var extractedCalls = ExtractToolCallsFromText(response.Text);
        if (extractedCalls.Count == 0)
            return response;

        logger?.LogWarning(
            "Model {ModelId} emitted raw JSON in text without <tool_call> tags. Fallback parser recovered {Count} tool call(s).",
            response.ModelId,
            extractedCalls.Count);

        // Replace text response with native FunctionCallContent items
        var assistantMsg = new ChatMessage(ChatRole.Assistant, [.. extractedCalls]);
        return new ChatResponse([assistantMsg]) {
            ResponseId = response.ResponseId,
            ModelId = response.ModelId,
            Usage = response.Usage
        };
    }

    private static List<FunctionCallContent> ExtractToolCallsFromText(string text) {
        var calls = new List<FunctionCallContent>();

        // Find all JSON objects starting with {"name":
        foreach (Match match in ToolCallStartRegex().Matches(text)) {
            var jsonSlice = ExtractBalancedJsonObject(text, match.Index);
            if (jsonSlice is null)
                continue;

            try {
                using var doc = JsonDocument.Parse(jsonSlice);
                var root = doc.RootElement;

                if (root.TryGetProperty("name", out var nameProp) &&
                    nameProp.ValueKind == JsonValueKind.String) {
                    var toolName = nameProp.GetString()!;
                    if (!KnownToolNames.Contains(toolName))
                        continue;

                    var args = new Dictionary<string, object?>();
                    if (root.TryGetProperty("arguments", out var argsProp) &&
                        argsProp.ValueKind == JsonValueKind.Object) {
                        foreach (var prop in argsProp.EnumerateObject()) {
                            args[prop.Name] = prop.Value.ValueKind switch {
                                JsonValueKind.String => prop.Value.GetString(),
                                JsonValueKind.Number => prop.Value.TryGetInt64(out var l) ? l : prop.Value.GetDouble(),
                                JsonValueKind.True => true,
                                JsonValueKind.False => false,
                                JsonValueKind.Null => null,
                                _ => prop.Value.GetRawText()
                            };
                        }
                    }

                    calls.Add(new FunctionCallContent(
                        callId: $"call_{Guid.NewGuid():N}"[..16],
                        name: toolName,
                        arguments: args));
                }
            }
            catch (JsonException) {
                // Ignore malformed JSON snippets
            }
        }

        return calls;
    }

    private static string? ExtractBalancedJsonObject(string text, int startIndex) {
        var depth = 0;
        var inString = false;
        var escape = false;

        for (int i = startIndex; i < text.Length; i++) {
            var c = text[i];

            if (escape) {
                escape = false;
                continue;
            }

            if (c == '\\' && inString) {
                escape = true;
                continue;
            }

            if (c == '"') {
                inString = !inString;
                continue;
            }

            if (inString)
                continue;

            if (c == '{') depth++;
            else if (c == '}') {
                depth--;
                if (depth == 0)
                    return text[startIndex..(i + 1)];
            }
        }

        return null;
    }

    [GeneratedRegex(@"\{\s*""name""\s*:", RegexOptions.Compiled)]
    private static partial Regex ToolCallStartRegex();
}

