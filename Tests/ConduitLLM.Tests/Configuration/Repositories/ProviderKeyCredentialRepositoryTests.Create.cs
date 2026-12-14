using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Moq;

namespace ConduitLLM.Tests.Configuration.Repositories
{
    public partial class ProviderKeyCredentialRepositoryTests
    {
        [Fact]
        public async Task CreateRetryReevaluatesAutomaticPromotionAfterAnotherWriterCreatesThePrimaryAsync()
        {
            _context.Providers.Add(new Provider { Id = 1, ProviderType = ProviderType.OpenAI });
            await _context.SaveChangesAsync();
            var candidate = new ProviderKeyCredential { ProviderId = 1, ApiKey = "candidate" };
            var competing = new ProviderKeyCredential { ProviderId = 1, IsPrimary = true, ApiKey = "competing" };
            var options = new DbContextOptionsBuilder<ConduitDbContext>(_options)
                .UseSqlite(_database.ConnectionString, sqlite => sqlite.ExecutionStrategy(dependencies =>
                    new RetryOnce(dependencies, () => _database.Seed(context =>
                    {
                        context.Add(competing);
                        context.SaveChanges();
                    }))))
                .Options;
            var retryContext = new TestConduitDbContext(options);
            retryContext.SavedChanges += (_, _) =>
            {
                if (competing.Id != 0)
                    return;
                // Fail after ID generation, before commit. The competing writer claims
                // that ID as well as the primary slot after the first attempt rolls back.
                competing.Id = retryContext.ChangeTracker.Entries<ProviderKeyCredential>().Single().Entity.Id;
                throw new TimeoutException("Injected transient failure before commit.");
            };
            _mockContextFactory.Setup(factory => factory.CreateDbContextAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(retryContext);

            var createdId = await _repository.CreateAsync(candidate);

            Assert.NotEqual(competing.Id, createdId);
            Assert.False(candidate.IsPrimary);
            Assert.Equal(2, await _context.ProviderKeyCredentials.CountAsync());
            Assert.Equal(competing.Id, (await _context.ProviderKeyCredentials.SingleAsync(key => key.IsPrimary)).Id);
        }

        private sealed class RetryOnce(ExecutionStrategyDependencies dependencies, Action afterRollback)
            : ExecutionStrategy(dependencies, 1, TimeSpan.Zero)
        {
            protected override bool ShouldRetryOn(Exception exception) => exception is TimeoutException;
            protected override void OnRetry() => afterRollback();
        }

        [Fact]
        public async Task CreateAsync_WhenFirstEnabledKey_ShouldAutomaticallySetAsPrimary()
        {
            // Arrange
            var provider = new Provider
            {
                Id = 1,
                ProviderType = ProviderType.OpenAI,
                IsEnabled = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.Providers.Add(provider);
            await _context.SaveChangesAsync();

            var keyCredential = new ProviderKeyCredential
            {
                ProviderId = 1,
                ApiKey = "test-key",
                KeyName = "Test Key",
                IsPrimary = false, // Explicitly set to false
                IsEnabled = true
            };

            // Act
            var resultId = await _repository.CreateAsync(keyCredential);

            // Assert
            Assert.True(keyCredential.IsPrimary, "First enabled key should automatically be set as primary");
            Assert.True(resultId > 0, "Should return the created ID");
        }

        [Fact]
        public async Task CreateAsync_WhenNotFirstEnabledKey_ShouldNotAutomaticallySetAsPrimary()
        {
            // Arrange
            var provider = new Provider
            {
                Id = 1,
                ProviderType = ProviderType.OpenAI,
                IsEnabled = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.Providers.Add(provider);

            // Create first enabled key
            var firstKey = new ProviderKeyCredential
            {
                ProviderId = 1,
                ApiKey = "first-key",
                KeyName = "First Key",
                IsPrimary = true,
                IsEnabled = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.ProviderKeyCredentials.Add(firstKey);
            await _context.SaveChangesAsync();

            var secondKeyCredential = new ProviderKeyCredential
            {
                ProviderId = 1,
                ApiKey = "second-key",
                KeyName = "Second Key",
                IsPrimary = false,
                IsEnabled = true
            };

            // Act
            var resultId = await _repository.CreateAsync(secondKeyCredential);

            // Assert
            Assert.False(secondKeyCredential.IsPrimary, "Second enabled key should not automatically be set as primary");
            Assert.True(resultId > 0, "Should return the created ID");
        }

        [Fact]
        public async Task CreateAsync_WhenDisabled_ShouldNotAutomaticallySetAsPrimary()
        {
            // Arrange
            var provider = new Provider
            {
                Id = 1,
                ProviderType = ProviderType.OpenAI,
                IsEnabled = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.Providers.Add(provider);
            await _context.SaveChangesAsync();

            var keyCredential = new ProviderKeyCredential
            {
                ProviderId = 1,
                ApiKey = "test-key",
                KeyName = "Test Key",
                IsPrimary = false,
                IsEnabled = false // Disabled
            };

            // Act
            var resultId = await _repository.CreateAsync(keyCredential);

            // Assert
            Assert.False(keyCredential.IsPrimary, "Disabled key should not automatically be set as primary");
            Assert.True(resultId > 0, "Should return the created ID");
        }

        [Fact]
        public async Task CreateAsync_WhenExplicitlySetAsPrimary_ShouldStayPrimary()
        {
            // Arrange
            var provider = new Provider
            {
                Id = 1,
                ProviderType = ProviderType.OpenAI,
                IsEnabled = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.Providers.Add(provider);
            await _context.SaveChangesAsync();

            var keyCredential = new ProviderKeyCredential
            {
                ProviderId = 1,
                ApiKey = "test-key",
                KeyName = "Test Key",
                IsPrimary = true, // Explicitly set as primary
                IsEnabled = true
            };

            // Act
            var resultId = await _repository.CreateAsync(keyCredential);

            // Assert
            Assert.True(keyCredential.IsPrimary, "Explicitly set primary should remain primary");
            Assert.True(resultId > 0, "Should return the created ID");
        }
    }
}
