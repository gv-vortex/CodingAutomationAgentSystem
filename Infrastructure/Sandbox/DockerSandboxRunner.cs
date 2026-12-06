using Application.Interfaces;
using Docker.DotNet;
using Docker.DotNet.Models;
using Domain.Models;
using Infrastructure.Configuration;
using Microsoft.Extensions.Options;
using System.Text.RegularExpressions;

namespace Infrastructure.Sandbox {
    /// <summary>
    /// Isolated .NET container without a network
    /// </summary>
    public sealed partial class DockerSandboxRunner : ISandboxRunner, IAsyncDisposable {
        private readonly DockerClient _dockerClient;
        private readonly IOptionsMonitor<DockerSettings> _optionsMonitor;
        //Move to settings private const string SdkImage = "https://microsoft.com"; //TODO update with correct image

        public DockerSandboxRunner(IOptionsMonitor<DockerSettings> optionsMonitor) {
            ArgumentNullException.ThrowIfNull(optionsMonitor);
            _optionsMonitor = optionsMonitor;
            // It works automatically on both Windows (npipe://./pipe/docker_engine) and Linux/macOS (unix:///var/run/docker.sock).
            _dockerClient = new DockerClientConfiguration().CreateClient();
        }

        public async Task<BuildTestResult> RunBuildAndTestsAsync(string repositoryPath, CancellationToken ct = default) {
            //var buildCmd = "dotnet build --configuration Release --no-restore --nologo";
            //var buildCmd = "dotnet build --configuration Release --nologo -p:BaseIntermediateOutputPath=/tmp/obj/ -p:OutputPath=/tmp/bin/";
            var buildCmd = "dotnet restore --source /root/.nuget/packages --nologo && dotnet build --configuration Release --no-restore --nologo";
            var (buildExit, buildOut, buildErr) = await ExecuteInContainerAsync(repositoryPath, buildCmd, ct);

            var combinedBuild = $"{buildOut}\n{buildErr}".Trim();
            if (buildExit != 0) {
                var errors = ExtractErrors(combinedBuild);
                return BuildTestResult.Failure(combinedBuild, string.Empty, errors);
            }

            var testCmd = "dotnet test --configuration Release --no-build --nologo --verbosity normal";
            //var testCmd = "dotnet test --configuration Release --no-build --nologo -p:BaseIntermediateOutputPath=/tmp/obj/ -p:OutputPath=/tmp/bin/";
            var (testExit, testOut, testErr) = await ExecuteInContainerAsync(repositoryPath, testCmd, ct);

            var combinedTest = $"{testOut}\n{testErr}".Trim();
            if (testExit != 0) {
                var errors = ExtractErrors(combinedTest);
                return BuildTestResult.Failure(combinedBuild, combinedTest, errors);
            }

            return BuildTestResult.Success(combinedBuild, combinedTest);
        }

        public async Task<string> RunDotnetCommandAsync(string repositoryPath, string arguments, CancellationToken ct = default) {
            var (_, stdout, stderr) = await ExecuteInContainerAsync(repositoryPath, $"dotnet {arguments}", ct);
            return $"{stdout}\n{stderr}".Trim();
        }

        private async Task<(long ExitCode, string Stdout, string Stderr)> ExecuteInContainerAsync(
                                string repositoryPath,
                                string shellCommand,
                                CancellationToken ct) {
            var settings = _optionsMonitor.CurrentValue;
            var fullRepoPath = Path.GetFullPath(repositoryPath);
            var hostNugetCache = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".nuget",
                "packages");

            //var binds = new List<string>
            //    {
            //        $"{fullRepoPath}:/workspace"
            //    };

            //// Mount the local NuGet cache as read-only so that the build can run without internet access
            //if (Directory.Exists(hostNugetCache)) {
            //    binds.Add($"{hostNugetCache}:/root/.nuget/packages:ro");
            //}
            var mounts = new List<Mount> {
                new()
                {
                    Type = "bind",
                    Source = fullRepoPath,
                    Target = "/workspace",
                    ReadOnly = false
                }
            };

            // Mount the local NuGet cache as read-only so that the build can run without internet access
            if (Directory.Exists(hostNugetCache)) {
                mounts.Add(new Mount {
                    Type = "bind",
                    Source = hostNugetCache,
                    Target = "/root/.nuget/packages",
                    ReadOnly = true
                });
            }

            var createResponse = await _dockerClient.Containers.CreateContainerAsync(new CreateContainerParameters {
                Image = settings.SdkImage,
                WorkingDir = "/workspace",
                Cmd = ["sh", "-c", shellCommand],
                Env =
                [
                    "DOTNET_CLI_TELEMETRY_OPTOUT=1",
                "DOTNET_NOLOGO=1",
                "NUGET_PACKAGES=/root/.nuget/packages"
                ],
                HostConfig = new HostConfig {
                    Mounts = mounts,
                    NetworkMode = "none", // Complete network isolation
                    Memory = settings.MemoryLimitMb * 1024L * 1024L,
                    NanoCPUs = (long)(settings.CpuLimit * 1_000_000_000)
                }
            }, ct);

            var containerId = createResponse.ID;

            try {
                await _dockerClient.Containers.StartContainerAsync(containerId, new ContainerStartParameters(), ct);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromMinutes(settings.ExecutionTimeoutMinutes));

                var logStream = await _dockerClient.Containers.GetContainerLogsAsync(
                    containerId,
                    tty: false,
                    new ContainerLogsParameters { ShowStdout = true, ShowStderr = true, Follow = true },
                    timeoutCts.Token);

                var waitResponse = await _dockerClient.Containers.WaitContainerAsync(containerId, timeoutCts.Token);
                var (stdout, stderr) = await logStream.ReadOutputToEndAsync(timeoutCts.Token);

                return (waitResponse.StatusCode, stdout, stderr);
            }
            finally {
                await _dockerClient.Containers.RemoveContainerAsync(
                    containerId,
                    new ContainerRemoveParameters { Force = true },
                    CancellationToken.None);
            }
        }

        public static IReadOnlyList<string> ExtractErrors(string output) {
            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var matched = lines
                .Where(l => ErrorLineRegex().IsMatch(l) || l.StartsWith("Failed ", StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .Take(25)
                .ToList();

            return matched.Count > 0 ? matched : ["Build or test exited with a non-zero code. See full output."];
        }

        [GeneratedRegex(@"(error\s+(CS|MSB|NU|NETSDK)\d+|Unhandled exception)", RegexOptions.IgnoreCase)]
        private static partial Regex ErrorLineRegex();

        public ValueTask DisposeAsync() {
            _dockerClient.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
