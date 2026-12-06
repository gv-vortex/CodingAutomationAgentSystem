using Application.Agents;
using Application.Interfaces;
using Application.Workflows;
using Domain.Enums;
using Domain.Models;
using Infrastructure.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OrchestratorApi.Endpoints;
using System.Net.ServerSentEvents;
using System.Text.Json;
using static OrchestratorApi.Endpoints.HealthEndpoints;
using static OrchestratorApi.Endpoints.TaskEndpoints;

namespace UnitTests.Api;

public sealed class EndpointTests : IDisposable {
    private readonly string _tempRepoPath;

    public EndpointTests() {
        _tempRepoPath = Path.Combine(Path.GetTempPath(), $"CodeAutoApiTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRepoPath);
    }

    public void Dispose() {
        if (Directory.Exists(_tempRepoPath)) {
            Directory.Delete(_tempRepoPath, recursive: true);
        }
    }

    #region HealthEndpoints Tests

    [Fact]
    public void GetHealth_ReturnsOkWithCurrentOllamaModels() {
        var monitor = new FakeOptionsMonitor<OllamaSettings>(new OllamaSettings {
            ReasoningModel = "deepseek-r1:14b",
            CodingModel = "qwen2.5-coder:7b"
        });

        var result = HealthEndpoints.GetHealth(monitor);

        var okResult = Assert.IsType<Ok<HealthResponse>>(result);
        Assert.Equal(StatusCodes.Status200OK, okResult.StatusCode);
        Assert.NotNull(okResult.Value);
        Assert.Equal("Healthy", okResult.Value.Status);
        Assert.Equal("deepseek-r1:14b", okResult.Value.ReasoningModel);
        Assert.Equal("qwen2.5-coder:7b", okResult.Value.CodingModel);
    }

    #endregion

    #region TaskEndpoints - StreamCodingTask Tests

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/non/existent/path/12345")]
    public void StreamCodingTask_WhenRepositoryPathIsInvalid_ReturnsBadRequest(string invalidPath) {
        var orchestrator = CreateDummyOrchestrator();
        var request = new StartCodingTaskRequest(invalidPath, "Add feature");

        var result = TaskEndpoints.StreamCodingTask(request, orchestrator, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequest<ApiErrorResponse>>(result);
        Assert.Contains("Repository directory does not exist", badRequest.Value?.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void StreamCodingTask_WhenRequirementIsEmpty_ReturnsBadRequest(string emptyRequirement) {
        var orchestrator = CreateDummyOrchestrator();
        var request = new StartCodingTaskRequest(_tempRepoPath, emptyRequirement);

        var result = TaskEndpoints.StreamCodingTask(request, orchestrator, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequest<ApiErrorResponse>>(result);
        Assert.Equal("Requirement cannot be empty.", badRequest.Value?.Error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(25)]
    public void StreamCodingTask_WhenMaxIterationsOutOfRange_ReturnsBadRequest(int invalidIterations) {
        var orchestrator = CreateDummyOrchestrator();
        var request = new StartCodingTaskRequest(_tempRepoPath, "Valid requirement", MaxIterations: invalidIterations);

        var result = TaskEndpoints.StreamCodingTask(request, orchestrator, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequest<ApiErrorResponse>>(result);
        Assert.Equal("MaxIterations must be between 1 and 20.", badRequest.Value?.Error);
    }

    [Fact]
    public void StreamCodingTask_WhenRequestIsValid_ReturnsServerSentEventsResult() {
        var orchestrator = CreateDummyOrchestrator();
        var request = new StartCodingTaskRequest(_tempRepoPath, "Implement calculator");

        var result = TaskEndpoints.StreamCodingTask(request, orchestrator, CancellationToken.None);

        Assert.IsType<ServerSentEventsResult<CodingTaskProgressDto>>(result);
    }

    [Fact]
    public async Task StreamWorkflowEventsAsync_ExposesGitDiffOnlyAtAwaitingHumanApprovalStage() {
        var gitService = new FakeGitRepositoryService { DiffToReturn = "diff --git a/A.cs b/A.cs\n+class A {}" };
        var orchestrator = CreateCompletingOrchestrator(gitService);

        var sseItems = new List<SseItem<CodingTaskProgressDto>>();
        await foreach (var item in TaskEndpoints.StreamWorkflowEventsAsync(
            orchestrator,
            _tempRepoPath,
            "ai/test-branch",
            "Create class A",
            maxIterations: 2,
            CancellationToken.None)) {
            sseItems.Add(item);
        }

        Assert.NotEmpty(sseItems);

        // Verify early stages do NOT leak GitDiff payload
        var nonApprovalItems = sseItems.Where(i => i.Data.Stage != WorkflowStage.AwaitingHumanApproval);
        Assert.All(nonApprovalItems, item => Assert.Null(item.Data.GitDiff));

        // Verify final AwaitingHumanApproval stage DOES include GitDiff and matching SSE event type
        var approvalItem = sseItems.Last();
        Assert.Equal(nameof(WorkflowStage.AwaitingHumanApproval), approvalItem.EventType);
        Assert.Equal(WorkflowStage.AwaitingHumanApproval, approvalItem.Data.Stage);
        Assert.Equal("diff --git a/A.cs b/A.cs\n+class A {}", approvalItem.Data.GitDiff);
    }

    #endregion

    #region TaskEndpoints - ApproveCodingTaskAsync Tests

    [Theory]
    [InlineData("")]
    [InlineData("/does/not/exist/999")]
    public async Task ApproveCodingTaskAsync_WhenRepositoryPathIsInvalid_ReturnsBadRequest(string invalidPath) {
        var gitService = new FakeGitRepositoryService();
        var request = new ApproveTaskRequest(invalidPath);

        var result = await TaskEndpoints.ApproveCodingTaskAsync(request, gitService, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequest<ApiErrorResponse>>(result);
        Assert.Equal("Invalid repository path.", badRequest.Value?.Error);
        Assert.Empty(gitService.CommitCalls);
    }

    [Fact]
    public async Task ApproveCodingTaskAsync_WhenCustomCommitMessageProvided_CommitsWithCustomMessage() {
        var gitService = new FakeGitRepositoryService();
        var request = new ApproveTaskRequest(_tempRepoPath, "feat: custom human commit");

        var result = await TaskEndpoints.ApproveCodingTaskAsync(request, gitService, CancellationToken.None);

        var okResult = Assert.IsType<Ok<ApproveTaskResponse>>(result);
        Assert.Equal("Changes approved and finalized on feature branch.", okResult.Value?.Message);
        Assert.Single(gitService.CommitCalls);
        Assert.Equal((_tempRepoPath, "feat: custom human commit"), gitService.CommitCalls.Single());
    }

    [Fact]
    public async Task ApproveCodingTaskAsync_WhenCommitMessageIsNull_UsesDefaultCommitMessage() {
        var gitService = new FakeGitRepositoryService();
        var request = new ApproveTaskRequest(_tempRepoPath, FinalCommitMessage: null);

        var result = await TaskEndpoints.ApproveCodingTaskAsync(request, gitService, CancellationToken.None);

        Assert.IsType<Ok<ApproveTaskResponse>>(result);
        Assert.Equal((_tempRepoPath, "chore(ai): human approved changes"), gitService.CommitCalls.Single());
    }

    #endregion

    #region Helpers & Manual Fakes

    private static CodingAutomationOrchestrator CreateDummyOrchestrator() =>
        CreateCompletingOrchestrator(new FakeGitRepositoryService());

    private static CodingAutomationOrchestrator CreateCompletingOrchestrator(FakeGitRepositoryService gitService) {
        var chatClient = new ScriptedChatClient();
        var factory = new CodingAgentFactory(chatClient, chatClient);
        return new CodingAutomationOrchestrator(
            factory,
            new FakeWorkspaceFileService(),
            new FakeSandboxRunner(),
            gitService);
    }

    private sealed class ScriptedChatClient : IChatClient {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) {
            var fullText = string.Join("\n", messages.Select(m => m.Text)) + "\n" + (options?.Instructions ?? string.Empty);

            string reply;
            if (fullText.Contains(AgentPromptTemplates.PlannerInstructions, StringComparison.Ordinal)) {
                reply = JsonSerializer.Serialize(new ImplementationPlan("Plan summary", [], []));
            }
            else if (fullText.Contains(AgentPromptTemplates.CodeReviewerInstructions, StringComparison.Ordinal)) {
                reply = JsonSerializer.Serialize(new ReviewFeedback(ReviewerRole.CodeReviewer, true, []));
            }
            else if (fullText.Contains(AgentPromptTemplates.ArchitectGuardianInstructions, StringComparison.Ordinal)) {
                reply = JsonSerializer.Serialize(new ReviewFeedback(ReviewerRole.ArchitectGuardian, true, []));
            }
            else {
                reply = "Done";
            }

            return Task.FromResult(new ChatResponse([new ChatMessage(ChatRole.Assistant, reply)]));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T> {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class FakeWorkspaceFileService : IWorkspaceFileService {
        public Task<string> GetRepositoryTreeAsync(string repositoryPath, CancellationToken ct = default) => Task.FromResult(string.Empty);
        public Task<string> ReadFileAsync(string repositoryPath, string relativePath, CancellationToken ct = default) => Task.FromResult(string.Empty);
        public Task WriteFileAsync(string repositoryPath, string relativePath, string content, CancellationToken ct = default) => Task.CompletedTask;
        public Task ApplySearchReplaceAsync(string repositoryPath, string relativePath, string searchBlock, string replaceBlock, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<string>> SearchInFilesAsync(string repositoryPath, string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }
    private sealed class FakeSandboxRunner : ISandboxRunner {
        public Task<BuildTestResult> RunBuildAndTestsAsync(string repositoryPath, CancellationToken ct = default) =>
        Task.FromResult(BuildTestResult.Success("OK", "OK"));
        public Task<string> RunDotnetCommandAsync(string repositoryPath, string arguments, CancellationToken ct = default) =>
        Task.FromResult(string.Empty);
    }
    private sealed class FakeGitRepositoryService : IGitRepositoryService {
        public List<(string RepoPath, string Message)> CommitCalls { get; } = [];
        public string DiffToReturn { get; set; } = string.Empty;
        public Task EnsureFeatureBranchAsync(string repositoryPath, string branchName, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> GetCurrentDiffAsync(string repositoryPath, CancellationToken ct = default) => Task.FromResult(DiffToReturn);
        public Task CommitChangesAsync(string repositoryPath, string commitMessage, CancellationToken ct = default) {
            CommitCalls.Add((repositoryPath, commitMessage));
            return Task.CompletedTask;
        }
    }
    #endregion
}
