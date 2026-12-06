using Application.Interfaces;
using System.Text;

namespace Infrastructure.Files {
    /// <summary>
    /// Secure Access, Search-and-Replace
    /// Ensure that agents cannot access locations outside of `repositoryPath` (via path normalization)
    /// </summary>
    public sealed class WorkspaceFileService : IWorkspaceFileService {
        private const int MaxSearchResults = 50;

        private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

        //to ignore directiries such `bin/`, `obj/`, and `.git/` ...
        private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase) {
            ".git", ".vs", ".idea", "bin", "obj", "node_modules", "TestResults"
        };

        private static readonly HashSet<string> SearchableExtensions = new(StringComparer.OrdinalIgnoreCase){
            ".cs", ".csproj", ".sln", ".json"
        };


        public Task<string> GetRepositoryTreeAsync(string repositoryPath, CancellationToken ct = default) {
            var root = GetValidatedRoot(repositoryPath);
            if (!Directory.Exists(root))
                throw new DirectoryNotFoundException($"Repository path not found: {root}");

            var sb = new StringBuilder();
            BuildTree(new DirectoryInfo(root), sb, "");
            return Task.FromResult(sb.ToString());
        }

        public async Task<string> ReadFileAsync(string repositoryPath, string relativePath, CancellationToken ct = default) {
            var fullPath = ResolveSafeFilePath(repositoryPath, relativePath);
            if (!File.Exists(fullPath))
                throw new FileNotFoundException($"File does not exist: {relativePath}");

            return await File.ReadAllTextAsync(fullPath, ct);
        }

        public async Task WriteFileAsync(string repositoryPath, string relativePath, string content, CancellationToken ct = default) {
            var fullPath = ResolveSafeFilePath(repositoryPath, relativePath);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory)) {
                Directory.CreateDirectory(directory);
            }
            await File.WriteAllTextAsync(fullPath, content, Utf8WithoutBom, ct);
        }

        public async Task ApplySearchReplaceAsync(string repositoryPath, string relativePath, string searchBlock, string replaceBlock, CancellationToken ct = default) {
            if (string.IsNullOrEmpty(searchBlock)) {
                throw new ArgumentException("The 'searchBlock' cannot be null or empty. Provide exact lines from the file to replace.", nameof(searchBlock));
            }

            var fullPath = ResolveSafeFilePath(repositoryPath, relativePath);
            if (!File.Exists(fullPath))
                throw new FileNotFoundException($"File does not exist: {relativePath}");

            var originalContent = await File.ReadAllTextAsync(fullPath, ct);

            // normalize line endings for reliable searching
            var normalizedContent = originalContent.Replace("\r\n", "\n");
            var normalizedSearch = searchBlock.Replace("\r\n", "\n");
            var normalizedReplace = replaceBlock.Replace("\r\n", "\n");

            var firstIndex = normalizedContent.IndexOf(normalizedSearch, StringComparison.Ordinal);
            if (firstIndex < 0) {
                throw new InvalidOperationException(
                    "The exact 'searchBlock' was not found in the file. Read the file again and match exact indentation and lines.");
            }

            var secondIndex = normalizedContent.IndexOf(normalizedSearch, firstIndex + normalizedSearch.Length, StringComparison.Ordinal);
            if (secondIndex >= 0) {
                throw new InvalidOperationException(
                    "The 'searchBlock' matched multiple locations in the file. Include more surrounding context lines to make it unique.");
            }

            var updatedContent = string.Concat(
                normalizedContent.AsSpan(0, firstIndex),
                normalizedReplace,
                normalizedContent.AsSpan(firstIndex + normalizedSearch.Length));

            // To preserve the original newline style (CRLF or LF)
            if (originalContent.Contains("\r\n")) {
                updatedContent = updatedContent.Replace("\n", "\r\n");
            }

            await File.WriteAllTextAsync(fullPath, updatedContent, new UTF8Encoding(false), ct);
        }

        public async Task<IReadOnlyList<string>> SearchInFilesAsync(string repositoryPath, string query, CancellationToken ct = default) {
            var root = GetValidatedRoot(repositoryPath);
            var results = new List<string>();

            foreach (var file in EnumerateRepositoryFiles(new DirectoryInfo(root))) {
                ct.ThrowIfCancellationRequested();
                if (!SearchableExtensions.Contains(file.Extension))
                    continue;

                var relPath = Path.GetRelativePath(root, file.FullName).Replace('\\', '/');
                var lineNumber = 0;
                await foreach (var line in File.ReadLinesAsync(file.FullName, ct)) {
                    lineNumber++;
                    if (line.Contains(query, StringComparison.OrdinalIgnoreCase)) {
                        results.Add($"{relPath}:{lineNumber}: {line.Trim()}");
                        if (results.Count >= MaxSearchResults) return results;// To prevent overflowing the LLM context 
                    }
                }
            }

            return results;
        }
        private static string GetValidatedRoot(string repositoryPath) {
            ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repositoryPath));

            if (!Directory.Exists(root))
                throw new DirectoryNotFoundException($"Repository path not found: {root}");

            return root;
        }

        private static string ResolveSafeFilePath(string repositoryPath, string relativePath) {
            ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

            var root = GetValidatedRoot(repositoryPath);
            var sanitized = relativePath.TrimStart('/', '\\');
            var combined = Path.GetFullPath(Path.Combine(root, sanitized));

            if (!combined.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) {
                throw new UnauthorizedAccessException($"Path traversal blocked: '{relativePath}' escapes repository root.");
            }

            return combined;
        }

        private static void BuildTree(DirectoryInfo dir, StringBuilder sb, string indent) {
            foreach (var subDir in dir.GetDirectories().OrderBy(d => d.Name)) {
                if (IgnoredDirectories.Contains(subDir.Name))
                    continue;

                sb.AppendLine($"{indent}{subDir.Name}/");
                BuildTree(subDir, sb, indent + "  ");
            }

            foreach (var file in dir.GetFiles().OrderBy(f => f.Name)) {
                sb.AppendLine($"{indent}{file.Name}");
            }
        }

        private static IEnumerable<FileInfo> EnumerateRepositoryFiles(DirectoryInfo dir) {
            foreach (var file in dir.GetFiles())
                yield return file;

            foreach (var subDir in dir.GetDirectories()) {
                if (IgnoredDirectories.Contains(subDir.Name))
                    continue;

                foreach (var nested in EnumerateRepositoryFiles(subDir))
                    yield return nested;
            }
        }
    }
}
