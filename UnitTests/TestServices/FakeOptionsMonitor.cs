using Microsoft.Extensions.Options;

namespace UnitTests.TestServices {
    internal sealed class FakeOptionsMonitor<T>(T initialValue) : IOptionsMonitor<T> {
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
}
