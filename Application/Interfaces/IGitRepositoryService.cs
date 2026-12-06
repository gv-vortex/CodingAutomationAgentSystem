namespace Application.Interfaces {
    /// <summary>
    /// Used to manage branches, diffs and commits.
    /// </summary>
    public interface IGitRepositoryService {
        Task EnsureFeatureBranchAsync(string repositoryPath, string branchName, CancellationToken ct = default);
        Task<string> GetCurrentDiffAsync(string repositoryPath, CancellationToken ct = default);
        Task CommitChangesAsync(string repositoryPath, string commitMessage, CancellationToken ct = default);
    }
}
