using Application.Interfaces;
using Application.Tools;
using Domain.Models;
using Microsoft.Extensions.AI;

namespace UnitTests.Application {
    /* 
     * Note that because the tool methods in CodingAgentToolSet are private, we invoke them through the returned AIFunction instances (await function.InvokeAsync(...)), which tests both the tool logic and the AIFunctionFactory schema/binding!
     */
    public sealed class CodingAgentToolSetTests {
        private const string RepoPath = "/test/repo";
        private readonly FakeWorkspaceFileService _fakeFileService;
        private readonly FakeSandboxRunner _fakeSandboxRunner;
        private readonly CodingAgentToolSet _sut;

        public CodingAgentToolSetTests() {
            _fakeFileService = new FakeWorkspaceFileService();
            _fakeSandboxRunner = new FakeSandboxRunner();
            _sut = new CodingAgentToolSet(RepoPath, _fakeFileService, _fakeSandboxRunner);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void Constructor_WhenRepositoryPathIsNullOrWhitespace_ThrowsArgumentException(string? invalidPath) {
            Assert.ThrowsAny<ArgumentException>(() =>
                new CodingAgentToolSet(invalidPath!, _fakeFileService, _fakeSandboxRunner));
        }


        #region Tool Exposure / Least Privilege Tests

        [Fact]
        public void GetReadOnlyTools_ReturnsOnlyReadOnlyFunctions() {
            var tools = _sut.GetReadOnlyTools();
            var toolNames = tools.Select(t => t.Name).ToList();

            Assert.Equal(3, toolNames.Count);
            Assert.Contains("GetRepositoryStructure", toolNames);
            Assert.Contains("ReadFileContent", toolNames);
            Assert.Contains("SearchCodebase", toolNames);

            // Ensure mutating/execution tools are strictly excluded
            Assert.DoesNotContain("CreateOrOverwriteFile", toolNames);
            Assert.DoesNotContain("EditFileBlock", toolNames);
            Assert.DoesNotContain("RunBuildAndTests", toolNames);
        }

        [Fact]
        public void GetDeveloperTools_ReturnsAllSixFunctions() {
            var tools = _sut.GetDeveloperTools();
            var toolNames = tools.Select(t => t.Name).ToList();

            Assert.Equal(6, toolNames.Count);
            Assert.Contains("GetRepositoryStructure", toolNames);
            Assert.Contains("ReadFileContent", toolNames);
            Assert.Contains("SearchCodebase", toolNames);
            Assert.Contains("CreateOrOverwriteFile", toolNames);
            Assert.Contains("EditFileBlock", toolNames);
            Assert.Contains("RunBuildAndTests", toolNames);
        }

        #endregion

        #region Read-Only Tool Execution Tests

        [Fact]
        public async Task GetRepositoryStructureAsync_DelegatesToFileService() {
            _fakeFileService.TreeToReturn = "src/\n  Program.cs";
            var tool = GetFunction(_sut.GetReadOnlyTools(), "GetRepositoryStructure");

            var result = await tool.InvokeAsync();

            Assert.Equal("src/\n  Program.cs", result?.ToString());
            Assert.Equal(RepoPath, _fakeFileService.LastRepositoryPath);
        }

        [Fact]
        public async Task GetRepositoryStructureAsync_WhenCanceled_RethrowsOperationCanceledException() {
            _fakeFileService.ExceptionToThrow = new OperationCanceledException();
            var tool = GetFunction(_sut.GetReadOnlyTools(), "GetRepositoryStructure");

            await Assert.ThrowsAsync<OperationCanceledException>(() => tool.InvokeAsync().AsTask());
        }

        [Fact]
        public async Task ReadFileContentAsync_WhenFileExists_ReturnsContent() {
            _fakeFileService.Files["src/App.cs"] = "public class App {}";
            var tool = GetFunction(_sut.GetReadOnlyTools(), "ReadFileContent");

            var args = new AIFunctionArguments(new Dictionary<string, object?> {
                ["relativePath"] = "src/App.cs"
            });

            var result = await tool.InvokeAsync(args);

            Assert.Equal("public class App {}", result?.ToString());
        }

        [Fact]
        public async Task ReadFileContentAsync_WhenFileServiceThrows_ReturnsFormattedErrorString() {
            _fakeFileService.ExceptionToThrow = new UnauthorizedAccessException("Path traversal blocked");
            var tool = GetFunction(_sut.GetReadOnlyTools(), "ReadFileContent");

            var args = new AIFunctionArguments(new Dictionary<string, object?> {
                ["relativePath"] = "../secret.txt"
            });

            var result = await tool.InvokeAsync(args);
            var output = result?.ToString() ?? string.Empty;

            Assert.StartsWith("ERROR reading '../secret.txt':", output);
            Assert.Contains("Path traversal blocked", output);
        }

        [Fact]
        public async Task ReadFileContentAsync_WhenFileExceedsMaxLength_TruncatesOutput() {
            var hugeContent = new string('A', 20_000);
            _fakeFileService.Files["HugeFile.cs"] = hugeContent;
            var tool = GetFunction(_sut.GetReadOnlyTools(), "ReadFileContent");

            var args = new AIFunctionArguments(new Dictionary<string, object?> {
                ["relativePath"] = "HugeFile.cs"
            });

            var result = await tool.InvokeAsync(args);
            var output = result?.ToString() ?? string.Empty;

            Assert.Contains("[TRUNCATED: 4000 characters omitted to fit context window]", output);
            Assert.True(output.Length < hugeContent.Length);
        }

        [Fact]
        public async Task SearchCodebaseAsync_WhenMatchesFound_JoinsWithNewLines() {
            _fakeFileService.SearchResultsToReturn =
            [
                "src/A.cs:10: class Foo",
            "src/B.cs:20: var x = new Foo();"
            ];
            var tool = GetFunction(_sut.GetReadOnlyTools(), "SearchCodebase");

            var args = new AIFunctionArguments(new Dictionary<string, object?> {
                ["query"] = "Foo"
            });

            var result = await tool.InvokeAsync(args);
            var expected = $"src/A.cs:10: class Foo{Environment.NewLine}src/B.cs:20: var x = new Foo();";

            Assert.Equal(expected, result?.ToString());
        }

        [Fact]
        public async Task SearchCodebaseAsync_WhenNoMatchesFound_ReturnsHelpfulMessage() {
            _fakeFileService.SearchResultsToReturn = [];
            var tool = GetFunction(_sut.GetReadOnlyTools(), "SearchCodebase");

            var args = new AIFunctionArguments(new Dictionary<string, object?> {
                ["query"] = "NonExistentSymbol"
            });

            var result = await tool.InvokeAsync(args);

            Assert.Equal("No matches found for 'NonExistentSymbol'.", result?.ToString());
        }

        #endregion

        #region Developer Tool Execution Tests

        [Fact]
        public async Task CreateOrOverwriteFileAsync_WhenSuccessful_WritesFileAndReturnsSuccessMessage() {
            var tool = GetFunction(_sut.GetDeveloperTools(), "CreateOrOverwriteFile");

            var args = new AIFunctionArguments(new Dictionary<string, object?> {
                ["relativePath"] = "src/NewClass.cs",
                ["content"] = "public class NewClass {}"
            });

            var result = await tool.InvokeAsync(args);

            Assert.Equal("SUCCESS: File 'src/NewClass.cs' written successfully.", result?.ToString());
            Assert.Equal("public class NewClass {}", _fakeFileService.Files["src/NewClass.cs"]);
        }

        [Fact]
        public async Task CreateOrOverwriteFileAsync_WhenExceptionThrown_ReturnsFormattedErrorString() {
            _fakeFileService.ExceptionToThrow = new IOException("Disk full");
            var tool = GetFunction(_sut.GetDeveloperTools(), "CreateOrOverwriteFile");

            var args = new AIFunctionArguments(new Dictionary<string, object?> {
                ["relativePath"] = "src/NewClass.cs",
                ["content"] = "code"
            });

            var result = await tool.InvokeAsync(args);

            Assert.Equal("ERROR writing 'src/NewClass.cs': Disk full", result?.ToString());
        }

        [Fact]
        public async Task EditFileBlockAsync_WhenSuccessful_AppliesEditAndReturnsSuccessMessage() {
            var tool = GetFunction(_sut.GetDeveloperTools(), "EditFileBlock");

            var args = new AIFunctionArguments(new Dictionary<string, object?> {
                ["relativePath"] = "src/Service.cs",
                ["searchBlock"] = "oldMethod()",
                ["replaceBlock"] = "newMethod()"
            });

            var result = await tool.InvokeAsync(args);

            Assert.Equal("SUCCESS: Applied edit to 'src/Service.cs'.", result?.ToString());
            Assert.Equal(("src/Service.cs", "oldMethod()", "newMethod()"), _fakeFileService.LastSearchReplaceCall);
        }

        [Fact]
        public async Task EditFileBlockAsync_WhenSearchBlockMismatch_ReturnsSelfCorrectionPrompt() {
            _fakeFileService.ExceptionToThrow = new InvalidOperationException("Block not found");
            var tool = GetFunction(_sut.GetDeveloperTools(), "EditFileBlock");

            var args = new AIFunctionArguments(new Dictionary<string, object?> {
                ["relativePath"] = "src/Service.cs",
                ["searchBlock"] = "wrongBlock",
                ["replaceBlock"] = "newBlock"
            });

            var result = await tool.InvokeAsync(args);
            var output = result?.ToString() ?? string.Empty;

            Assert.Contains("ERROR editing 'src/Service.cs': Block not found.", output);
            Assert.Contains("Read the file again to verify exact lines.", output);
        }

        [Fact]
        public async Task RunBuildAndTestsAsync_WhenBuildSucceeds_ReturnsSucceededOutput() {
            _fakeSandboxRunner.ResultToReturn = new BuildTestResult(
                IsSuccess: true,
                BuildOutput: "Build succeeded.",
                TestOutput: "Passed! - Failed: 0, Passed: 5",
                Errors: []);

            var tool = GetFunction(_sut.GetDeveloperTools(), "RunBuildAndTests");
            var result = await tool.InvokeAsync();
            var output = result?.ToString() ?? string.Empty;

            Assert.StartsWith("BUILD AND TESTS SUCCEEDED.", output);
            Assert.Contains("Passed: 5", output);
        }

        [Fact]
        public async Task RunBuildAndTestsAsync_WhenBuildOrTestsFail_ReturnsErrorsAndDetailedOutputs() {
            _fakeSandboxRunner.ResultToReturn = new BuildTestResult(
                IsSuccess: false,
                BuildOutput: "Build FAILED.",
                TestOutput: "Failed: 1",
                Errors: ["CS1002: ; expected", "Assert.Equal() Failure"]);

            var tool = GetFunction(_sut.GetDeveloperTools(), "RunBuildAndTests");
            var result = await tool.InvokeAsync();
            var output = result?.ToString() ?? string.Empty;

            Assert.StartsWith("BUILD OR TESTS FAILED.", output);
            Assert.Contains("CS1002: ; expected", output);
            Assert.Contains("Assert.Equal() Failure", output);
            Assert.Contains("Build FAILED.", output);
            Assert.Contains("Failed: 1", output);
        }

        [Fact]
        public async Task RunBuildAndTestsAsync_WhenSandboxThrows_ReturnsFormattedErrorString() {
            _fakeSandboxRunner.ExceptionToThrow = new InvalidOperationException("Docker daemon not running");
            var tool = GetFunction(_sut.GetDeveloperTools(), "RunBuildAndTests");

            var result = await tool.InvokeAsync();

            Assert.Equal("ERROR executing build and tests in sandbox: Docker daemon not running", result?.ToString());
        }

        #endregion

        #region Helpers & Manual Fakes

        private static AIFunction GetFunction(IList<AITool> tools, string name) {
            var tool = tools.FirstOrDefault(t => t.Name == name);
            Assert.NotNull(tool);
            return Assert.IsAssignableFrom<AIFunction>(tool);
        }

        private sealed class FakeWorkspaceFileService : IWorkspaceFileService {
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
                if (!Files.TryGetValue(relativePath, out var content))
                    throw new FileNotFoundException($"File not found: {relativePath}");
                return Task.FromResult(content);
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
        private sealed class FakeSandboxRunner : ISandboxRunner {
            public BuildTestResult ResultToReturn { get; set; } = new(true, string.Empty, string.Empty, []);
            public Exception? ExceptionToThrow { get; set; }
            public Task<BuildTestResult> RunBuildAndTestsAsync(string repositoryPath, CancellationToken ct = default) {
                if (ExceptionToThrow is not null) throw ExceptionToThrow;
                return Task.FromResult(ResultToReturn);
            }
            public Task<string> RunDotnetCommandAsync(string repositoryPath, string arguments, CancellationToken ct = default) =>
            Task.FromResult(string.Empty);
        }
        #endregion
    }
}
