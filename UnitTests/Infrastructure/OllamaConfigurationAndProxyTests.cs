using Infrastructure;
using Infrastructure.AI;
using Infrastructure.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;

namespace UnitTests.Infrastructure;

public sealed class OllamaConfigurationAndProxyTests {
    #region OllamaSettings Validation Tests

    [Fact]
    public void OllamaSettings_DefaultValues_AreValid() {
        var settings = new OllamaSettings();
        var results = ValidateModel(settings);

        Assert.Empty(results);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-valid-url")]
    [InlineData("localhost:11434")] // Missing scheme (http://)
    public void OllamaSettings_WhenEndpointIsInvalid_FailsValidation(string invalidEndpoint) {
        var settings = new OllamaSettings { Endpoint = invalidEndpoint };
        var results = ValidateModel(settings);

        Assert.Contains(results, r => r.MemberNames.Contains(nameof(OllamaSettings.Endpoint)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void OllamaSettings_WhenModelsAreEmpty_FailsValidation(string invalidModel) {
        var settings = new OllamaSettings {
            ReasoningModel = invalidModel,
            CodingModel = invalidModel
        };

        var results = ValidateModel(settings);

        Assert.Contains(results, r => r.MemberNames.Contains(nameof(OllamaSettings.ReasoningModel)));
        Assert.Contains(results, r => r.MemberNames.Contains(nameof(OllamaSettings.CodingModel)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(121)]
    public void OllamaSettings_WhenTimeoutIsOutOfRange_FailsValidation(int invalidTimeout) {
        var settings = new OllamaSettings { TimeoutMinutes = invalidTimeout };
        var results = ValidateModel(settings);

        Assert.Contains(results, r => r.MemberNames.Contains(nameof(OllamaSettings.TimeoutMinutes)));
    }

    [Fact]
    public void AddInfrastructureServices_WhenConfigurationIsInvalid_ThrowsOptionsValidationExceptionOnAccess() {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> {
            ["Ollama:Endpoint"] = "invalid-url",
            ["Ollama:TimeoutMinutes"] = "-10"
        });

        builder.AddInfrastructureServices();
        using var host = builder.Build();

        Assert.Throws<OptionsValidationException>(() =>
            host.Services.GetRequiredService<IOptions<OllamaSettings>>().Value);
    }

    #endregion

    #region ReloadableOllamaChatClient Proxy Tests

    [Fact]
    public async Task ReloadableOllamaChatClient_ForwardsCallsToInitialClient() {
        var initialSettings = new OllamaSettings { ReasoningModel = "qwen2.5-coder:7b" };
        var monitor = new FakeOptionsMonitor<OllamaSettings>(initialSettings);

        using var proxy = new ReloadableOllamaChatClient(
            monitor,
            s => s.ReasoningModel,
            s => new StubChatClient($"Response from {s.ReasoningModel}"));

        var response = await proxy.GetResponseAsync([new ChatMessage(ChatRole.User, "Hello")]);

        Assert.Equal("Response from qwen2.5-coder:7b", response.Text);
    }

    [Fact]
    public async Task ReloadableOllamaChatClient_WhenSettingsChange_HotSwapsToNewModelWithoutRestart() {
        var monitor = new FakeOptionsMonitor<OllamaSettings>(
            new OllamaSettings { CodingModel = "qwen2.5-coder:7b" });

        using var proxy = new ReloadableOllamaChatClient(
            monitor,
            s => s.CodingModel,
            s => new StubChatClient($"Model: {s.CodingModel}"));

        // Verify initial model
        var firstResponse = await proxy.GetResponseAsync([new ChatMessage(ChatRole.User, "Hi")]);
        Assert.Equal("Model: qwen2.5-coder:7b", firstResponse.Text);

        // Simulate appsettings.json reload
        monitor.TriggerChange(new OllamaSettings { CodingModel = "deepseek-coder-v2:16b" });

        // Verify proxy now routes to the new model
        var secondResponse = await proxy.GetResponseAsync([new ChatMessage(ChatRole.User, "Hi")]);
        Assert.Equal("Model: deepseek-coder-v2:16b", secondResponse.Text);
    }

    [Fact]
    public async Task ReloadableOllamaChatClient_WhenReloadedSettingsAreInvalid_RetainsPreviousWorkingClient() {
        var monitor = new FakeOptionsMonitor<OllamaSettings>(
            new OllamaSettings { Endpoint = "http://localhost:11434", ReasoningModel = "qwen2.5-coder:7b" });

        using var proxy = new ReloadableOllamaChatClient(
            monitor,
            s => s.ReasoningModel,
            s => {
                // Simulate validation inside factory (e.g., invalid URI throws UriFormatException)
                _ = new Uri(s.Endpoint);
                if (string.IsNullOrWhiteSpace(s.ReasoningModel))
                    throw new ArgumentException("Empty model");

                return new StubChatClient($"Healthy: {s.ReasoningModel}");
            });

        // Simulate corrupt/incomplete edit in appsettings.json
        monitor.TriggerChange(new OllamaSettings { Endpoint = "not-a-uri", ReasoningModel = "" });

        // Proxy should gracefully keep using the previous working client
        var response = await proxy.GetResponseAsync([new ChatMessage(ChatRole.User, "Still working?")]);
        Assert.Equal("Healthy: qwen2.5-coder:7b", response.Text);
    }

    [Fact]
    public void ReloadableOllamaChatClient_Dispose_DisposesCurrentClientAndUnsubscribes() {
        var monitor = new FakeOptionsMonitor<OllamaSettings>(new OllamaSettings());
        var innerClient = new StubChatClient("OK");

        var proxy = new ReloadableOllamaChatClient(
            monitor,
            s => s.ReasoningModel,
            _ => innerClient);

        proxy.Dispose();

        Assert.True(innerClient.IsDisposed);
        Assert.True(monitor.WasListenerDisposed);
    }

    #endregion

    #region Helpers & Manual Fakes

    private static List<ValidationResult> ValidateModel(object model) {
        var results = new List<ValidationResult>();
        var context = new ValidationContext(model);
        Validator.TryValidateObject(model, context, results, validateAllProperties: true);
        return results;
    }

    private sealed class FakeOptionsMonitor<T>(T initialValue) : IOptionsMonitor<T> {
        private Action<T, string?>? _listener;

        public T CurrentValue { get; private set; } = initialValue;
        public bool WasListenerDisposed { get; private set; }

        public T Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<T, string?> listener) {
            _listener = listener;
            return new ChangeSubscription(() => {
                _listener = null;
                WasListenerDisposed = true;
            });
        }

        public void TriggerChange(T newValue) {
            CurrentValue = newValue;
            _listener?.Invoke(newValue, Options.DefaultName);
        }

        private sealed class ChangeSubscription(Action onDispose) : IDisposable {
            public void Dispose() => onDispose();
        }
    }

    private sealed class StubChatClient(string replyText) : IChatClient {
        public bool IsDisposed { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse([new ChatMessage(ChatRole.Assistant, replyText)]));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() => IsDisposed = true;
    }

    #endregion
}

