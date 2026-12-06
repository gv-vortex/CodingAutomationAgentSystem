
namespace Application.Interfaces {
    /// <summary>
    /// Should provide safe access to files only to the target storage directory (to protect against Path Traversal).
    /// </summary>
    public interface IWorkspaceFileService {
        Task<string> GetRepositoryTreeAsync(string repositoryPath, CancellationToken ct = default);
        Task<string> ReadFileAsync(string repositoryPath, string relativePath, CancellationToken ct = default);
        Task WriteFileAsync(string repositoryPath, string relativePath, string content, CancellationToken ct = default);
        Task ApplySearchReplaceAsync(string repositoryPath, string relativePath, string searchBlock, string replaceBlock, CancellationToken ct = default);
        Task<IReadOnlyList<string>> SearchInFilesAsync(string repositoryPath, string query, CancellationToken ct = default);
    }
}
