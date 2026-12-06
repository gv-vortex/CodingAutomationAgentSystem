using System;
using System.Collections.Generic;
using System.Text;

namespace Domain.Models {
    /// <summary>
    /// Parallel review results (Code Reviewer + Architect Agent)
    /// </summary>
    public sealed record ReviewFeedback(
        ReviewerRole ReviewerRole, // "CodeReviewer" или "ArchitectGuardian"
        bool IsApproved,
        IReadOnlyList<ReviewIssue> Issues);

    public sealed record ReviewIssue(
        Severity Severity, // "Critical", "Warning", "Suggestion"
        string FilePath,
        string Description,
        string SuggestedFix);

    public enum ReviewerRole {
        CodeReviewer,
        ArchitectGuardian
    }

    public enum Severity {
        Critical,
        Warning,
        Suggestion
    }
}
