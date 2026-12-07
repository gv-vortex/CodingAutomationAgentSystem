using Application.Interfaces;
using Domain.Models;
using System;
using System.Collections.Generic;
using System.Text;

namespace UnitTests.TestServices {
    internal sealed class FakeSandboxRunner : ISandboxRunner {
        private readonly Queue<BuildTestResult> _queuedResults = new();

        public BuildTestResult ResultToReturn { get; set; } = BuildTestResult.Success("OK", "OK");
        public string DotnetCommandOutputToReturn { get; set; } = string.Empty;
        public Exception? ExceptionToThrow { get; set; }
        public int RunBuildAndTestsCallCount { get; private set; }
        public string? LastRepositoryPath { get; private set; }

        public void EnqueueResult(BuildTestResult result) => _queuedResults.Enqueue(result);

        public Task<BuildTestResult> RunBuildAndTestsAsync(string repositoryPath, CancellationToken ct = default) {
            ct.ThrowIfCancellationRequested();
            RunBuildAndTestsCallCount++;
            LastRepositoryPath = repositoryPath;

            if (ExceptionToThrow is not null)
                throw ExceptionToThrow;

            var result = _queuedResults.Count > 0 ? _queuedResults.Dequeue() : ResultToReturn;
            return Task.FromResult(result);
        }

        public Task<string> RunDotnetCommandAsync(string repositoryPath, string arguments, CancellationToken ct = default) {
            ct.ThrowIfCancellationRequested();
            LastRepositoryPath = repositoryPath;

            if (ExceptionToThrow is not null)
                throw ExceptionToThrow;

            return Task.FromResult(DotnetCommandOutputToReturn);
        }
    }
}
