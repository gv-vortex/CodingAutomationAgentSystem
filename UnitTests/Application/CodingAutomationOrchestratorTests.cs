using Application.Agents;
using Application.Interfaces;
using Application.Workflows;
using Domain.Enums;
using Domain.Models;
using Microsoft.Extensions.AI;
using System.Collections;
using System.Collections.Concurrent;
using System.Text.Json;
using UnitTests.TestServices;

namespace UnitTests.Application;

public sealed class CodingAutomationOrchestratorTests {
    private const string RepoPath = "/test/repo";
    private const string BranchName = "ai/task-test";
    private const string Requirement = "Implement user validation";

    private readonly FakeChatClient _reasoningChatClient;
    private readonly FakeChatClient _codingChatClient;
    private readonly FakeWorkspaceFileService _fileService;
    private readonly FakeSandboxRunner _sandboxRunner;
    private readonly FakeGitRepositoryService _gitService;
    private readonly CodingAutomationOrchestrator _sut;

    public CodingAutomationOrchestratorTests() {
        _reasoningChatClient = new FakeChatClient();
        _codingChatClient = new FakeChatClient();
        _fileService = new FakeWorkspaceFileService();
        _sandboxRunner = new FakeSandboxRunner();
        _gitService = new FakeGitRepositoryService();

        var agentFactory = new CodingAgentFactory(_reasoningChatClient, _codingChatClient);
        _sut = new CodingAutomationOrchestrator(agentFactory, _fileService, _sandboxRunner, _gitService);
    }

    #region Happy Path Tests

    [Fact]
    public async Task ExecuteTaskStreamAsync_WhenFirstIterationSucceedsAndIsApproved_CompletesAllStagesAndCommits() {
        // Arrange
        SetupDefaultPlannerResponse();
        SetupDefaultReviewerResponses(codeApproved: true, archApproved: true);
        _sandboxRunner.EnqueueResult(BuildTestResult.Success("Build OK", "Tests Passed: 3"));
        _gitService.DiffToReturn = "diff --git a/User.cs b/User.cs\n+public class User {}";

        // Act
        var states = await CollectStatesAsync();

        // Assert - Verify exact stage progression
        var stages = states.Select(s => s.CurrentStage).ToList();
        Assert.Equal(
        [
            WorkflowStage.Initialized,
            WorkflowStage.Planning,
            WorkflowStage.Planning,       // Yielded again after Plan is populated
            WorkflowStage.TestGeneration,
            WorkflowStage.Coding,
            WorkflowStage.Verification,
            WorkflowStage.Verification,   // Yielded again after LastVerificationResult is populated
            WorkflowStage.Reviewing,
            WorkflowStage.Reviewing,      // Yielded again after Reviews are populated
            WorkflowStage.AwaitingHumanApproval
        ], stages);

        var finalState = states.Last();
        Assert.Equal(1, finalState.Iteration);
        Assert.NotNull(finalState.Plan);
        Assert.Equal("Implement validation", finalState.Plan.Summary);
        Assert.True(finalState.LastVerificationResult?.IsSuccess);
        Assert.True(finalState.AreAllReviewsApproved);
        Assert.Equal(2, finalState.Reviews.Count);

        // Verify Git operations
        Assert.Equal((RepoPath, BranchName), _gitService.EnsureBranchCalls.Single());
        Assert.Single(_gitService.CommitCalls);
        Assert.Equal("feat(ai): Implement validation", _gitService.CommitCalls.Single().Message);
    }

    #endregion

    #region Self-Correction Loop Tests (Build/Test Failure)

