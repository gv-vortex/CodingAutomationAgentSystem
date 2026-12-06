using Infrastructure.Files;
using System;
using System.Collections.Generic;
using System.Text;

namespace UnitTests.Infrastructure {
    /* Aim is to cover:
        * **Security (Path Traversal):** `../`, nested paths like `src/../../`, leading slashes (e.g., `/../../`), and attacks involving similar names for adjacent directories (e.g., `Repo` vs. `RepoSecret`).
        * **Encoding and Newlines:** Writing files without a UTF-8 BOM; preserving CRLF when an LLM requests LF; and maintaining existing LF line   endings.
        * **LLM Agent Errors:** Missing search blocks, multiple matches within a single file, and references to non-existent files.
        * **File Tree and Search:** Ignoring `.git`, `bin`, and `obj` directories; filtering specifically for `.cs`, `.csproj`, `.sln`, and `.json` files; and enforcing a limit of 50 results.
     */
    public sealed class WorkspaceFileServiceTests : IDisposable {
        private readonly string _tempRepoPath;
        private readonly WorkspaceFileService _sut;

        public WorkspaceFileServiceTests() {
            _tempRepoPath = Path.Combine(Path.GetTempPath(), $"CodeAutoTest_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempRepoPath);
            _sut = new WorkspaceFileService();
        }

        public void Dispose() {
            if (Directory.Exists(_tempRepoPath)) {
                Directory.Delete(_tempRepoPath, recursive: true);
            }
        }

        #region Security / Path Traversal Tests

        [Theory]
        [InlineData("../outside.txt")]
        [InlineData("../../outside.txt")]
        [InlineData("subfolder/../../outside.txt")]
        [InlineData("/../../outside.txt")]
        [InlineData(@"\..\..\outside.txt")]
        public async Task ReadFileAsync_WhenPathEscapesRoot_ThrowsUnauthorizedAccessException(string maliciousPath) {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                _sut.ReadFileAsync(_tempRepoPath, maliciousPath));
        }

        [Theory]
        [InlineData("../evil.cs")]
        [InlineData("src/../../evil.cs")]
        public async Task WriteFileAsync_WhenPathEscapesRoot_ThrowsUnauthorizedAccessException(string maliciousPath) {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                _sut.WriteFileAsync(_tempRepoPath, maliciousPath, "malicious code"));
        }

