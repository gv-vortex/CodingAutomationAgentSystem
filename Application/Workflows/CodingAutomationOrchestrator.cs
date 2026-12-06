using Application.Agents;
using Application.Interfaces;
using Application.Tools;
using Domain.Enums;
using Domain.Models;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Application.Workflows {
    public sealed class CodingAutomationOrchestrator(CodingAgentFactory agentFactory, 
                                                IWorkspaceFileService fileService, 
                                                ISandboxRunner sandboxRunner, 
                                                IGitRepositoryService gitService) {
        public async IAsyncEnumerable<CodingTaskState> ExecuteTaskStreamAsync(string repositoryPath,
                                                                        string branchName,
                                                                        string requirement,
                                                                        int maxIterations = 4,
                                                                        [EnumeratorCancellation] CancellationToken ct = default) {

            ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(branchName);
            ArgumentException.ThrowIfNullOrWhiteSpace(requirement);
            ArgumentOutOfRangeException.ThrowIfLessThan(maxIterations, 1);

            // *** Initial state *** 
            var state = new CodingTaskState {
                RepositoryPath = repositoryPath,
                BranchName = branchName,
                Requirement = requirement,
                MaxIterations = maxIterations,
                CurrentStage = WorkflowStage.Initialized
            };

            yield return state;

            // Prepare isolated Git branch
            await gitService.EnsureFeatureBranchAsync(repositoryPath, branchName, ct);
            // Create coding agent toolset
            var toolSet = new CodingAgentToolSet(repositoryPath, fileService, sandboxRunner);

            // ***  Phase 1 *** Planning (Structured Output -> ImplementationPlan)
            state = state with { CurrentStage = WorkflowStage.Planning };
            yield return state;

            var planner = agentFactory.CreatePlannerAgent(toolSet);
            var planPrompt = $"""
            Analyze the repository and create a detailed implementation plan for the following requirement:
            
            REQUIREMENT:
            {requirement}
            """;

            var planResponse = await planner.RunAsync<ImplementationPlan>(planPrompt, cancellationToken: ct);
            var plan = planResponse.Result ?? throw new InvalidOperationException("PlannerAgent failed to produce a valid ImplementationPlan.");
            state = state with { Plan = plan };
            yield return state;

            // ***  Phase 2 *** TDD Test Generation (Red Phase)
            state = state with { CurrentStage = WorkflowStage.TestGeneration };
            yield return state;

            var testWriter = agentFactory.CreateTestWriterAgent(toolSet);
            var testPrompt = $"""
            Write xUnit tests based on this requirement and approved implementation plan.
            
            REQUIREMENT:
            {requirement}
            
            IMPLEMENTATION PLAN:
            {JsonSerializer.Serialize(state.Plan)}
            """;

            var testResponse = await testWriter.RunAsync(testPrompt, cancellationToken: ct);

            // ***  Phase 3-5 *** Iterative Coding -> Docker Verification -> Parallel Review Loop
            var coder = agentFactory.CreateCoderAgent(toolSet);
            var codeReviewer = agentFactory.CreateCodeReviewerAgent(toolSet);
            var architectGuardian = agentFactory.CreateArchitectGuardianAgent(toolSet);

            while (!state.HasExceededMaxIterations) {
                ct.ThrowIfCancellationRequested();

                // ***  Phase 3 *** Coding / Fixing
                state = state with {
                    Iteration = state.Iteration + 1,
                    CurrentStage = WorkflowStage.Coding
                };
                yield return state;

                // Generate prompt including the errors and reviews from the previous itteration
                var coderPrompt = BuildCoderPrompt(state);
                // Clear the out of date results in Reviews
                state = state with {
                    Reviews = [],
                    LastVerificationResult = null
                };

                await coder.RunAsync(coderPrompt, cancellationToken: ct);

                // ***  Phase 4 *** Deterministic Verification in Docker Sandbox (internet isolation)
                state = state with { CurrentStage = WorkflowStage.Verification };
                yield return state;

                var buildTestResult = await sandboxRunner.RunBuildAndTestsAsync(repositoryPath, ct);
                state = state with { LastVerificationResult = buildTestResult };
                yield return state;

                if (!buildTestResult.IsSuccess) {
                    // IN case the tests or the build have failed -> return to the beginning of the cycle, to CoderAgent.
                    continue;
                }
                
                // ***  Phase 5 *** Parallel Multi-Perspective Review (Fan-Out / Fan-In)
                state = state with { CurrentStage = WorkflowStage.Reviewing };
                yield return state;

                var diff = await gitService.GetCurrentDiffAsync(repositoryPath, ct);
                if (string.IsNullOrWhiteSpace(diff)) {
                    // If CoderAgent hasn't made any changes to the files, there's no point in calling the reviewer agents!
                    state = state with {
                        Reviews =
                        [
                            new ReviewFeedback(ReviewerRole.CodeReviewer, false,
                            [
                                new ReviewIssue(Severity.Critical, "Repository", "No files were created or modified on disk.", "Use         CreateOrOverwriteFile   or    EditFileBlock tools to write the required code and tests to disk.")
                            ])
                        ]
                    };
                    yield return state;
                    continue;
                }
                state = state with { CurrentGitDiff = diff };

                var reviewPrompt = $"""
                REQUIREMENT:
                {requirement}

                IMPLEMENTATION PLAN:
                {JsonSerializer.Serialize(state.Plan)}

                GIT DIFF TO REVIEW:
                ```diff
                {diff}
                ```
                """;

                var codeReviewTask = codeReviewer.RunAsync<ReviewFeedback>(reviewPrompt, cancellationToken: ct);
                var architectReviewTask = architectGuardian.RunAsync<ReviewFeedback>(reviewPrompt, cancellationToken: ct);

                await Task.WhenAll(codeReviewTask, architectReviewTask);

                var codeFeedback = codeReviewTask.Result.Result
                    ?? throw new InvalidOperationException("CodeReviewerAgent failed to produce valid ReviewFeedback.");
                var architectFeedback = architectReviewTask.Result.Result
                    ?? throw new InvalidOperationException("ArchitectGuardianAgent failed to produce valid ReviewFeedback.");

                var reviews = new[] {
                    codeFeedback with { ReviewerRole = ReviewerRole.CodeReviewer },
                    architectFeedback with { ReviewerRole = ReviewerRole.ArchitectGuardian }
                };

                state = state with { Reviews = reviews };
                yield return state;

                // Is approved by both reviewers!
                if (state.AreAllReviewsApproved) {
                    await gitService.CommitChangesAsync(repositoryPath, $"feat(ai): {state.Plan?.Summary ?? "automated implementation"}", ct);

                    state = state with { CurrentStage = WorkflowStage.AwaitingHumanApproval };
                    yield return state;
                    yield break;
                }
            }

            // In case we reach MaxIterations without success
            state = state with {
                CurrentStage = WorkflowStage.Failed,
                FailureReason = $"Exceeded maximum iterations ({maxIterations}) without passing all tests and reviews."
            };
            yield return state;
        }

        private static string BuildCoderPrompt(CodingTaskState state) {
            if (state.Iteration == 1) {
                return $"""
                Implement the solution according to the plan so that all existing and newly created tests pass.

                REQUIREMENT:
                {state.Requirement}

                IMPLEMENTATION PLAN:
                {JsonSerializer.Serialize(state.Plan)}
                """;
            }

            // In subsequent iterations, we provide the specific errors from Docker or the feedback from the review.
            var feedbackSections = new List<string>();

            if (state.LastVerificationResult is { IsSuccess: false } ver) {
                feedbackSections.Add($"""
                BUILD / TEST FAILURES FROM SANDBOX:
                Errors:
                {string.Join("\n", ver.Errors)}
                            
                Build Output:
                {ver.BuildOutput}

                Test Output:
                {ver.TestOutput}
                """);
            }

            var rejectedIssues = state.Reviews
                .Where(r => !r.IsApproved)
                .SelectMany(r => r.Issues.Select(i => $"[{r.ReviewerRole} - {i.Severity}] {i.FilePath}: {i.Description} -> Fix: {i.SuggestedFix}"))
                .ToList();

            if (rejectedIssues.Count > 0) {
                feedbackSections.Add($"""
                CODE & ARCHITECTURE REVIEW ISSUES TO RESOLVE:
                {string.Join("\n", rejectedIssues)}
                """);
            }

            return $"""
            Fix all issues reported below from iteration {state.Iteration - 1}.
            Do NOT break existing passing tests.

            {string.Join("\n\n", feedbackSections)}
            """;
        }
    }
}
