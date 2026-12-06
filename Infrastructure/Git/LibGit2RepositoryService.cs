using Application.Interfaces;
using LibGit2Sharp;

namespace Infrastructure.Git;

/// <summary>
/// Manages local Git branch so that agents work in isolation, ensuring changes are clean and ready for review by a Reviewer Agent.
/// </summary>
public sealed class LibGit2RepositoryService : IGitRepositoryService {
    private const int MaxDiffCharacters = 20_000;

    public Task EnsureFeatureBranchAsync(string repositoryPath, string branchName, CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);
        ct.ThrowIfCancellationRequested();

        using var repo = new Repository(repositoryPath);

        var branch = repo.Branches[branchName] ?? repo.CreateBranch(branchName);
        Commands.Checkout(repo, branch);

        return Task.CompletedTask;
    }

    public Task<string> GetCurrentDiffAsync(string repositoryPath, CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
        ct.ThrowIfCancellationRequested();

        using var repo = new Repository(repositoryPath);

        // Stage all changes (including new untracked files) so they appear in the index diff
        Commands.Stage(repo, "*");
        var patch = repo.Diff.Compare<Patch>(repo.Head.Tip?.Tree, DiffTargets.Index);

        var content = patch.Content;
        if (content.Length > MaxDiffCharacters) {
            var omitted = content.Length - MaxDiffCharacters;
            content = $"{content[..MaxDiffCharacters]}\n\n... [DIFF TRUNCATED: {omitted} characters omitted] ...";
        }

        return Task.FromResult(content);
    }

    public Task CommitChangesAsync(string repositoryPath, string commitMessage, CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(commitMessage);
        ct.ThrowIfCancellationRequested();

        using var repo = new Repository(repositoryPath);

        Commands.Stage(repo, "*");
        var status = repo.RetrieveStatus();
        if (!status.IsDirty)
            return Task.CompletedTask;

        var author = new Signature("CodeAutomation Agent", "dummy_agent@codeautomation.local", DateTimeOffset.Now);
        repo.Commit(commitMessage, author, author);

        return Task.CompletedTask;
    }
}
