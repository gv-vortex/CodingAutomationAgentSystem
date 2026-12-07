using Application.Agents;
using Microsoft.Extensions.AI;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace UnitTests.TestServices {
    internal sealed class FakeChatClient : IChatClient {
        private readonly ConcurrentDictionary<string, ConcurrentQueue<string>> _responsesByRole = new();
        private readonly List<(string AgentRole, string Prompt)> _capturedUserPrompts = [];
        private readonly object _lock = new();
        /// <summary>
        /// Optional direct ChatResponse override (useful for middleware/decorator unit tests like QwenTextToolCallParserClientTests).
        /// </summary>
        public ChatResponse? NextResponse { get; set; }

        public IReadOnlyList<(string AgentRole, string Prompt)> CapturedUserPrompts {
            get {
                lock (_lock) {
                    return [.. _capturedUserPrompts];
                }
            }
        }

        public void EnqueueAgentJsonResponse<T>(string agentRole, T payload) {
            var json = JsonSerializer.Serialize(payload);
            var queue = _responsesByRole.GetOrAdd(agentRole, _ => new ConcurrentQueue<string>());
            queue.Enqueue(json);
        }
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) {
            cancellationToken.ThrowIfCancellationRequested();
            if (NextResponse is not null) {
                return Task.FromResult(NextResponse);
            }
            var messageList = messages.ToList();
            var role = DetectAgentRole(messageList, options);
            var userPrompt = messageList.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
            lock (_lock) {
                _capturedUserPrompts.Add((role, userPrompt));
            }
            var responseText = "OK";
            if (_responsesByRole.TryGetValue(role, out var queue) && queue.TryDequeue(out var queued)) {
                responseText = queued;
            }
            return Task.FromResult(new ChatResponse([new ChatMessage(ChatRole.Assistant, responseText)]));
        }
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException("Streaming not used directly in orchestrator tests.");
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
        private static string DetectAgentRole(List<ChatMessage> messages, ChatOptions? options) {
            var fullContext = string.Join("\n", messages.Select(m => $"{m.AuthorName} {m.Text}"))
                              + "\n" + (options?.Instructions ?? string.Empty);

            if (fullContext.Contains(AgentPromptTemplates.ArchitectGuardianInstructions, StringComparison.Ordinal))
                return "ArchitectGuardian";

            if (fullContext.Contains(AgentPromptTemplates.CodeReviewerInstructions, StringComparison.Ordinal))
                return "CodeReviewer";

            if (fullContext.Contains(AgentPromptTemplates.PlannerInstructions, StringComparison.Ordinal))
                return "Planner";

            if (fullContext.Contains(AgentPromptTemplates.TestWriterInstructions, StringComparison.Ordinal))
                return "TestWriter";

            if (fullContext.Contains(AgentPromptTemplates.CoderInstructions, StringComparison.Ordinal))
                return "Coder";

            return "Unknown";
        }
    }
}
