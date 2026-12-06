using Infrastructure.Git;
using LibGit2Sharp;

namespace UnitTests.Infrastructure;

//***!!! Run the test in isolation only as there is delete involved !!!***

//public sealed class LibGit2RepositoryServiceTests : IDisposable {
//    private readonly string _tempRepoPath;
//    private readonly LibGit2RepositoryService _sut;

//    public LibGit2RepositoryServiceTests() {
//        _tempRepoPath = Path.Combine(Path.GetTempPath(), $"CodeAutoGitTest_{Guid.NewGuid():N}");
//        Directory.CreateDirectory(_tempRepoPath);
//        Repository.Init(_tempRepoPath);

//        // Create an initial commit so HEAD points to a valid branch (e.g., master/main)
//        CreateInitialCommit();

//        _sut = new LibGit2RepositoryService();
//    }

//    public void Dispose() {
//        DeleteDirectoryForcefully(_tempRepoPath);
//        /*
//         * Note on Windows file cleanup: LibGit2Sharp marks pack/index files inside .git/objects as ReadOnly. If you call Directory.Delete(_tempRepoPath, true) directly on Windows, it will throw UnauthorizedAccessException unless you reset file attributes to FileAttributes.Normal first. The helper DeleteDirectoryForcefully in Dispose() below handles this cleanly so tests never fail during cleanup.
//         */
//    }

//    #region EnsureFeatureBranchAsync Tests

//    [Fact]
//    public async Task EnsureFeatureBranchAsync_WhenBranchDoesNotExist_CreatesAndChecksOutNewBranch() {
//        const string featureBranch = "ai/task-123";

//        await _sut.EnsureFeatureBranchAsync(_tempRepoPath, featureBranch);

//        using var repo = new Repository(_tempRepoPath);
//        Assert.Equal(featureBranch, repo.Head.FriendlyName);
//        Assert.NotNull(repo.Branches[featureBranch]);
//    }

//    [Fact]
//    public async Task EnsureFeatureBranchAsync_WhenBranchAlreadyExists_ChecksOutExistingBranchWithoutError() {
//        const string featureBranch = "ai/existing-branch";

//        // Create branch beforehand and switch back to original branch
//        string initialBranchName;
//        using (var repo = new Repository(_tempRepoPath)) {
//            initialBranchName = repo.Head.FriendlyName;
//            repo.CreateBranch(featureBranch);
//        }

//        await _sut.EnsureFeatureBranchAsync(_tempRepoPath, featureBranch);

//        using (var repo = new Repository(_tempRepoPath)) {
//            Assert.NotEqual(initialBranchName, repo.Head.FriendlyName);
//            Assert.Equal(featureBranch, repo.Head.FriendlyName);
//        }
//    }

//    #endregion

//    #region GetCurrentDiffAsync Tests

//    [Fact]
//    public async Task GetCurrentDiffAsync_IncludesBothModifiedAndNewUntrackedFiles() {
//        // Modify existing tracked file
//        var readmePath = Path.Combine(_tempRepoPath, "README.md");
//        await File.WriteAllTextAsync(readmePath, "# Updated Title\nNew line");

//        // Add brand new untracked file
//        var newFilePath = Path.Combine(_tempRepoPath, "Calculator.cs");
//        await File.WriteAllTextAsync(newFilePath, "public class Calculator { }");

//        var diff = await _sut.GetCurrentDiffAsync(_tempRepoPath);

//        Assert.Contains("README.md", diff);
//        Assert.Contains("+# Updated Title", diff);
//        Assert.Contains("Calculator.cs", diff);
//        Assert.Contains("+public class Calculator { }", diff);
//    }

//    [Fact]
//    public async Task GetCurrentDiffAsync_WhenNoChangesExist_ReturnsEmptyString() {
//        var diff = await _sut.GetCurrentDiffAsync(_tempRepoPath);

//        Assert.Equal(string.Empty, diff);
//    }