    [Fact]
    public async Task ExecuteTaskStreamAsync_WhenVerificationFailsThenSucceeds_LoopsBackToCoderWithErrors() {
        // Arrange
        SetupDefaultPlannerResponse();
        SetupDefaultReviewerResponses(codeApproved: true, archApproved: true);

        // Iteration 1 fails build/tests; Iteration 2 succeeds
        _sandboxRunner.EnqueueResult(BuildTestResult.Failure(
            "Build FAILED",
            "Failed: 1",
            ["CS0103: The name 'Validate' does not exist"]));
        _sandboxRunner.EnqueueResult(BuildTestResult.Success("Build OK", "Passed: 1"));

        // Act
        var states = await CollectStatesAsync(maxIterations: 3);

        // Assert
        var finalState = states.Last();
        Assert.Equal(WorkflowStage.AwaitingHumanApproval, finalState.CurrentStage);
        Assert.Equal(2, finalState.Iteration);

        // Verify CoderAgent received the compiler error in Iteration 2's prompt
        var coderPrompts = _codingChatClient.CapturedUserPrompts
            .Where(p => p.AgentRole == "Coder")
            .ToList();

        Assert.Equal(2, coderPrompts.Count);
        Assert.Contains("Implement the solution according to the plan", coderPrompts[0].Prompt);
        Assert.Contains("BUILD / TEST FAILURES FROM SANDBOX", coderPrompts[1].Prompt);
        Assert.Contains("CS0103: The name 'Validate' does not exist", coderPrompts[1].Prompt);

        // Verify Review was NOT called during Iteration 1 when build failed
        Assert.Single(_gitService.CommitCalls);
    }

    #endregion

    #region Parallel Review Rejection Loop Tests

    [Fact]
    public async Task ExecuteTaskStreamAsync_WhenReviewRejectsThenApproves_LoopsBackWithReviewFeedback() {
        // Arrange
        SetupDefaultPlannerResponse();
        _sandboxRunner.EnqueueResult(BuildTestResult.Success("Build OK", "Passed: 2"));
        _sandboxRunner.EnqueueResult(BuildTestResult.Success("Build OK", "Passed: 2"));

        // Iteration 1: CodeReviewer approves, ArchitectGuardian rejects
        _reasoningChatClient.EnqueueAgentJsonResponse("CodeReviewer", new ReviewFeedback(
            ReviewerRole.CodeReviewer,
            IsApproved: true,
            Issues: []));

        _reasoningChatClient.EnqueueAgentJsonResponse("ArchitectGuardian", new ReviewFeedback(
            ReviewerRole.ArchitectGuardian,
            IsApproved: false,
            Issues:
            [
                new ReviewIssue(
                    Severity.Critical,
                    "src/Domain/User.cs",
                    "Domain cannot reference Infrastructure",
                    "Remove Infrastructure using directive")
            ]));

        // Iteration 2: Both approve
        _reasoningChatClient.EnqueueAgentJsonResponse("CodeReviewer", new ReviewFeedback(
            ReviewerRole.CodeReviewer,
            IsApproved: true,
            Issues: []));

        _reasoningChatClient.EnqueueAgentJsonResponse("ArchitectGuardian", new ReviewFeedback(
            ReviewerRole.ArchitectGuardian,
            IsApproved: true,
            Issues: []));

        // Act
        var states = await CollectStatesAsync(maxIterations: 3);

        // Assert
        var finalState = states.Last();
        Assert.Equal(WorkflowStage.AwaitingHumanApproval, finalState.CurrentStage);
        Assert.Equal(2, finalState.Iteration);

        // Verify CoderAgent received the ArchitectGuardian issue on Iteration 2
        var secondCoderPrompt = _codingChatClient.CapturedUserPrompts
            .Where(p => p.AgentRole == "Coder")
            .ElementAt(1)
            .Prompt;

        Assert.Contains("CODE & ARCHITECTURE REVIEW ISSUES TO RESOLVE", secondCoderPrompt);
        Assert.Contains("[ArchitectGuardian - Critical] src/Domain/User.cs", secondCoderPrompt);
        Assert.Contains("Domain cannot reference Infrastructure", secondCoderPrompt);
        Assert.Contains("Remove Infrastructure using directive", secondCoderPrompt);
    }
    [Fact]
    public async Task ExecuteTaskStreamAsync_WhenReviewRejectsThenBuildFails_ClearsStaleReviewFeedbackOnNextIteration() {
        SetupDefaultPlannerResponse();

        // Iteration 1: Build passes, Architect rejects
        _sandboxRunner.EnqueueResult(BuildTestResult.Success("OK", "OK"));
        _reasoningChatClient.EnqueueAgentJsonResponse("CodeReviewer", new ReviewFeedback(ReviewerRole.CodeReviewer, true, []));
        _reasoningChatClient.EnqueueAgentJsonResponse("ArchitectGuardian", new ReviewFeedback(
            ReviewerRole.ArchitectGuardian,
            false,
            [new ReviewIssue(Severity.Critical, "A.cs", "Old architectural issue", "Fix it")]));

        // Iteration 2: Build fails
        _sandboxRunner.EnqueueResult(BuildTestResult.Failure("Fail", "Fail", ["CS1002: ; expected"]));

        // Iteration 3: Build passes, both approve
        _sandboxRunner.EnqueueResult(BuildTestResult.Success("OK", "OK"));
        SetupDefaultReviewerResponses(codeApproved: true, archApproved: true);

        var states = await CollectStatesAsync(maxIterations: 4);

        Assert.Equal(WorkflowStage.AwaitingHumanApproval, states.Last().CurrentStage);

        var thirdCoderPrompt = _codingChatClient.CapturedUserPrompts
            .Where(p => p.AgentRole == "Coder")
            .ElementAt(2)
            .Prompt;

        Assert.Contains("CS1002: ; expected", thirdCoderPrompt);
        Assert.DoesNotContain("Old architectural issue", thirdCoderPrompt);
    }

