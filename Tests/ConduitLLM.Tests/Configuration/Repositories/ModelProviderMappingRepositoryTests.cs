using Microsoft.Extensions.Logging;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Tests.TestInfrastructure;
using ConduitLLM.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ConduitLLM.Tests.Configuration.Repositories
{
    /// <summary>
    /// Repository tests that work correctly with SQLite
    /// </summary>
    [Collection("RepositoryTests")]
    public class ModelProviderMappingRepositoryTests : RepositoryTestBase
    {
        private readonly ILogger<ModelProviderMappingRepository> _logger;

        public ModelProviderMappingRepositoryTests()
        {
            _logger = new LoggerFactory().CreateLogger<ModelProviderMappingRepository>();
        }

        [Theory]
        [InlineData("Route", "route")]
        [InlineData("ÉCOLE", "ÉCOLE")]
        public async Task SingleAliasAndCandidateLookupsAgreeOnCasingPriorityAndTieOrder(string stored, string requested)
        {
            SeedData(context =>
            {
                var seed = ModelMappingTestData.Seed(context);
                context.ModelProviderMappings.AddRange(
                    Mapping(seed.OpenAiProviderId, 20, seed.OpenAiAssociationId, ModelMappingSeed.OpenAiModelId),
                    Mapping(seed.SecondOpenAiProviderId, 1, seed.OpenAiAssociationId, ModelMappingSeed.OpenAiModelId),
                    Mapping(seed.GroqProviderId, 1, seed.GroqAssociationId, ModelMappingSeed.GroqModelId));
                context.SaveChanges();
            });
            var repository = new ModelProviderMappingRepository(CreateDbContextFactory(), _logger);
            var reader = new ModelProviderMappingReader(repository);
            var candidates = await reader.GetMappingsByModelAliasAsync(requested);
            var first = await reader.GetMappingByModelAliasAsync(requested);

            Assert.Equal(3, candidates.Count);
            Assert.Equal(candidates[0].Id, first!.Id);
            Assert.Equal(1, first.RoutingPriority);
            Assert.True(first.Id < candidates[1].Id);

            ModelProviderMapping Mapping(int providerId, int priority, int associationId, string identifier) => new()
            {
                ModelAlias = stored, ProviderId = providerId, RoutingPriority = priority,
                ModelProviderTypeAssociationId = associationId, ProviderModelId = identifier
            };
        }

        [Theory]
        [InlineData(false, true, true)]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        public async Task EnabledAliasSkipsDisabledRoutesWhileAdminAndCandidateLookupsKeepThem(
            bool mappingEnabled, bool providerEnabled, bool associationEnabled)
        {
            SeedData(context =>
            {
                var seed = ModelMappingTestData.Seed(context);
                context.Providers.Find(seed.OpenAiProviderId)!.IsEnabled = providerEnabled;
                context.ModelProviderMappings.AddRange(
                    new ModelProviderMapping
                    {
                        ModelAlias = "route", RoutingPriority = 1, IsEnabled = mappingEnabled,
                        ProviderId = seed.OpenAiProviderId,
                        ModelProviderTypeAssociationId = associationEnabled ? seed.OpenAiAssociationId : seed.DisabledAssociationId,
                        ProviderModelId = associationEnabled ? ModelMappingSeed.OpenAiModelId : ModelMappingSeed.DisabledModelId
                    },
                    new ModelProviderMapping
                    {
                        ModelAlias = "Route", RoutingPriority = 20,
                        ProviderId = seed.SecondOpenAiProviderId,
                        ModelProviderTypeAssociationId = seed.OpenAiAssociationId,
                        ProviderModelId = ModelMappingSeed.OpenAiModelId
                    });
                context.SaveChanges();
            });

            var repository = new ModelProviderMappingRepository(CreateDbContextFactory(), _logger);
            var reader = new ModelProviderMappingReader(repository);
            var candidates = await reader.GetMappingsByModelAliasAsync("ROUTE");
            Assert.Equal(new[] { "route", "Route" }, candidates.Select(m => m.ModelAlias));
            Assert.Equal(candidates[0].Id, (await repository.GetByModelNameAsync("route"))!.Id);
            Assert.Null(await repository.GetByModelNameAsync("ROUTE"));

            var selected = await reader.GetMappingByModelAliasAsync("route");
            Assert.Equal(candidates[1].Id, selected!.Id);
            selected.IsEnabled = false;
            Assert.True(await repository.UpdateAsync(selected));

            Assert.Null(await reader.GetMappingByModelAliasAsync("route"));
            Assert.Equal(2, (await reader.GetMappingsByModelAliasAsync("route")).Count);
        }

        [Fact]
        public async Task LegacyValidationChecksEveryAliasOwnerAndTheActualUpdateTarget()
        {
            var repository = new Mock<IModelProviderMappingRepository>(MockBehavior.Strict);
            var mapping = new ModelProviderMapping { Id = 5, ModelAlias = "shared", ProviderId = 3, ModelProviderTypeAssociationId = 7 };
            repository.Setup(repo => repo.GetAliasAssignmentsForWriteAsync("shared", default))
                .ReturnsAsync([(1, 1, 10), (2, 2, 11)]);
            repository.Setup(repo => repo.GetCanonicalModelIdForAssociationAsync(7, default)).ReturnsAsync(10);
            repository.Setup(repo => repo.GetByIdAsync(5, default)).ReturnsAsync(mapping);
#pragma warning disable CS0618 // Exercise the compatibility contract directly.
            var service = new ModelProviderMappingService(NullLogger<ModelProviderMappingService>.Instance,
                repository.Object, Mock.Of<IProviderRepository>());
#pragma warning restore CS0618
            Assert.Contains("canonical", (await service.ValidateAndCreateMappingAsync(mapping)).errorMessage);
            Assert.Contains("canonical", (await service.ValidateAndUpdateMappingAsync(5, mapping)).errorMessage);
            Assert.Contains("target", (await service.ValidateAndUpdateMappingAsync(6, mapping)).errorMessage);
        }

        [Fact]
        public async Task GetByIdAsync_ShouldReturnMappingWithModelCapabilities()
        {
            // Arrange
            int mappingId = 0;
            
            SeedData(context =>
            {
                // Add provider first
                var provider = new Provider
                {
                    ProviderName = "Test Provider",
                    ProviderType = ProviderType.OpenAI,
                    BaseUrl = "https://api.openai.com/v1",
                    IsEnabled = true
                };
                context.Providers.Add(provider);
                context.SaveChanges();
                
                // Create a complete model with author, series, and capabilities
                var model = ModelTestHelper.CreateCompleteTestModel(
                    modelName: $"model-no-chat-{Guid.NewGuid()}",
                    supportsChat: false,
                    maxTokens: 4096);
                
                // Add the author, series and model to the context
                context.ModelAuthors.Add(model.Series.Author);
                context.ModelSeries.Add(model.Series);
                context.Models.Add(model);
                context.SaveChanges();
                
                // Create ModelProviderTypeAssociation
                var association = new ModelProviderTypeAssociation
                {
                    ModelId = model.Id,
                    Identifier = "gpt-3.5",
                    Provider = ProviderType.OpenAI,
                    IsEnabled = true,
                    IsPrimary = true
                };
                context.ModelProviderTypeAssociations.Add(association);
                context.SaveChanges();
                
                // Add mapping with FK references
                var mapping = new ModelProviderMapping
                {
                    ModelAlias = "test-mapping",
                    ModelProviderTypeAssociationId = association.Id,
                    ProviderModelId = "gpt-3.5",
                    ProviderId = provider.Id,
                    IsEnabled = true
                };
                context.ModelProviderMappings.Add(mapping);
                context.SaveChanges();
                
                mappingId = mapping.Id;
            });

            var repository = new ModelProviderMappingRepository(CreateDbContextFactory(), _logger);

            // Act
            var mapping = await repository.GetByIdAsync(mappingId);

            // Assert
            Assert.NotNull(mapping);
            Assert.NotNull(mapping.ModelProviderTypeAssociation?.Model);
            Assert.False(mapping.ModelProviderTypeAssociation?.Model?.SupportsChat ?? true);
            Assert.Equal(4096, mapping.ModelProviderTypeAssociation?.Model?.MaxInputTokens);
        }

        [Fact]
        public async Task GetByIdAsync_AfterAssociationModelChange_ReturnsUpdatedCapabilities()
        {
            // Arrange
            int mappingId = 0;
            int modelWithChatId = 0;
            var testId = Guid.NewGuid();
            
            SeedData(context =>
            {
                // Add provider
                var provider = new Provider
                {
                    ProviderName = "Test Provider",
                    ProviderType = ProviderType.OpenAI,
                    BaseUrl = "https://api.openai.com/v1",
                    IsEnabled = true
                };
                context.Providers.Add(provider);
                context.SaveChanges();
                
                // Add model series
                var series = new ModelSeries
                {
                    Name = $"Test Series {testId}",
                    Author = new ModelAuthor { Name = $"Test Author {testId}" }
                };
                context.ModelSeries.Add(series);
                context.SaveChanges();
                
                // Create models with different capabilities
                
                // Add models with FK references
                var modelNoChat = new Model
                {
                    Name = $"model-no-chat-{testId}",
                    Series = series,
                    SupportsChat = false,
                    MaxInputTokens = 4096,
                    MaxOutputTokens = 2048
                };
                context.Models.Add(modelNoChat);
                
                var modelWithChat = new Model
                {
                    Name = $"model-with-chat-{testId}",
                    Series = series,
                    SupportsChat = true,
                    SupportsVision = true,
                    SupportsStreaming = true,
                    MaxInputTokens = 8192,
                    MaxOutputTokens = 4096
                };
                context.Models.Add(modelWithChat);
                context.SaveChanges();
                
                // Create ModelProviderTypeAssociation for the model
                var association = new ModelProviderTypeAssociation
                {
                    ModelId = modelNoChat.Id,
                    Identifier = "gpt-3.5",
                    Provider = ProviderType.OpenAI,
                    IsEnabled = true,
                    IsPrimary = true
                };
                context.ModelProviderTypeAssociations.Add(association);
                context.SaveChanges();
                
                // Add mapping with FK references
                var mapping = new ModelProviderMapping
                {
                    ModelAlias = "test-mapping",
                    ModelProviderTypeAssociationId = association.Id,
                    ProviderModelId = "gpt-3.5",
                    ProviderId = provider.Id,
                    IsEnabled = true
                };
                context.ModelProviderMappings.Add(mapping);
                context.SaveChanges();
                
                mappingId = mapping.Id;
                modelWithChatId = modelWithChat.Id;
            });

            var repository = new ModelProviderMappingRepository(CreateDbContextFactory(), _logger);

            // Get initial mapping
            var mapping = await repository.GetByIdAsync(mappingId);
            Assert.NotNull(mapping);
            Assert.False(mapping.ModelProviderTypeAssociation?.Model?.SupportsChat ?? false); // Initially false

            await using (var updateContext = CreateContext())
            {
                var association = await updateContext.ModelProviderTypeAssociations
                    .SingleAsync(item => item.Id == mapping.ModelProviderTypeAssociationId);
                association.ModelId = modelWithChatId;
                await updateContext.SaveChangesAsync();
            }

            var updated = await repository.GetByIdAsync(mappingId);
            Assert.NotNull(updated);
            Assert.NotNull(updated.ModelProviderTypeAssociation);
            Assert.Equal(modelWithChatId, updated.ModelProviderTypeAssociation.ModelId);
            Assert.True(updated.ModelProviderTypeAssociation.Model.SupportsChat);
            Assert.True(updated.ModelProviderTypeAssociation.Model.SupportsVision);
        }

        [Fact]
        public async Task GetByIdAsync_Should_Return_Mapping_With_Model_Properties()
        {
            // Arrange
            int mappingId = 0;
            
            SeedData(context =>
            {
                // Add provider
                var provider = new Provider
                {
                    ProviderName = "Test Provider",
                    ProviderType = ProviderType.OpenAI,
                    BaseUrl = "https://api.openai.com/v1",
                    IsEnabled = true
                };
                context.Providers.Add(provider);
                context.SaveChanges();
                
                // Create a complete model with author, series, and capabilities
                var model = ModelTestHelper.CreateCompleteTestModel(
                    modelName: $"model-override-test-{Guid.NewGuid()}",
                    supportsChat: false,
                    maxTokens: 4096);
                
                // Add the author, series and model to the context
                context.ModelAuthors.Add(model.Series.Author);
                context.ModelSeries.Add(model.Series);
                context.Models.Add(model);
                context.SaveChanges();
                
                // Create ModelProviderTypeAssociation
                var association = new ModelProviderTypeAssociation
                {
                    ModelId = model.Id,
                    Identifier = "test",
                    Provider = ProviderType.OpenAI,
                    IsEnabled = true,
                    IsPrimary = true
                };
                context.ModelProviderTypeAssociations.Add(association);
                context.SaveChanges();
                
                // Add mapping
                var mapping = new ModelProviderMapping
                {
                    ModelAlias = "override-test",
                    ModelProviderTypeAssociationId = association.Id,
                    ProviderModelId = "test",
                    ProviderId = provider.Id,
                    IsEnabled = true
                };
                context.ModelProviderMappings.Add(mapping);
                context.SaveChanges();
                
                mappingId = mapping.Id;
            });

            var repository = new ModelProviderMappingRepository(CreateDbContextFactory(), _logger);

            // Act
            var mapping = await repository.GetByIdAsync(mappingId);

            // Assert
            Assert.NotNull(mapping);
            Assert.NotNull(mapping.ModelProviderTypeAssociation);
            Assert.NotNull(mapping.ModelProviderTypeAssociation.Model);
            Assert.Equal(4096, mapping.ModelProviderTypeAssociation.Model.MaxInputTokens);
        }
    }
}