//    [Fact]
//    public async Task GetCurrentDiffAsync_WhenRepositoryHasNoInitialCommit_HandlesNullHeadTipGracefully() {
//        var emptyRepoPath = Path.Combine(Path.GetTempPath(), $"CodeAutoEmptyGit_{Guid.NewGuid():N}");
//        Directory.CreateDirectory(emptyRepoPath);

//        try {
//            Repository.Init(emptyRepoPath);
//            await File.WriteAllTextAsync(Path.Combine(emptyRepoPath, "FirstFile.cs"), "public class First {}");

//            var diff = await _sut.GetCurrentDiffAsync(emptyRepoPath);

//            Assert.Contains("FirstFile.cs", diff);
//            Assert.Contains("+public class First {}", diff);
//        }
//        finally {
//            DeleteDirectoryForcefully(emptyRepoPath);
//        }
//    }

//    #endregion

//    #region CommitChangesAsync Tests

//    [Fact]
//    public async Task CommitChangesAsync_WhenWorkingDirectoryIsDirty_StagesAndCreatesCommitOnFeatureBranch() {
//        const string featureBranch = "ai/feature-commit";
//        const string commitMessage = "feat(ai): add user service";

//        await _sut.EnsureFeatureBranchAsync(_tempRepoPath, featureBranch);
//        await File.WriteAllTextAsync(Path.Combine(_tempRepoPath, "UserService.cs"), "public class UserService {}");

//        await _sut.CommitChangesAsync(_tempRepoPath, commitMessage);

//        using var repo = new Repository(_tempRepoPath);
//        Assert.False(repo.RetrieveStatus().IsDirty);
//        Assert.Equal(commitMessage, repo.Head.Tip.Message.Trim());
//        Assert.Equal("CodeAutomation Agent", repo.Head.Tip.Author.Name);
//        Assert.Equal(featureBranch, repo.Head.FriendlyName);
//    }

//    [Fact]
//    public async Task CommitChangesAsync_WhenWorkingDirectoryIsClean_DoesNotCreateEmptyCommit() {
//        int commitCountBefore;
//        using (var repo = new Repository(_tempRepoPath)) {
//            commitCountBefore = repo.Commits.Count();
//        }

//        await _sut.CommitChangesAsync(_tempRepoPath, "chore(ai): nothing changed");

//        using (var repo = new Repository(_tempRepoPath)) {
//            Assert.Equal(commitCountBefore, repo.Commits.Count());
//        }
//    }

//    [Fact]
//    public async Task Operations_WhenCancellationRequested_ThrowOperationCanceledException() {
//        using var cts = new CancellationTokenSource();
//        cts.Cancel();

//        await Assert.ThrowsAsync<OperationCanceledException>(() =>
//            _sut.EnsureFeatureBranchAsync(_tempRepoPath, "ai/canceled", cts.Token));

//        await Assert.ThrowsAsync<OperationCanceledException>(() =>
//            _sut.GetCurrentDiffAsync(_tempRepoPath, cts.Token));

//        await Assert.ThrowsAsync<OperationCanceledException>(() =>
//            _sut.CommitChangesAsync(_tempRepoPath, "msg", cts.Token));
//    }

//    #endregion

//    #region Helpers

//    private void CreateInitialCommit() {
//        var readmePath = Path.Combine(_tempRepoPath, "README.md");
//        File.WriteAllText(readmePath, "# Initial Repo");

//        using var repo = new Repository(_tempRepoPath);
//        Commands.Stage(repo, "*");
//        var author = new Signature("Test Setup", "setup@local", DateTimeOffset.UtcNow);
//        repo.Commit("Initial commit", author, author);
//    }

//    private static void DeleteDirectoryForcefully(string directoryPath) {
//        if (!Directory.Exists(directoryPath))
//            return;

//        // LibGit2Sharp marks pack/index files inside .git as ReadOnly, which blocks Directory.Delete on Windows
//        foreach (var file in Directory.EnumerateFiles(directoryPath, "*", SearchOption.AllDirectories)) {
//            File.SetAttributes(file, FileAttributes.Normal);
//        }

//        Directory.Delete(directoryPath, recursive: true);
//    }

//    #endregion
//}

