using Infrastructure.AI;
using Microsoft.Extensions.AI;
using System;
using System.Collections.Generic;
using System.Text;

namespace UnitTests.Infrastructure {

    public sealed class QwenTextToolCallParserClientTests {
        private static readonly ChatOptions OptionsWithTools = new() {
            Tools = [AIFunctionFactory.Create(() => "ok", name: "CreateOrOverwriteFile")]
        };

        /// <summary>
        /// tests the real-world scenario with qwen2.5-coder:7b (multiple JSON tool calls within the text)
        /// </summary>
        [Fact]
        public async Task GetResponseAsync_WhenRawJsonToolCallsInText_ConvertsToFunctionCallContent() {
            // Arrange
            const string rawModelOutput = """
            I will create the files now.
            {"name": "GetRepositoryStructure", "arguments": {}}
            {"name": "CreateOrOverwriteFile", "arguments": {"relativePath": "DemoLib/StringHelper.cs", "content": "public class StringHelper {}"}}
            """;

            var innerClient = new FakeInnerChatClient(new ChatResponse(new ChatMessage(ChatRole.Assistant, rawModelOutput)));
            using var sut = new QwenTextToolCallParserClient(innerClient);

            // Act
            var response = await sut.GetResponseAsync([new ChatMessage(ChatRole.User, "Implement")], OptionsWithTools);

            // Assert
            var functionCalls = response.Messages
                .SelectMany(m => m.Contents)
                .OfType<FunctionCallContent>()
                .ToList();

            Assert.Equal(2, functionCalls.Count);
            Assert.Equal("GetRepositoryStructure", functionCalls[0].Name);
            Assert.Empty(functionCalls[0].Arguments!);

            Assert.Equal("CreateOrOverwriteFile", functionCalls[1].Name);
            Assert.Equal("DemoLib/StringHelper.cs", functionCalls[1].Arguments!["relativePath"]);
            Assert.Equal("public class StringHelper {}", functionCalls[1].Arguments!["content"]);
        }

        /// <summary>
        /// ensures that for models which return a native `tool_call`, the decorator does not make changes to the call
        /// </summary>
        [Fact]
        public async Task GetResponseAsync_WhenNativeFunctionCallAlreadyExists_ReturnsOriginalResponseUnchanged() {
            // Arrange
            var nativeCall = new FunctionCallContent("call_123", "RunBuildAndTests", new Dictionary<string, object?>());
            var originalResponse = new ChatResponse(new ChatMessage(ChatRole.Assistant, [nativeCall]));

            var innerClient = new FakeInnerChatClient(originalResponse);
            using var sut = new QwenTextToolCallParserClient(innerClient);

            // Act
            var response = await sut.GetResponseAsync([new ChatMessage(ChatRole.User, "Build")], OptionsWithTools);

            // Assert
            Assert.Same(originalResponse, response);
        }

        /// <summary>
        /// verifies protection against functions invented by the model that are outside the allowlist (KnownToolNames)
        /// </summary>
        [Fact]
        public async Task GetResponseAsync_WhenUnknownToolNameInJson_IgnoresItForSecurity() {
            // Arrange
            const string maliciousOutput = """
            {"name": "DeleteEntireProject", "arguments": {"force": true}}
            """;

            var originalResponse = new ChatResponse(new ChatMessage(ChatRole.Assistant, maliciousOutput));
            var innerClient = new FakeInnerChatClient(originalResponse);
            using var sut = new QwenTextToolCallParserClient(innerClient);

            // Act
            var response = await sut.GetResponseAsync([new ChatMessage(ChatRole.User, "Test")], OptionsWithTools);

            // Assert
            var functionCalls = response.Messages
                .SelectMany(m => m.Contents)
                .OfType<FunctionCallContent>()
                .ToList();

            Assert.Empty(functionCalls);
            Assert.Equal(maliciousOutput, response.Text);
        }
        /// <summary>
        /// tests the parser for balanced braces {} on real C# code with many nested blocks.
        /// </summary>
        [Fact]
        public async Task GetResponseAsync_WhenContentContainsNestedBracesInCode_ExtractsBalancedJsonCorrectly() {
            // Arrange: C# code inside "content" has many { and } braces
            const string outputWithNestedBraces = """
            {"name": "CreateOrOverwriteFile", "arguments": {"relativePath": "Test.cs", "content": "namespace Demo { public class Foo { void Bar() { if (true) { } } } }"}}
            """;

            var innerClient = new FakeInnerChatClient(new ChatResponse(new ChatMessage(ChatRole.Assistant, outputWithNestedBraces)));
            using var sut = new QwenTextToolCallParserClient(innerClient);

            // Act
            var response = await sut.GetResponseAsync([new ChatMessage(ChatRole.User, "Write")], OptionsWithTools);

            // Assert
            var call = Assert.Single(response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
            Assert.Equal("CreateOrOverwriteFile", call.Name);
            Assert.Equal("namespace Demo { public class Foo { void Bar() { if (true) { } } } }", call.Arguments!["content"]);
        }
        /// <summary>
        /// verifies that no unnecessary parsing occurs for agents without tools
        /// </summary>
        [Fact]
        public async Task GetResponseAsync_WhenNoToolsProvidedInOptions_DoesNotParseText() {
            // Arrange
            const string rawJson = """{"name": "GetRepositoryStructure", "arguments": {}}""";
            var originalResponse = new ChatResponse(new ChatMessage(ChatRole.Assistant, rawJson));
            var innerClient = new FakeInnerChatClient(originalResponse);
            using var sut = new QwenTextToolCallParserClient(innerClient);

            // Act (options is null)
            var response = await sut.GetResponseAsync([new ChatMessage(ChatRole.User, "Plan")], options: null);

            // Assert
            Assert.Same(originalResponse, response);
        }

        private sealed class FakeInnerChatClient(ChatResponse responseToReturn) : IChatClient {
            public Task<ChatResponse> GetResponseAsync(
                IEnumerable<ChatMessage> messages,
                ChatOptions? options = null,
                CancellationToken cancellationToken = default) =>
                Task.FromResult(responseToReturn);

            public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
                IEnumerable<ChatMessage> messages,
                ChatOptions? options = null,
                CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();

            public object? GetService(Type serviceType, object? serviceKey = null) => null;

            public void Dispose() { }
        }
    }
}
