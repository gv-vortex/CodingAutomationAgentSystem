using Application.Interfaces;
using Application.Workflows;
using Domain.Enums;
using Domain.Models;
using Microsoft.AspNetCore.Mvc;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;

namespace OrchestratorApi.Endpoints {

    /// <summary>
    /// Base Endpoints: Initiates a Multi-Agent Workflow and streams states via SSE (.NET 9 TypedResults.ServerSentEvents) and Human-in-the-Loop.
    /// </summary>
    public static class TaskEndpoints {
        public static IEndpointRouteBuilder MapTaskEndpoints(this IEndpointRouteBuilder app) {
            var group = app.MapGroup("/api/tasks")
                .WithTags("Coding Tasks");

            group.MapPost("/stream", StreamCodingTask)
                .WithName("StreamCodingTask");

            group.MapPost("/approve", ApproveCodingTaskAsync)
                .WithName("ApproveCodingTask");

            return app;
        }

        public static IResult StreamCodingTask(
            [FromBody] StartCodingTaskRequest request,
            [FromServices] CodingAutomationOrchestrator orchestrator,
            CancellationToken ct) {
            if (string.IsNullOrWhiteSpace(request.RepositoryPath) || !Directory.Exists(request.RepositoryPath)) {
                return Results.BadRequest(new ApiErrorResponse($"Repository directory does not exist: '{request.RepositoryPath}'"));
            }

            if (string.IsNullOrWhiteSpace(request.Requirement)) {
                return Results.BadRequest(new ApiErrorResponse("Requirement cannot be empty."));
            }

            var maxIterations = request.MaxIterations ?? 4;
            if (maxIterations is < 1 or > 20) {
                return Results.BadRequest(new ApiErrorResponse("MaxIterations must be between 1 and 20."));
            }

            var branchName = string.IsNullOrWhiteSpace(request.BranchName)
                ? $"ai/task-{DateTime.UtcNow:yyyyMMdd-HHmmss}"
                : request.BranchName;

            return TypedResults.ServerSentEvents(
                StreamWorkflowEventsAsync(
                    orchestrator,
                    request.RepositoryPath,
                    branchName,
                    request.Requirement,
                    maxIterations,
                    ct));
        }

        public static async Task<IResult> ApproveCodingTaskAsync(
            [FromBody] ApproveTaskRequest request,
            [FromServices] IGitRepositoryService gitService,
            CancellationToken ct) {
            if (string.IsNullOrWhiteSpace(request.RepositoryPath) || !Directory.Exists(request.RepositoryPath)) {
                return Results.BadRequest(new ApiErrorResponse("Invalid repository path."));
            }

            await gitService.CommitChangesAsync(
                request.RepositoryPath,
                request.FinalCommitMessage ?? "chore(ai): human approved changes",
                ct);

            return Results.Ok(new ApproveTaskResponse("Changes approved and finalized on feature branch."));
        }

        public static async IAsyncEnumerable<SseItem<CodingTaskProgressDto>> StreamWorkflowEventsAsync(
            CodingAutomationOrchestrator orchestrator,
            string repositoryPath,
            string branchName,
            string requirement,
            int maxIterations,
            [EnumeratorCancellation] CancellationToken ct) {
            await foreach (var state in orchestrator.ExecuteTaskStreamAsync(repositoryPath, branchName, requirement, maxIterations, ct)) {
                var dto = new CodingTaskProgressDto(
                    TaskId: state.TaskId,
                    Stage: state.CurrentStage,
                    Iteration: state.Iteration,
                    MaxIterations: state.MaxIterations,
                    BranchName: state.BranchName,
                    PlanSummary: state.Plan?.Summary,
                    BuildSucceeded: state.LastVerificationResult?.IsSuccess,
                    VerificationErrors: state.LastVerificationResult?.Errors,
                    Reviews: state.Reviews,
                    GitDiff: state.CurrentStage == WorkflowStage.AwaitingHumanApproval ? state.CurrentGitDiff : null,
                    FailureReason: state.FailureReason);

                yield return new SseItem<CodingTaskProgressDto>(dto, eventType: state.CurrentStage.ToString());
            }
        }

        public sealed record StartCodingTaskRequest(
            string RepositoryPath,
            string Requirement,
            string? BranchName = null,
            int? MaxIterations = 4);

        public sealed record ApproveTaskRequest(
            string RepositoryPath,
            string? FinalCommitMessage = null);

        public sealed record CodingTaskProgressDto(
            Guid TaskId,
            WorkflowStage Stage,
            int Iteration,
            int MaxIterations,
            string BranchName,
            string? PlanSummary,
            bool? BuildSucceeded,
            IReadOnlyList<string>? VerificationErrors,
            IReadOnlyList<ReviewFeedback> Reviews,
            string? GitDiff,
            string? FailureReason);

        public sealed record ApiErrorResponse(string Error);
        public sealed record ApproveTaskResponse(string Message);
    }
}
