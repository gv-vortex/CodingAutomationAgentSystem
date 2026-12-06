using System;
using System.Collections.Generic;
using System.Text;

namespace Domain.Models {
    /// <summary>
    /// Determined result of the build and tests
    /// </summary>
    public sealed record BuildTestResult(
    bool IsSuccess,
    string BuildOutput,
    string TestOutput,
    IReadOnlyList<string> Errors) {
        /// <summary>
        /// Success track
        /// </summary>
        public static BuildTestResult Success(string buildOutput, string testOutput) =>
            new(true, buildOutput, testOutput, []);

        /// <summary>
        /// Failure track
        /// </summary>
        public static BuildTestResult Failure(string buildOutput, string testOutput, IReadOnlyList<string> errors) =>
            new(false, buildOutput, testOutput, errors);
    }
}
