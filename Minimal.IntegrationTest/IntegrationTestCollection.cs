using Minimal.IntegrationTest.Helpers;

namespace Minimal.IntegrationTest;

[CollectionDefinition("Integration tests", DisableParallelization = true)]
public class IntegrationTestCollection : ICollectionFixture<TestWebApplicationFactory<Program>>
{
}
