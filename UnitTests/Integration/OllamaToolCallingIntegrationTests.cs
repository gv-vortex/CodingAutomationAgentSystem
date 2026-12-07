using Application.Agents;
using Infrastructure.AI;
using Infrastructure.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace UnitTests.Integration {
    // To run the tests without this use: dotnet test --filter "Category!=LiveOllama"

    [Trait("Category", "LiveOllama")]
    public sealed class OllamaToolCallingIntegrationTests {
        // *** Note: This test is slow and is skipped to avoid configure test category filter!
        /// <summary>
        /// Contract / Resilience test — to ensures that production configuration works with the selected model.
        /// </summary>
        [Fact(Skip = "Contract / Resilience test - skip it as a slow running test.")]
        public async Task CodingModel_WithToolPipeline_InvokesToolViaNativeOrFallbackParser() {
            // Skip gracefully if local Ollama server is not running
            if (!await IsOllamaAvailableAsync("http://localhost:11434"))
                return;

            var settings = Options.Create(new OllamaSettings {
                Endpoint = "http://localhost:11434",
                CodingModel = "qwen2.5-coder:7b"
            });

            var monitor = new StaticOptionsMonitor<OllamaSettings>(settings.Value);
            var toolWasCalled = false;

            var sampleTool = AIFunctionFactory.Create(
                ([Description("Relative file path")] string path) => {
                    toolWasCalled = true;
                    return $"Created {path}";
                },
                name: "CreateOrOverwriteFile",
                description: "Creates a file on disk.");

            using IChatClient client = new QwenTextToolCallParserClient(
                    new ReloadableOllamaChatClient(monitor, s => s.CodingModel))
                .AsBuilder()
                .UseFunctionInvocation()
                .Build();

            var options = new ChatOptions { Tools = [sampleTool] };
            await client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Call CreateOrOverwriteFile with path 'Demo.cs'.")],
                options);

            Assert.True(toolWasCalled, "Expected the model to invoke CreateOrOverwriteFile either natively or via QwenTextToolCallParserClient.");
        }

        /// <summary>
        /// Diagnostic / Benchmark test — shows when the model is sufficiently capable (e.g., qwen2.5-coder:14b or 32b) to allow removal of `QwenTextToolCallParserClient` in the future.
        /// </summary>
        [Fact(Skip = "Diagnostic benchmark: qwen2.5-coder:7b emits raw JSON in text, handled by QwenTextToolCallParserClient.")]
        public async Task CodingModel_WithoutFallbackParser_EmitsNativeFunctionCall() {
            if (!await IsOllamaAvailableAsync("http://localhost:11434"))
                return;

            var monitor = new StaticOptionsMonitor<OllamaSettings>(new OllamaSettings {
                Endpoint = "http://localhost:11434",
                CodingModel = "qwen2.5-coder:7b"
            });

            // БЕЗ QwenTextToolCallParserClient и БЕЗ UseFunctionInvocation — гледаме директния отговор на Ollama!
            using IChatClient rawClient = new ReloadableOllamaChatClient(monitor, s => s.CodingModel);

            var tools = new List<AITool>
            {
                AIFunctionFactory.Create(() => "", name: "GetRepositoryStructure"),
                AIFunctionFactory.Create((string path) => "", name: "ReadFileContent"),
                AIFunctionFactory.Create((string query) => "", name: "SearchCodebase"),
                AIFunctionFactory.Create((string relativePath, string content) => "", name: "CreateOrOverwriteFile"),
                AIFunctionFactory.Create((string relativePath, string search, string replace) => "", name: "EditFileBlock"),
                AIFunctionFactory.Create(() => "", name: "RunBuildAndTests")
            };

            var options = new ChatOptions {
                Instructions = AgentPromptTemplates.CoderInstructions,
                Tools = tools
            };

            var response = await rawClient.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Create file DemoLib/StringHelper.cs with class StringHelper.")],
                options);

            var nativeCalls = response.Messages
                .SelectMany(m => m.Contents)
                .OfType<FunctionCallContent>()
                .ToList();

            Assert.NotEmpty(nativeCalls); // Ще фейлне, ако qwen2.5-coder:7b изплюе суров JSON вместо нативен tool_call!
        }

        private static async Task<bool> IsOllamaAvailableAsync(string endpoint) {
            try {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
                var response = await http.GetAsync($"{endpoint}/api/tags");
                return response.IsSuccessStatusCode;
            }
            catch {
                return false;
            }
        }

        private sealed class StaticOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T> {
            public T CurrentValue => currentValue;
            public T Get(string? name) => currentValue;
            public IDisposable? OnChange(Action<T, string?> listener) => null;
        }
    }
}
