using Application.Interfaces;
using Microsoft.Extensions.AI;
using System.ComponentModel;

namespace Application.Tools {
    public sealed class CodingAgentToolSet {
        private const int MaxOutputCharacters = 16_000;

        private readonly string _repositoryPath;
        private readonly IWorkspaceFileService _fileService;
        private readonly ISandboxRunner _sandboxRunner;

        public CodingAgentToolSet(string repositoryPath, IWorkspaceFileService fileService, ISandboxRunner sandboxRunner) {
            ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
            ArgumentNullException.ThrowIfNull(fileService);
            ArgumentNullException.ThrowIfNull(sandboxRunner);

            _repositoryPath = repositoryPath;
            _fileService = fileService;
            _sandboxRunner = sandboxRunner;
        }
        /// <summary>
        /// Returns read-only tools suitable for the Planner and the Reviewer agents.
        /// </summary>
        public IList<AITool> GetReadOnlyTools() =>
        [
            AIFunctionFactory.Create(GetRepositoryStructureAsync),
            AIFunctionFactory.Create(ReadFileContentAsync),
            AIFunctionFactory.Create(SearchCodebaseAsync)
        ];

        /// <summary>
        /// Returns the full set of tools for writing and testing (for the TestWriter and Coder agents).
        /// </summary>
        public IList<AITool> GetDeveloperTools() =>
        [
            ..GetReadOnlyTools(),
            AIFunctionFactory.Create(CreateOrOverwriteFileAsync),
            AIFunctionFactory.Create(EditFileBlockAsync),
            AIFunctionFactory.Create(RunBuildAndTestsAsync)
        ];

        [Description("Returns the directory and file tree of the C# solution/repository.")]
        private async Task<string> GetRepositoryStructureAsync(CancellationToken ct) {
            try {
                var tree = await _fileService.GetRepositoryTreeAsync(_repositoryPath, ct);
                return TruncateIfNeeded(tree);
            }
            catch (OperationCanceledException) {
                throw;
            }
            catch (Exception ex) {
                return $"ERROR getting repository structure: {ex.Message}";
            }
        }

        [Description("Reads the full content of a file using its relative path from the repository root.")]
        private async Task<string> ReadFileContentAsync([Description("Relative path to the file, e.g., 'src/MyApp/Services/OrderService.cs'")] string relativePath, CancellationToken ct) {
            try {
                var content = await _fileService.ReadFileAsync(_repositoryPath, relativePath, ct);
                return TruncateIfNeeded(content);
            }
            catch (OperationCanceledException) {
                throw;
            }
            catch (Exception ex) {
                return $"ERROR reading '{relativePath}': {ex.Message}";
            }
        }

        [Description("Searches for a text or symbol across all .cs and .csproj files in the repository.")]
        private async Task<string> SearchCodebaseAsync(
            [Description("Text, class name, or method name to search for")] string query,
            CancellationToken ct) {
            try {
                var matches = await _fileService.SearchInFilesAsync(_repositoryPath, query, ct);
                if (matches.Count == 0)
                    return $"No matches found for '{query}'.";

                return TruncateIfNeeded(string.Join(Environment.NewLine, matches));
            }
            catch (OperationCanceledException) {
                throw;
            }
            catch (Exception ex) {
                return $"ERROR searching codebase for '{query}': {ex.Message}";
            }
        }

        [Description("Creates a new file or completely overwrites an existing file with the provided C# code.")]
        private async Task<string> CreateOrOverwriteFileAsync(
            [Description("Relative path from repository root")] string relativePath,
            [Description("Complete file content")] string content,
            CancellationToken ct) {
            try {
                await _fileService.WriteFileAsync(_repositoryPath, relativePath, content, ct);
                return $"SUCCESS: File '{relativePath}' written successfully.";
            }
            catch (OperationCanceledException) {
                throw;
            }
            catch (Exception ex) {
                return $"ERROR writing '{relativePath}': {ex.Message}";
            }
        }

        [Description("Replaces an exact existing block of code in a file with a new block of code. Always read the file first to ensure exact whitespace and line matching.")]
        private async Task<string> EditFileBlockAsync(
            [Description("Relative path from repository root")] string relativePath,
            [Description("Exact existing lines of code to find and replace")] string searchBlock,
            [Description("New lines of code to insert in place of searchBlock")] string replaceBlock,
            CancellationToken ct) {
            try {
                await _fileService.ApplySearchReplaceAsync(_repositoryPath, relativePath, searchBlock, replaceBlock, ct);
                return $"SUCCESS: Applied edit to '{relativePath}'.";
            }
            catch (OperationCanceledException) {
                throw;
            }
            catch (Exception ex) {
                return $"ERROR editing '{relativePath}': {ex.Message}. Read the file again to verify exact lines.";
            }
        }

        [Description("Runs 'dotnet build' and 'dotnet test' inside an isolated Docker sandbox and returns compiler errors or test failures.")]
        private async Task<string> RunBuildAndTestsAsync(CancellationToken ct) {
            try {
                var result = await _sandboxRunner.RunBuildAndTestsAsync(_repositoryPath, ct);
                var rawOutput = result.IsSuccess
                    ? $"BUILD AND TESTS SUCCEEDED.\n{result.TestOutput}"
                    : $"BUILD OR TESTS FAILED.\nErrors:\n{string.Join("\n", result.Errors)}\n\nBuild Output:\n{result.BuildOutput}\n\nTest Output:\n{result.TestOutput}";

                return TruncateIfNeeded(rawOutput);
            }
            catch (OperationCanceledException) {
                throw;
            }
            catch (Exception ex) {
                return $"ERROR executing build and tests in sandbox: {ex.Message}";
            }
        }

        private static string TruncateIfNeeded(string output) {
            if (output.Length <= MaxOutputCharacters)
                return output;

            var omittedChars = output.Length - MaxOutputCharacters;
            return $"{output[..MaxOutputCharacters]}\n\n... [TRUNCATED: {omittedChars} characters omitted to fit context window] ...";
        }
    }
}
