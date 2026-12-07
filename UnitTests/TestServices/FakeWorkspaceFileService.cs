using Application.Interfaces;
using System;
using System.Collections.Generic;
using System.Text;

namespace UnitTests.TestServices {
    internal sealed class FakeWorkspaceFileService : IWorkspaceFileService {
        public Dictionary<string, string> Files { get; } = new();
        public string TreeToReturn { get; set; } = string.Empty;
        public IReadOnlyList<string> SearchResultsToReturn { get; set; } = [];
        public Exception? ExceptionToThrow { get; set; }
        public string? LastRepositoryPath { get; private set; }
        public (string Path, string Search, string Replace)? LastSearchReplaceCall { get; private set; }

        public Task<string> GetRepositoryTreeAsync(string repositoryPath, CancellationToken ct = default) {
            LastRepositoryPath = repositoryPath;
            if (ExceptionToThrow is not null) throw ExceptionToThrow;
            return Task.FromResult(TreeToReturn);
        }

        public Task<string> ReadFileAsync(string repositoryPath, string relativePath, CancellationToken ct = default) {
            LastRepositoryPath = repositoryPath;
            if (ExceptionToThrow is not null) throw ExceptionToThrow;
            return Task.FromResult(Files.TryGetValue(relativePath, out var content) ? content : string.Empty);
        }

        public Task WriteFileAsync(string repositoryPath, string relativePath, string content, CancellationToken ct = default) {
            LastRepositoryPath = repositoryPath;
            if (ExceptionToThrow is not null) throw ExceptionToThrow;
            Files[relativePath] = content;
            return Task.CompletedTask;
        }

        public Task ApplySearchReplaceAsync(string repositoryPath, string relativePath, string searchBlock, string replaceBlock, CancellationToken ct = default) {
            LastRepositoryPath = repositoryPath;
            LastSearchReplaceCall = (relativePath, searchBlock, replaceBlock);
            if (ExceptionToThrow is not null) throw ExceptionToThrow;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>> SearchInFilesAsync(string repositoryPath, string query, CancellationToken ct = default) {
            LastRepositoryPath = repositoryPath;
            if (ExceptionToThrow is not null) throw ExceptionToThrow;
            return Task.FromResult(SearchResultsToReturn);
        }
    }
}
