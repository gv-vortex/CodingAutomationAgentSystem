using System.Reflection;
using NetArchTest.Rules;

namespace ArchitectureTests {
    public sealed class TestArchitectureTests {
        private static readonly Assembly UnitTestsAssembly = typeof(TestArchitectureTests).Assembly;
        //TO DO да заместя namespace хардкодването с readonly променливи
        [Fact]
        public void TestServices_Classes_Should_Be_Internal_And_FollowNamingConvention() {
            var result = Types.InAssembly(UnitTestsAssembly)
                .That()
                .ResideInNamespace("UnitTests.TestServices")
                .And()
                .AreClasses()
                .Should()
                .NotBePublic()
                .And()
                .BeSealed()
                .GetResult();

            Assert.True(result.IsSuccessful,
                $"Classes in UnitTests.TestServices must be internal and sealed: {string.Join(", ", result.FailingTypeNames ?? [])}");
        }

        [Theory]
        [InlineData("UnitTests.Api")]
        [InlineData("UnitTests.Application")]
        [InlineData("UnitTests.Infrastructure")]
        [InlineData("UnitTests.Architecture")]
        public void PublicTestClasses_InLayerNamespaces_Should_Be_Sealed_And_EndWithTests(string testNamespace) {
            var result = Types.InAssembly(UnitTestsAssembly)
                .That()
                .ResideInNamespace(testNamespace)
                .And()
                .ArePublic()
                .And()
                .AreClasses()
                .Should()
                .BeSealed()
                .And()
                .HaveNameEndingWith("Tests")
                .GetResult();

            Assert.True(result.IsSuccessful,
                $"Public test classes in {testNamespace} must be sealed and end with 'Tests': {string.Join(", ", result.FailingTypeNames ?? [])}");
        }

        [Fact]
        public void ApplicationUnitTests_Should_Not_DependOn_Infrastructure() {
            var result = Types.InAssembly(UnitTestsAssembly)
                .That()
                .ResideInNamespace("UnitTests.Application")
                .ShouldNot()
                .HaveDependencyOn("Infrastructure")
                .GetResult();

            Assert.True(result.IsSuccessful,
                $"UnitTests.Application should test Application layer in isolation using UnitTests.TestServices, without referencing Infrastructure: {string.Join(", ", result.FailingTypeNames ?? [])}");
        }
    }
}
