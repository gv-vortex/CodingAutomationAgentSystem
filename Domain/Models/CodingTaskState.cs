using Domain.Enums;
using System;
using System.Collections.Generic;
using System.Text;

namespace Domain.Models {
    /// <summary>
    /// State Object to transfer information between WorkflowBuilder nodes
    /// </summary>
    public sealed record CodingTaskState {
        public Guid TaskId { get; init; } = Guid.NewGuid();
        public required string RepositoryPath { get; init; }
        public required string BranchName { get; init; }
        public required string Requirement { get; init; }

        public WorkflowStage CurrentStage { get; init; } = WorkflowStage.Initialized;
        public int Iteration { get; init; } = 0;
        public int MaxIterations { get; init; } = 4;

        public ImplementationPlan? Plan { get; init; }
        public BuildTestResult? LastVerificationResult { get; init; }
        public IReadOnlyList<ReviewFeedback> Reviews { get; init; } = [];
        public string? CurrentGitDiff { get; init; }
        public string? FailureReason { get; init; }

        public bool HasExceededMaxIterations => Iteration >= MaxIterations;
        public bool AreAllReviewsApproved => Reviews.Count > 0 && Reviews.All(r => r.IsApproved);
    }
}
