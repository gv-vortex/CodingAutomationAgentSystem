using Application.Interfaces;
using System;
using System.Collections.Generic;
using System.Text;

namespace UnitTests.TestServices {
    internal sealed class FakeGitRepositoryService1 : IGitRepositoryService {
        public List<(string RepoPath, string Message)> CommitCalls { get; } = [];
        public string DiffToReturn { get; set; } = string.Empty;
        public Task EnsureFeatureBranchAsync(string repositoryPath, string branchName, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> GetCurrentDiffAsync(string repositoryPath, CancellationToken ct = default) => Task.FromResult(DiffToReturn);
        public Task CommitChangesAsync(string repositoryPath, string commitMessage, CancellationToken ct = default) {
            CommitCalls.Add((repositoryPath, commitMessage));
            return Task.CompletedTask;
        }
    }
    internal sealed class FakeGitRepositoryService2 : IGitRepositoryService {
        public List<(string RepoPath, string BranchName)> EnsureBranchCalls { get; } = [];
        public List<(string RepoPath, string Message)> CommitCalls { get; } = [];
        public string DiffToReturn { get; set; } = "diff --git a/Demo.cs b/Demo.cs\n+public class Demo {}";
        public Exception? ExceptionToThrow { get; set; }

        public Task EnsureFeatureBranchAsync(string repositoryPath, string branchName, CancellationToken ct = default) {
            EnsureBranchCalls.Add((repositoryPath, branchName));
            return Task.CompletedTask;
        }
        public Task<string> GetCurrentDiffAsync(string repositoryPath, CancellationToken ct = default) => Task.FromResult(DiffToReturn);
        public Task CommitChangesAsync(string repositoryPath, string commitMessage, CancellationToken ct = default) {
            CommitCalls.Add((repositoryPath, commitMessage));
            return Task.CompletedTask;
        }
        public Task<string> GetDiffAsync(string repositoryPath, CancellationToken ct = default) =>
        Task.FromResult(DiffToReturn);
    }

    internal sealed class FakeGitRepositoryService : IGitRepositoryService {
        public List<(string RepoPath, string BranchName)> EnsureBranchCalls { get; } = [];
        public List<(string RepoPath, string Message)> CommitCalls { get; } = [];
        public string DiffToReturn { get; set; } = "diff --git a/Demo.cs b/Demo.cs\n+public class Demo {}";
        public Exception? ExceptionToThrow { get; set; }

        public Task EnsureFeatureBranchAsync(string repositoryPath, string branchName, CancellationToken ct = default) {
            ct.ThrowIfCancellationRequested();
            if (ExceptionToThrow is not null) throw ExceptionToThrow;

            EnsureBranchCalls.Add((repositoryPath, branchName));
            return Task.CompletedTask;
        }

        public Task<string> GetCurrentDiffAsync(string repositoryPath, CancellationToken ct = default) {
            ct.ThrowIfCancellationRequested();
            if (ExceptionToThrow is not null) throw ExceptionToThrow;

            return Task.FromResult(DiffToReturn);
        }

        public Task CommitChangesAsync(string repositoryPath, string commitMessage, CancellationToken ct = default) {
            ct.ThrowIfCancellationRequested();
            if (ExceptionToThrow is not null) throw ExceptionToThrow;

            CommitCalls.Add((repositoryPath, commitMessage));
            return Task.CompletedTask;
        }
    }
}
