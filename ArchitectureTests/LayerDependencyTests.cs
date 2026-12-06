using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using FluentAssertions;
using NetArchTest.Rules;

namespace ArchitectureTests {
    public class LayerDependencyTests {
        private static readonly Assembly DomainAssembly = typeof(Domain.AssemblyMarker).Assembly;
        private static readonly Assembly ApplicationAssembly = typeof(Application.DependencyInjection).Assembly;
        private static readonly Assembly InfrastructureAssembly = typeof(Infrastructure.DependencyInjection).Assembly;
        private static readonly string DomainNamespace = typeof(Domain.AssemblyMarker)?.Namespace!;
        private static readonly string ApplicationNamespace = typeof(Application.DependencyInjection).Namespace!;
        private static readonly string InfrastructureNamespace = typeof(Infrastructure.DependencyInjection).Namespace!;
        private static readonly string ApiNamespace = typeof(OrchestratorApi.Program).Namespace!;
        private static readonly string MicrosoftExtensionsAI = typeof(Microsoft.Extensions.AI.IChatClient).Namespace!;
        private static readonly string MicrosoftAgentsAI = typeof(Microsoft.Agents.AI.AIAgent).Namespace!;
        private static readonly string MicrosoftExtensionsDependencyInjection = typeof(Microsoft.Extensions.DependencyInjection.ServiceProvider).Namespace!;
        private static readonly string MicrosoftExtensionsOptions = typeof(Microsoft.Extensions.Options.Options).Namespace!;
        private static readonly string DockerDotNet = typeof(Docker.DotNet.DockerClient).Namespace!;
        private static readonly string OllamaSharp = typeof(OllamaSharp.OllamaApiClient).Namespace!;
        private static readonly string LibGit2Sharp = typeof(LibGit2Sharp.Repository).Namespace!;

        [Fact]
        public void Domain_Should_Not_HaveDependencyOnOtherLayersOrExternalLibraries() {
            var result = Types.InAssembly(DomainAssembly)
                .ShouldNot()
                .HaveDependencyOnAny(
                    ApplicationNamespace,
                    InfrastructureNamespace,
                    ApiNamespace,
                    MicrosoftExtensionsAI,
                    MicrosoftAgentsAI,
                    MicrosoftExtensionsDependencyInjection,
                    MicrosoftExtensionsOptions,
                    DockerDotNet,
                    OllamaSharp,
                    LibGit2Sharp)
                .GetResult();

            result.IsSuccessful.Should().BeTrue(
                because: "The domain layer must remain clean and independent of other layers, DI, AI, Git, and Docker libraries.");
        }


        [Fact]
        public void Domain_Models_Should_Be_Sealed() {
            var result = Types.InAssembly(DomainAssembly)
                .That()
                .ResideInNamespace($"{DomainNamespace}.Models")
                .Should()
                .BeSealed()
                .GetResult();

            result.IsSuccessful.Should().BeTrue(
                because: "Graph state models should be sealed records for predictability.");
        }

        [Fact]
        public void Application_Should_Not_DependOn_Infrastructure_Or_Specific_Providers() {
            var result = Types.InAssembly(ApplicationAssembly)
                .ShouldNot()
                .HaveDependencyOnAny(
                    InfrastructureNamespace,
                    ApiNamespace,
                    MicrosoftExtensionsOptions,
                    DockerDotNet,
                    OllamaSharp,
                    LibGit2Sharp)
                .GetResult();

            result.IsSuccessful.Should().BeTrue(
                because: "The Application layer should work only with abstractions (IChatClient, AITool), and not directly with Ollama or Docker.");
        }

        [Fact]
        public void Infrastructure_Should_Not_DependOn_Api() {
            var result = Types.InAssembly(InfrastructureAssembly)
                .ShouldNot()
                .HaveDependencyOn(ApiNamespace)
                .GetResult();

            result.IsSuccessful.Should().BeTrue(
                because: "Infrastructure should not depend on API layer.");
        }

        [Fact]
        public void Infrastructure_ConfigurationClasses_Should_Be_Sealed_And_EndWithSettings() {
            var result = Types.InAssembly(InfrastructureAssembly)
                .That()
                .ResideInNamespace($"{InfrastructureNamespace}.Configuration")
                .Should()
                .BeSealed()
                .And()
                .HaveNameEndingWith("Settings")
                .GetResult();

            result.IsSuccessful.Should().BeTrue(
                because: "All configuration option classes in Infrastructure.Configuration should be sealed and follow the *Settings naming convention.");
        }
    }
}
