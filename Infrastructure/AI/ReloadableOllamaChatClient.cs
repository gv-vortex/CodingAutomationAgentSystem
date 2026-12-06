using Infrastructure.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace Infrastructure.AI;

/// <summary>
/// Purpose of this class is to monitor IOptionsMonitor<OllamaSettings>. When appsettings.json changes, it automatically recreates the internal OllamaApiClient with the new models/address. I.e. ReloadableOllamaChatClient is a Smart Proxy over IChatClient to keep the Application layer clean while ensuring that agents are updated dynamically whenever appsettings.json is changes.
/// </summary>
public sealed class ReloadableOllamaChatClient : IChatClient {
    private readonly IOptionsMonitor<OllamaSettings> _optionsMonitor;
    private readonly Func<OllamaSettings, string> _modelSelector;
    private readonly Func<OllamaSettings, IChatClient> _clientFactory;
    private readonly IDisposable? _changeListener;
    private IChatClient _currentClient;
    private volatile bool _disposed;

    public ReloadableOllamaChatClient(
        IOptionsMonitor<OllamaSettings> optionsMonitor,
        Func<OllamaSettings, string> modelSelector)
        : this(optionsMonitor, modelSelector, settings => CreateDefaultOllamaClient(settings, modelSelector)) {
    }

    public ReloadableOllamaChatClient(IOptionsMonitor<OllamaSettings> optionsMonitor,
                            Func<OllamaSettings, string> modelSelector,
                            Func<OllamaSettings, IChatClient> clientFactory) {
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        ArgumentNullException.ThrowIfNull(modelSelector);
        ArgumentNullException.ThrowIfNull(clientFactory);

        _optionsMonitor = optionsMonitor;
        _modelSelector = modelSelector;
        _clientFactory = clientFactory;
        _currentClient = _clientFactory(_optionsMonitor.CurrentValue);

        // subscribe to changes in appsettings.json in real time
        _changeListener = _optionsMonitor.OnChange(newSettings => {
            if (_disposed)
                return;

            try {
                var nextClient = _clientFactory(newSettings);
                Interlocked.Exchange(ref _currentClient, nextClient);
            }
            catch (Exception) {
                // Do not fail in case the new settings in appsettings.json are invalid (e.g., an incomplete file write).
                // Keep the existing healthy client if appsettings.json contains incomplete or invalid values during edit.
            }
        });
    }

    private static IChatClient CreateDefaultOllamaClient(OllamaSettings settings, Func<OllamaSettings, string> modelSelector) {
        var model = modelSelector(settings);
        if (string.IsNullOrWhiteSpace(model))
            throw new ArgumentException("Model name cannot be null or whitespace.", nameof(settings));

        if (settings.TimeoutMinutes is < 1 or > 120)
            throw new ArgumentOutOfRangeException(nameof(settings), "TimeoutMinutes must be between 1 and 120.");

        var httpClient = new HttpClient {
            BaseAddress = new Uri(settings.Endpoint),
            Timeout = TimeSpan.FromMinutes(settings.TimeoutMinutes)
        };

        return new OllamaApiClient(httpClient, model);
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        Volatile.Read(ref _currentClient).GetResponseAsync(messages, options, cancellationToken);

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        Volatile.Read(ref _currentClient).GetStreamingResponseAsync(messages, options, cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        Volatile.Read(ref _currentClient).GetService(serviceType, serviceKey);

    public void Dispose() {
        if (_disposed)
            return;

        _disposed = true;
        _changeListener?.Dispose();
        Volatile.Read(ref _currentClient).Dispose();
    }
}

