using Infrastructure.Configuration;
using Infrastructure.Sandbox;
using System.ComponentModel.DataAnnotations;

namespace UnitTests.Infrastructure {

    public sealed class DockerSandboxRunnerTests {
        [Fact]
        public void DockerSettings_DefaultValues_AreValid() {
            var settings = new DockerSettings();
            var results = ValidateModel(settings);

            Assert.Empty(results);
        }

        [Theory]
        [InlineData("", 2048, 2.0, 3)]      // Empty image
        [InlineData("img:1", 128, 2.0, 3)] // Memory too low
        [InlineData("img:1", 2048, 0, 3)]  // CPU too low
        [InlineData("img:1", 2048, 2.0, 0)] // Timeout too low
        public void DockerSettings_WhenValuesInvalid_FailsValidation(string image, long memory, double cpu, int timeout) {
            var settings = new DockerSettings {
                SdkImage = image,
                MemoryLimitMb = memory,
                CpuLimit = cpu,
                ExecutionTimeoutMinutes = timeout
            };

            var results = ValidateModel(settings);
            Assert.NotEmpty(results);
        }

        [Fact]
        public void ExtractErrors_ExtractsCompilerAndTestFailuresAndIgnoresInfoLines() {
            var rawOutput = """
            Determining projects to restore...
            /workspace/DemoLib/StringHelper.cs(10,25): error CS1002: ; expected [/workspace/DemoLib/DemoLib.csproj]
            /workspace/DemoLib/DemoLib.csproj : error NU1101: Unable to find package Foo
            Failed Reverse_WhenInputIsValid_ReturnsReversed [12 ms]
            Build FAILED.
            """;

            var errors = DockerSandboxRunner.ExtractErrors(rawOutput);

            Assert.Equal(3, errors.Count);
            Assert.Contains(errors, e => e.Contains("error CS1002"));
            Assert.Contains(errors, e => e.Contains("error NU1101"));
            Assert.Contains(errors, e => e.StartsWith("Failed Reverse_WhenInputIsValid_ReturnsReversed"));
        }

        [Fact]
        public void ExtractErrors_WhenNoKnownErrorPatternMatches_ReturnsFallbackMessage() {
            var errors = DockerSandboxRunner.ExtractErrors("Some unknown segmentation fault");

            Assert.Single(errors);
            Assert.Equal("Build or test exited with a non-zero code. See full output.", errors[0]);
        }

        private static List<ValidationResult> ValidateModel(object model) {
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
            return results;
        }
    }
}