        [Fact]
        public async Task ApplySearchReplaceAsync_WhenPathEscapesRoot_ThrowsUnauthorizedAccessException() {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                _sut.ApplySearchReplaceAsync(_tempRepoPath, "../outside.cs", "old", "new"));
        }

        [Fact]
        public async Task ReadFileAsync_WhenPathHasSimilarPrefixOutsideRoot_ThrowsUnauthorizedAccessException() {
            // create a folder with a similar name (e.g., Repo and RepoSecret)
            var siblingPath = _tempRepoPath + "Secret";
            Directory.CreateDirectory(siblingPath);
            var secretFile = Path.Combine(siblingPath, "secret.txt");
            await File.WriteAllTextAsync(secretFile, "top secret");

            try {
                var siblingFolderName = Path.GetFileName(siblingPath);
                var maliciousRelativePath = $"../{siblingFolderName}/secret.txt";

                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    _sut.ReadFileAsync(_tempRepoPath, maliciousRelativePath));
            }
            finally {
                if (Directory.Exists(siblingPath))
                    Directory.Delete(siblingPath, recursive: true);
            }
        }

        #endregion

        #region Read & Write Tests

        [Fact]
        public async Task WriteFileAsync_And_ReadFileAsync_WorksWithNestedDirectoriesAndLeadingSlashes() {
            var relativePath = "/src/Domain/Models/User.cs";
            var expectedContent = "public sealed record User(int Id);";

            await _sut.WriteFileAsync(_tempRepoPath, relativePath, expectedContent);
            var actualContent = await _sut.ReadFileAsync(_tempRepoPath, "src/Domain/Models/User.cs");

            Assert.Equal(expectedContent, actualContent);
        }

        [Fact]
        public async Task WriteFileAsync_WritesUtf8WithoutBom() {
            var relativePath = "NoBom.cs";
            await _sut.WriteFileAsync(_tempRepoPath, relativePath, "var x = 1;");

            var fullPath = Path.Combine(_tempRepoPath, relativePath);
            var bytes = await File.ReadAllBytesAsync(fullPath);

            // UTF-8 BOM е [0xEF, 0xBB, 0xBF]
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        }

        [Fact]
        public async Task ReadFileAsync_WhenFileDoesNotExist_ThrowsFileNotFoundException() {
            await Assert.ThrowsAsync<FileNotFoundException>(() =>
                _sut.ReadFileAsync(_tempRepoPath, "NonExistent.cs"));
        }

        #endregion

        #region ApplySearchReplaceAsync Tests

        [Fact]
        public async Task ApplySearchReplaceAsync_WhenExactMatchExists_ReplacesSuccessfully() {
            var initialCode = """
            public class Calculator
            {
                public int Add(int a, int b)
                {
                    return a - b;
                }
            }
            """;
            await _sut.WriteFileAsync(_tempRepoPath, "Calculator.cs", initialCode);

            var searchBlock = """
                public int Add(int a, int b)
                {
                    return a - b;
                }
            """;
            var replaceBlock = """
                public int Add(int a, int b)
                {
                    return a + b;
                }
            """;

            await _sut.ApplySearchReplaceAsync(_tempRepoPath, "Calculator.cs", searchBlock, replaceBlock);

            var result = await _sut.ReadFileAsync(_tempRepoPath, "Calculator.cs");
            Assert.Contains("return a + b;", result);
            Assert.DoesNotContain("return a - b;", result);
        }

        [Fact]
        public async Task ApplySearchReplaceAsync_PreservesCrlfLineEndings_EvenWhenSearchBlockUsesLf() {
            // File with Windows CRLF (\r\n)
            var crlfContent = "line1\r\nline2\r\nline3";
            var fullPath = Path.Combine(_tempRepoPath, "CrlfFile.cs");
            await File.WriteAllTextAsync(fullPath, crlfContent);

            // LLM agent sends Unix LF (\n)
            var lfSearch = "line1\nline2";
            var lfReplace = "line1\nmodifiedLine2";

            await _sut.ApplySearchReplaceAsync(_tempRepoPath, "CrlfFile.cs", lfSearch, lfReplace);

            var updatedRaw = await File.ReadAllTextAsync(fullPath);
            Assert.Equal("line1\r\nmodifiedLine2\r\nline3", updatedRaw);
        }

        [Fact]
        public async Task ApplySearchReplaceAsync_PreservesLfLineEndings_WhenOriginalFileUsesLf() {
            // File with Unix LF (\n)
            var lfContent = "line1\nline2\nline3";
            var fullPath = Path.Combine(_tempRepoPath, "LfFile.cs");
            await File.WriteAllTextAsync(fullPath, lfContent);

            await _sut.ApplySearchReplaceAsync(_tempRepoPath, "LfFile.cs", "line2", "modifiedLine2");

            var updatedRaw = await File.ReadAllTextAsync(fullPath);
            Assert.Equal("line1\nmodifiedLine2\nline3", updatedRaw);
            Assert.DoesNotContain("\r\n", updatedRaw);
        }

        [Fact]
        public async Task ApplySearchReplaceAsync_WhenSearchBlockNotFound_ThrowsInvalidOperationException() {
            await _sut.WriteFileAsync(_tempRepoPath, "Test.cs", "public class Foo { }");

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _sut.ApplySearchReplaceAsync(_tempRepoPath, "Test.cs", "public class Bar { }", "public class Baz { }"));

            Assert.Contains("was not found", ex.Message);
        }

        [Fact]
        public async Task ApplySearchReplaceAsync_WhenSearchBlockMatchesMultipleTimes_ThrowsInvalidOperationException() {
            var duplicateCode = """
            Console.WriteLine("Hello");
            Console.WriteLine("Hello");
            """;
            await _sut.WriteFileAsync(_tempRepoPath, "Program.cs", duplicateCode);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _sut.ApplySearchReplaceAsync(_tempRepoPath, "Program.cs", "Console.WriteLine(\"Hello\");", "Console.WriteLine(\"Hi\");"));

            Assert.Contains("matched multiple locations", ex.Message);
        }

        [Fact]
        public async Task ApplySearchReplaceAsync_WhenFileDoesNotExist_ThrowsFileNotFoundException() {
            await Assert.ThrowsAsync<FileNotFoundException>(() =>
                _sut.ApplySearchReplaceAsync(_tempRepoPath, "Missing.cs", "a", "b"));
        }
        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public async Task ApplySearchReplaceAsync_WhenSearchBlockIsNullOrEmpty_ThrowsArgumentException(string? emptySearch) {
            await _sut.WriteFileAsync(_tempRepoPath, "Test.cs", "public class Foo { }");

            await Assert.ThrowsAsync<ArgumentException>(() =>
                _sut.ApplySearchReplaceAsync(_tempRepoPath, "Test.cs", emptySearch!, "new code"));
        }
        #endregion

        #region GetRepositoryTreeAsync Tests

        [Fact]
        public async Task GetRepositoryTreeAsync_IgnoresBinObjGitAndFormatsIndentedTree() {
            // create valid folders and files
            await _sut.WriteFileAsync(_tempRepoPath, "src/App.cs", "");
            await _sut.WriteFileAsync(_tempRepoPath, "README.md", "");

            // create ignored folders
            await _sut.WriteFileAsync(_tempRepoPath, ".git/config", "");
            await _sut.WriteFileAsync(_tempRepoPath, "src/bin/Debug/App.dll", "");
            await _sut.WriteFileAsync(_tempRepoPath, "src/obj/project.assets.json", "");
            await _sut.WriteFileAsync(_tempRepoPath, "node_modules/pkg/index.js", "");

            var tree = await _sut.GetRepositoryTreeAsync(_tempRepoPath);

            Assert.Contains("src/", tree);
            Assert.Contains("  App.cs", tree);
            Assert.Contains("README.md", tree);

            Assert.DoesNotContain(".git", tree);
            Assert.DoesNotContain("bin", tree);
            Assert.DoesNotContain("obj", tree);
            Assert.DoesNotContain("node_modules", tree);
        }

        [Fact]
        public async Task GetRepositoryTreeAsync_WhenDirectoryDoesNotExist_ThrowsDirectoryNotFoundException() {
            var nonExistentDir = Path.Combine(_tempRepoPath, "DoesNotExist");

            await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
                _sut.GetRepositoryTreeAsync(nonExistentDir));
        }

        #endregion

        #region SearchInFilesAsync Tests

        [Fact]
        public async Task SearchInFilesAsync_FindsCaseInsensitiveMatchesOnlyInAllowedExtensions() {
            await _sut.WriteFileAsync(_tempRepoPath, "src/Service.cs", "public class OrderService\n{\n    // TODO: fix bug\n}");
            await _sut.WriteFileAsync(_tempRepoPath, "appsettings.json", "{ \"OrderService\": true }");
            await _sut.WriteFileAsync(_tempRepoPath, "notes.txt", "OrderService in txt file should be ignored");
            await _sut.WriteFileAsync(_tempRepoPath, "bin/Generated.cs", "public class OrderService { }");

            var results = await _sut.SearchInFilesAsync(_tempRepoPath, "orderservice");

            Assert.Equal(2, results.Count);
            Assert.Contains("src/Service.cs:1: public class OrderService", results);
            Assert.Contains("appsettings.json:1: { \"OrderService\": true }", results);
        }
        [Fact]
        public async Task SearchInFilesAsync_CapsResultsAt50Items() {
            // create file with 70 matches
            var lines = Enumerable.Range(1, 70).Select(i => $"public int Prop{i} {{ get; set; }} // TargetMatch");
            await _sut.WriteFileAsync(_tempRepoPath, "BigFile.cs", string.Join("\n", lines));
            var results = await _sut.SearchInFilesAsync(_tempRepoPath, "TargetMatch");
            Assert.Equal(50, results.Count);
        }
        #endregion
    }
}