    #endregion

    #region MaxIterations & Cancellation Tests

    [Fact]
    public async Task ExecuteTaskStreamAsync_WhenMaxIterationsReachedWithoutSuccess_TransitionsToFailedAndDoesNotCommit() {
        // Arrange
        SetupDefaultPlannerResponse();

        // Always fail verification
        _sandboxRunner.EnqueueResult(BuildTestResult.Failure("Error", "Fail", ["CS1002: ; expected"]));
        _sandboxRunner.EnqueueResult(BuildTestResult.Failure("Error", "Fail", ["CS1002: ; expected"]));

        // Act
        var states = await CollectStatesAsync(maxIterations: 2);

        // Assert
        var finalState = states.Last();
        Assert.Equal(WorkflowStage.Failed, finalState.CurrentStage);
        Assert.Equal(2, finalState.Iteration);
        Assert.Contains("Exceeded maximum iterations (2)", finalState.FailureReason);
        Assert.Empty(_gitService.CommitCalls);
    }

    [Fact]
    public async Task ExecuteTaskStreamAsync_WhenCancellationRequested_ThrowsOperationCanceledException() {
        // Arrange
        SetupDefaultPlannerResponse();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => {
            await foreach (var _ in _sut.ExecuteTaskStreamAsync(RepoPath, BranchName, Requirement, ct: cts.Token)) {
            }
        });
    }

    #endregion

    #region Helpers & Manual Fakes

    private async Task<List<CodingTaskState>> CollectStatesAsync(int maxIterations = 4, CancellationToken ct = default) {
        var states = new List<CodingTaskState>();
        await foreach (var state in _sut.ExecuteTaskStreamAsync(RepoPath, BranchName, Requirement, maxIterations, ct)) {
            states.Add(state);
        }
        return states;
    }

    private void SetupDefaultPlannerResponse() {
        var plan = new ImplementationPlan(
            Summary: "Implement validation",
            FileChanges: [new PlannedFileChange("src/User.cs", Domain.Models.FileChangeAction.Create, "Add User model")],
            AcceptanceCriteria: ["Name must not be empty"]);

        _reasoningChatClient.EnqueueAgentJsonResponse("Planner", plan);
    }

    private void SetupDefaultReviewerResponses(bool codeApproved, bool archApproved) {
        _reasoningChatClient.EnqueueAgentJsonResponse("CodeReviewer", new ReviewFeedback(
            ReviewerRole.CodeReviewer,
            IsApproved: codeApproved,
            Issues: []));

        _reasoningChatClient.EnqueueAgentJsonResponse("ArchitectGuardian", new ReviewFeedback(
            ReviewerRole.ArchitectGuardian,
            IsApproved: archApproved,
            Issues: []));
    }
    #endregion
}
