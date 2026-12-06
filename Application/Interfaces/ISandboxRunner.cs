using Domain.Models;

namespace Application.Interfaces {
    /// <summary>
    /// Used for deterministic execution in an isolated Docker container (without network access)
    /// </summary>
    public interface ISandboxRunner {
        Task<BuildTestResult> RunBuildAndTestsAsync(string repositoryPath, CancellationToken ct = default);
        Task<string> RunDotnetCommandAsync(string repositoryPath, string arguments, CancellationToken ct = default);
    }
}
