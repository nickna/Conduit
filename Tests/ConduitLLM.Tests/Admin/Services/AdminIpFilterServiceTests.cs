using ConduitLLM.Admin.Serialization;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.Constants;
using ConduitLLM.Configuration.DTOs.IpFilter;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Tests.TestHelpers;

using AwesomeAssertions;

using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Events;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Moq;

using Xunit.Abstractions;

namespace ConduitLLM.Tests.Admin.Services
{
    [Trait("Category", "Unit")]
    [Trait("Component", "Service")]
    public class AdminIpFilterServiceTests
    {
        private readonly Mock<IIpFilterRepository> _mockIpFilterRepo;
        private readonly Mock<IGlobalSettingRepository> _mockGlobalSettingRepo;
        private readonly Mock<IOptionsMonitor<IpFilterOptions>> _mockOptions;
        private readonly Mock<ILogger<AdminIpFilterService>> _mockLogger;
        private readonly Mock<IEventBus> _mockEventBus;
        private readonly AdminIpFilterService _service;
        private readonly ITestOutputHelper _output;

        public AdminIpFilterServiceTests(ITestOutputHelper output)
        {
            _output = output;
            _mockIpFilterRepo = new Mock<IIpFilterRepository>();
            _mockGlobalSettingRepo = new Mock<IGlobalSettingRepository>();
            _mockOptions = new Mock<IOptionsMonitor<IpFilterOptions>>();
            _mockLogger = new Mock<ILogger<AdminIpFilterService>>();
            _mockEventBus = new Mock<IEventBus>();

            _mockOptions.Setup(o => o.CurrentValue).Returns(new IpFilterOptions
            {
                Enabled = false,
                DefaultAllow = true,
                BypassForAdminUi = true,
                ExcludedEndpoints = new List<string> { "/api/v1/health" }
            });

            _service = new AdminIpFilterService(
                _mockIpFilterRepo.Object,
                _mockGlobalSettingRepo.Object,
                _mockOptions.Object,
                _mockLogger.Object,
                _mockEventBus.Object);
        }

        #region CreateFilterAsync Tests

        [Fact]
        public async Task CreateFilterAsync_ValidFilter_LogsInformationAndReturnsSuccess()
        {
            // Arrange
            var createDto = new CreateIpFilterDto
            {
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1",
                Description = "Test block",
                IsEnabled = true
            };

            var createdEntity = new IpFilterEntity
            {
                Id = 1,
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1",
                Description = "Test block",
                IsEnabled = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            _mockIpFilterRepo.Setup(r => r.AddAsync(It.IsAny<IpFilterEntity>(), default))
                .ReturnsAsync(createdEntity);

            // Act
            var (success, error, filter) = await _service.CreateFilterAsync(createDto);

            // Assert
            success.Should().BeTrue();
            error.Should().BeNull();
            filter.Should().NotBeNull();
            filter!.Id.Should().Be(1);

            _mockLogger.Verify(
                x => x.Log(
                    LogLevel.Information,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((o, t) => o.ToString()!.Contains("IP filter created")),
                    null,
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()),
                Times.Once);
        }

        [Fact]
        public async Task CreateFilterAsync_InvalidIp_ReturnsFailure()
        {
            // Arrange
            var createDto = new CreateIpFilterDto
            {
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "not-an-ip",
                IsEnabled = true
            };

            // Act
            var (success, error, filter) = await _service.CreateFilterAsync(createDto);

            // Assert
            success.Should().BeFalse();
            error.Should().Contain("Invalid IP address");
            filter.Should().BeNull();
        }

        [Theory]
        [InlineData("Blacklist")]
        [InlineData("WHITELIST")]
        [InlineData("allow")]
        public async Task CreateFilterAsync_UnsupportedFilterType_RejectsBeforePersisting(string filterType)
        {
            // Arrange
            var createDto = new CreateIpFilterDto
            {
                FilterType = filterType,
                IpAddressOrCidr = "10.0.0.1",
                IsEnabled = true
            };

            _mockIpFilterRepo.Setup(r => r.AddAsync(It.IsAny<IpFilterEntity>(), default))
                .ReturnsAsync(new IpFilterEntity { Id = 1, FilterType = filterType, IpAddressOrCidr = "10.0.0.1" });

            // Act
            var (success, error, filter) = await _service.CreateFilterAsync(createDto);

            // Assert
            success.Should().BeFalse("unsupported filter type must be rejected");
            error.Should().Be("Filter type must be exactly 'whitelist' or 'blacklist'");
            error.Should().Contain("blacklist");
            filter.Should().BeNull();
            _mockIpFilterRepo.Verify(r => r.AddAsync(It.IsAny<IpFilterEntity>(), default), Times.Never);
            _mockEventBus.Verify(
                e => e.PublishAsync(It.IsAny<IpFilterChanged>(), default),
                Times.Never);
        }

        [Fact]
        public async Task CreateFilterAsync_UnsupportedFilterTypeForVirtualKey_RejectsBeforePersisting()
        {
            // Per-key rules use the same create path as global rules.
            var createDto = new CreateIpFilterDto
            {
                FilterType = "Blacklist",
                IpAddressOrCidr = "10.0.0.1",
                VirtualKeyId = 5,
                IsEnabled = true
            };

            var (success, error, filter) = await _service.CreateFilterAsync(createDto);

            success.Should().BeFalse();
            error.Should().Be("Filter type must be exactly 'whitelist' or 'blacklist'");
            filter.Should().BeNull();
            _mockIpFilterRepo.Verify(r => r.AddAsync(It.IsAny<IpFilterEntity>(), default), Times.Never);
            _mockEventBus.Verify(e => e.PublishAsync(It.IsAny<IpFilterChanged>(), default), Times.Never);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public async Task PatchFilterAsync_EmptyFilterType_ReportsAcceptedValues(string? filterType)
        {
            var existingEntity = new IpFilterEntity
            {
                Id = 1,
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1",
                IsEnabled = true
            };
            _mockIpFilterRepo.Setup(r => r.GetByIdAsync(1, default)).ReturnsAsync(existingEntity);

            using var patchDocument = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(
                new Dictionary<string, string?> { ["filterType"] = filterType }));
            var patch = MergePatch<UpdateIpFilterDto>.Parse(
                patchDocument.RootElement,
                ConduitLLM.Admin.Serialization.AdminJsonOptions.Create());

            var (success, error) = await _service.PatchFilterAsync(1, patch);

            success.Should().BeFalse();
            error.Should().Be("Filter type must be exactly 'whitelist' or 'blacklist'");
            _mockIpFilterRepo.Verify(r => r.UpdateAsync(It.IsAny<IpFilterEntity>(), default), Times.Never);
        }

        [Fact]
        public async Task PatchFilterAsync_UnsupportedFilterType_RejectsBeforePersisting()
        {
            var existingEntity = new IpFilterEntity
            {
                Id = 1,
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1",
                IsEnabled = true
            };
            _mockIpFilterRepo.Setup(r => r.GetByIdAsync(1, default)).ReturnsAsync(existingEntity);

            using var document = System.Text.Json.JsonDocument.Parse("""{"filterType":"Blacklist"}""");
            var patch = MergePatch<UpdateIpFilterDto>.Parse(document.RootElement, AdminJsonOptions.Create());

            var (success, error) = await _service.PatchFilterAsync(1, patch);

            success.Should().BeFalse("unsupported filter type must be rejected");
            error.Should().Be("Filter type must be exactly 'whitelist' or 'blacklist'");
            existingEntity.FilterType.Should().Be(IpFilterConstants.BLACKLIST);
            _mockIpFilterRepo.Verify(r => r.UpdateAsync(It.IsAny<IpFilterEntity>(), default), Times.Never);
            _mockEventBus.Verify(e => e.PublishAsync(It.IsAny<IpFilterChanged>(), default), Times.Never);
        }

        [Fact]
        public async Task PatchFilterConditionalAsync_UnsupportedFilterType_RejectsWithoutChangingRow()
        {
            var conditionalRepo = new Mock<IIpFilterRepository>();
            var conditional = conditionalRepo.As<IConditionalIpFilterRepository>();
            conditional
                .Setup(r => r.UpdateConditionalAsync(
                    1, It.IsAny<Action<IpFilterEntity>>(), It.IsAny<Func<IpFilterEntity, bool>>(), default))
                .Returns<int, Action<IpFilterEntity>, Func<IpFilterEntity, bool>, CancellationToken>(
                    (_, validate, apply, _) =>
                    {
                        var entity = new IpFilterEntity
                        {
                            Id = 1,
                            FilterType = IpFilterConstants.BLACKLIST,
                            IpAddressOrCidr = "10.0.0.1",
                            IsEnabled = true
                        };
                        validate(entity);
                        apply(entity);
                        return Task.FromResult<IpFilterEntity?>(entity);
                    });
            var service = new AdminIpFilterService(
                conditionalRepo.Object,
                _mockGlobalSettingRepo.Object,
                _mockOptions.Object,
                _mockLogger.Object,
                _mockEventBus.Object);

            using var document = System.Text.Json.JsonDocument.Parse("""{"filterType":"allow"}""");
            var patch = MergePatch<UpdateIpFilterDto>.Parse(document.RootElement, AdminJsonOptions.Create());

            var (success, error, filter) = await service.PatchFilterConditionalAsync(
                1, patch, new ConduitLLM.Configuration.Utilities.ResourcePrecondition(new[] { "*" }), default);

            success.Should().BeFalse();
            error.Should().Be("Filter type must be exactly 'whitelist' or 'blacklist'");
            filter.Should().BeNull();
            _mockEventBus.Verify(e => e.PublishAsync(It.IsAny<IpFilterChanged>(), default), Times.Never);
        }

        [Fact]
        public async Task CreateFilterAsync_RepositoryThrows_LogsErrorAndReturnsFailure()
        {
            // Arrange
            var createDto = new CreateIpFilterDto
            {
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1",
                IsEnabled = true
            };

            _mockIpFilterRepo.Setup(r => r.AddAsync(It.IsAny<IpFilterEntity>(), default))
                .ThrowsAsync(new Exception("Database error"));

            // Act
            var (success, error, filter) = await _service.CreateFilterAsync(createDto);

            // Assert
            success.Should().BeFalse();
            error.Should().Be("An unexpected error occurred");

            _mockLogger.Verify(
                x => x.Log(
                    LogLevel.Error,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((o, t) => o.ToString()!.Contains("Error creating IP filter")),
                    It.IsAny<Exception>(),
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()),
                Times.Once);
        }

        #endregion

        #region UpdateFilterAsync Tests

        [Fact]
        public async Task UpdateFilterAsync_WithChanges_LogsInformationAndReturnsSuccess()
        {
            // Arrange
            var existingEntity = new IpFilterEntity
            {
                Id = 1,
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1",
                Description = "Old desc",
                IsEnabled = true
            };

            _mockIpFilterRepo.Setup(r => r.GetByIdAsync(1, default))
                .ReturnsAsync(existingEntity);
            _mockIpFilterRepo.Setup(r => r.UpdateAsync(It.IsAny<IpFilterEntity>(), default))
                .ReturnsAsync(true);

            var updateDto = new UpdateIpFilterDto
            {
                Id = 1,
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1",
                Description = "New desc",
                IsEnabled = false
            };

            // Act
            var (success, error) = await _service.UpdateFilterAsync(updateDto);

            // Assert
            success.Should().BeTrue();
            error.Should().BeNull();

            _mockLogger.Verify(
                x => x.Log(
                    LogLevel.Information,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((o, t) => o.ToString()!.Contains("IP filter updated")),
                    null,
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()),
                Times.Once);
        }

        [Fact]
        public async Task UpdateFilterAsync_NoChanges_SkipsUpdateAndDoesNotLogInfo()
        {
            // Arrange
            var existingEntity = new IpFilterEntity
            {
                Id = 1,
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1",
                Description = "Same desc",
                IsEnabled = true
            };

            _mockIpFilterRepo.Setup(r => r.GetByIdAsync(1, default))
                .ReturnsAsync(existingEntity);

            var updateDto = new UpdateIpFilterDto
            {
                Id = 1,
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1",
                Description = "Same desc",
                IsEnabled = true
            };

            // Act
            var (success, error) = await _service.UpdateFilterAsync(updateDto);

            // Assert
            success.Should().BeTrue();
            _mockIpFilterRepo.Verify(r => r.UpdateAsync(It.IsAny<IpFilterEntity>(), default), Times.Never);
        }

        [Fact]
        public async Task UpdateFilterAsync_NotFound_ReturnsFailure()
        {
            // Arrange
            _mockIpFilterRepo.Setup(r => r.GetByIdAsync(99, default))
                .ReturnsAsync((IpFilterEntity)null!);

            var updateDto = new UpdateIpFilterDto
            {
                Id = 99,
                IpAddressOrCidr = "10.0.0.1"
            };

            // Act
            var (success, error) = await _service.UpdateFilterAsync(updateDto);

            // Assert
            success.Should().BeFalse();
            error.Should().Contain("not found");
        }

        [Fact]
        public async Task UpdateFilterAsync_RepositoryFails_LogsWarningAndReturnsFailure()
        {
            // Arrange
            var existingEntity = new IpFilterEntity
            {
                Id = 1,
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1",
                IsEnabled = true
            };

            _mockIpFilterRepo.Setup(r => r.GetByIdAsync(1, default))
                .ReturnsAsync(existingEntity);
            _mockIpFilterRepo.Setup(r => r.UpdateAsync(It.IsAny<IpFilterEntity>(), default))
                .ReturnsAsync(false);

            var updateDto = new UpdateIpFilterDto
            {
                Id = 1,
                FilterType = IpFilterConstants.WHITELIST, // Changed
                IpAddressOrCidr = "10.0.0.1",
                IsEnabled = true
            };

            // Act
            var (success, error) = await _service.UpdateFilterAsync(updateDto);

            // Assert
            success.Should().BeFalse();
            error.Should().Contain("Failed to update");

            _mockLogger.Verify(
                x => x.Log(
                    LogLevel.Warning,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((o, t) => o.ToString()!.Contains("Failed to update IP filter")),
                    null,
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()),
                Times.Once);
        }

        #endregion

        #region DeleteFilterAsync Tests

        [Fact]
        public async Task DeleteFilterAsync_ExistingFilter_LogsInformationAndReturnsSuccess()
        {
            // Arrange
            var existingEntity = new IpFilterEntity
            {
                Id = 1,
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1"
            };

            _mockIpFilterRepo.Setup(r => r.GetByIdAsync(1, default))
                .ReturnsAsync(existingEntity);
            _mockIpFilterRepo.Setup(r => r.DeleteAsync(1, default))
                .ReturnsAsync(true);

            // Act
            var (success, error) = await _service.DeleteFilterAsync(1);

            // Assert
            success.Should().BeTrue();

            _mockLogger.Verify(
                x => x.Log(
                    LogLevel.Information,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((o, t) => o.ToString()!.Contains("IP filter deleted")),
                    null,
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()),
                Times.Once);
        }

        [Fact]
        public async Task DeleteFilterAsync_NotFound_ReturnsFailure()
        {
            // Arrange
            _mockIpFilterRepo.Setup(r => r.GetByIdAsync(99, default))
                .ReturnsAsync((IpFilterEntity)null!);

            // Act
            var (success, error) = await _service.DeleteFilterAsync(99);

            // Assert
            success.Should().BeFalse();
            error.Should().Contain("not found");
        }

        [Fact]
        public async Task DeleteFilterAsync_RepositoryFails_LogsWarningAndReturnsFailure()
        {
            // Arrange
            var existingEntity = new IpFilterEntity
            {
                Id = 1,
                FilterType = IpFilterConstants.BLACKLIST,
                IpAddressOrCidr = "10.0.0.1"
            };

            _mockIpFilterRepo.Setup(r => r.GetByIdAsync(1, default))
                .ReturnsAsync(existingEntity);
            _mockIpFilterRepo.Setup(r => r.DeleteAsync(1, default))
                .ReturnsAsync(false);

            // Act
            var (success, error) = await _service.DeleteFilterAsync(1);

            // Assert
            success.Should().BeFalse();
            error.Should().Contain("Failed to delete");

            _mockLogger.Verify(
                x => x.Log(
                    LogLevel.Warning,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((o, t) => o.ToString()!.Contains("Failed to delete IP filter")),
                    null,
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()),
                Times.Once);
        }

        #endregion

        #region UpdateIpFilterSettingsAsync Tests

        [Fact]
        public async Task UpdateIpFilterSettingsAsync_ValidSettings_LogsInformationAndReturnsSuccess()
        {
            // Arrange
            var settings = new IpFilterSettingsDto
            {
                IsEnabled = true,
                DefaultAllow = false,
                BypassForAdminUi = true,
                ExcludedEndpoints = new List<string> { "/health" }
            };

            // Act
            var (success, error) = await _service.UpdateIpFilterSettingsAsync(settings);

            // Assert
            success.Should().BeTrue();

            _mockLogger.Verify(
                x => x.Log(
                    LogLevel.Information,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((o, t) => o.ToString()!.Contains("IP filter settings updated successfully")),
                    null,
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()),
                Times.Once);

            _mockGlobalSettingRepo.Verify(r => r.UpsertManyAsync(
                It.Is<IReadOnlyList<GlobalSettingWrite>>(writes =>
                    writes.Count == 4 &&
                    writes.Any(item => item.Key == "IpFilter:Enabled" && item.Value == "True") &&
                    writes.Any(item => item.Key == "IpFilter:DefaultAllow" && item.Value == "False") &&
                    writes.Any(item => item.Key == "IpFilter:BypassForAdminUi" && item.Value == "True") &&
                    writes.Any(item => item.Key == "IpFilter:ExcludedEndpoints" && item.Value == "[\"/health\"]")),
                default), Times.Once);
        }

        [Fact]
        public async Task UpdateIpFilterSettingsAsync_PairedNotifications_ShareOneReloadPerCommit()
        {
            var notifications = new List<GlobalSettingChanged>();
            _mockEventBus.Setup(bus => bus.PublishAsync(It.IsAny<GlobalSettingChanged>(), It.IsAny<CancellationToken>()))
                .Callback<GlobalSettingChanged, CancellationToken>((message, _) => notifications.Add(message))
                .Returns(Task.CompletedTask);

            Assert.True((await _service.UpdateIpFilterSettingsAsync(new() { IsEnabled = true })).Success);
            Assert.True((await _service.UpdateIpFilterSettingsAsync(new() { IsEnabled = false })).Success);

            Assert.Equal(4, notifications.Count);
            Assert.Equal(4, notifications.Select(message => message.EventId).Distinct().Count());
            Assert.NotEqual(notifications[0].ReloadRequestId, notifications[2].ReloadRequestId);
            foreach (var pair in notifications.Chunk(2))
            {
                Assert.Equal(["IpFilter:Enabled", "IpFilter:DefaultAllow"], pair.Select(message => message.SettingKey));
                Assert.Equal(pair[0].ReloadRequestId, pair[1].ReloadRequestId);
            }
        }

        [Fact]
        public async Task UpdateIpFilterSettingsAsync_CommitFails_NoInvalidationPublished()
        {
            _mockGlobalSettingRepo.Setup(r => r.UpsertManyAsync(It.IsAny<IReadOnlyList<GlobalSettingWrite>>(), default))
                .ThrowsAsync(new InvalidOperationException("DB unavailable"));

            var (success, error) = await _service.UpdateIpFilterSettingsAsync(new IpFilterSettingsDto());

            success.Should().BeFalse();
            error.Should().NotBeNullOrEmpty();
            _mockEventBus.VerifyNoOtherCalls();
        }

        #endregion

        #region Read Tests

        [Fact]
        public async Task GetEnabledAndByIdFilters_RepositoryThrows_PropagatesFailure()
        {
            _mockIpFilterRepo.Setup(r => r.GetEnabledAsync(default))
                .ThrowsAsync(new InvalidOperationException("DB error"));
            _mockIpFilterRepo.Setup(r => r.GetByIdAsync(1, default))
                .ThrowsAsync(new InvalidOperationException("DB error"));

            var enabled = await Assert.ThrowsAsync<IpFilterLookupException>(() => _service.GetEnabledFiltersAsync());
            var byId = await Assert.ThrowsAsync<IpFilterLookupException>(() => _service.GetFilterByIdAsync(1));

            enabled.InnerException.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("DB error");
            byId.InnerException.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("DB error");
        }

        [Fact]
        public async Task GetAllFiltersAsync_RepositoryCancels_PropagatesCancellation()
        {
            var cancellation = new OperationCanceledException();
            _mockIpFilterRepo.Setup(r => r.ListAsync(default)).ThrowsAsync(cancellation);

            var exception = await Assert.ThrowsAsync<OperationCanceledException>(() => _service.GetAllFiltersAsync());

            Assert.Same(cancellation, exception);
        }

        #endregion

        #region GetIpFilterSettingsAsync Tests

        [Fact]
        public async Task GetIpFilterSettingsAsync_NoDbSettings_FallsBackToOptions()
        {
            _mockGlobalSettingRepo.Setup(r => r.GetValuesByKeysAsync(It.IsAny<IReadOnlyList<string>>(), default))
                .ReturnsAsync(new Dictionary<string, string>());

            var settings = await _service.GetIpFilterSettingsAsync();

            settings.IsEnabled.Should().BeFalse();
            settings.DefaultAllow.Should().BeTrue();
            settings.BypassForAdminUi.Should().BeTrue();
            settings.ExcludedEndpoints.Should().Equal("/api/v1/health");
        }

        [Fact]
        public async Task GetIpFilterSettingsAsync_StoredPolicy_ReadsOnlyPolicyKeysInOneCall()
        {
            var policy = new Dictionary<string, string>
            {
                ["IpFilter:Enabled"] = "true",
                ["IpFilter:DefaultAllow"] = "false",
                ["IpFilter:BypassForAdminUi"] = "false",
                ["IpFilter:ExcludedEndpoints"] = "[\"/health\"]"
            };
            _mockGlobalSettingRepo.Setup(r => r.GetValuesByKeysAsync(It.IsAny<IReadOnlyList<string>>(), default))
                .ReturnsAsync(policy);

            var settings = await _service.GetIpFilterSettingsAsync();

            settings.IsEnabled.Should().BeTrue();
            settings.DefaultAllow.Should().BeFalse();
            settings.BypassForAdminUi.Should().BeFalse();
            settings.ExcludedEndpoints.Should().Equal("/health");
            _mockGlobalSettingRepo.Verify(r => r.GetValuesByKeysAsync(
                It.Is<IReadOnlyList<string>>(keys => keys.Count == policy.Count && policy.Keys.All(key => keys.Contains(key))),
                default), Times.Once);
            _mockGlobalSettingRepo.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task IsIpAllowedAsync_PartialPolicy_EnforcesStoredDefaultWithSingleSettingsRead()
        {
            _mockOptions.Setup(o => o.CurrentValue).Returns(new IpFilterOptions { Enabled = true, DefaultAllow = true });
            _mockGlobalSettingRepo.Setup(r => r.GetValuesByKeysAsync(It.IsAny<IReadOnlyList<string>>(), default))
                .ReturnsAsync(new Dictionary<string, string> { ["IpFilter:DefaultAllow"] = "false" });
            _mockIpFilterRepo.Setup(r => r.GetEnabledAsync(default)).ReturnsAsync(Array.Empty<IpFilterEntity>());

            (await _service.IsIpAllowedAsync("192.0.2.1")).Should().BeFalse();

            _mockGlobalSettingRepo.Verify(r => r.GetValuesByKeysAsync(It.IsAny<IReadOnlyList<string>>(), default), Times.Once);
            _mockGlobalSettingRepo.VerifyNoOtherCalls();
            _mockIpFilterRepo.Verify(r => r.GetEnabledAsync(default), Times.Once);
        }

        [Fact]
        public async Task GetIpFilterSettingsAsync_RepositoryThrows_SurfacesFailureAndPreservesEnforcementFallback()
        {
            _mockGlobalSettingRepo.Setup(r => r.GetValuesByKeysAsync(It.IsAny<IReadOnlyList<string>>(), default))
                .ThrowsAsync(new InvalidOperationException("DB error"));

            await Assert.ThrowsAsync<InvalidOperationException>(() => _service.GetIpFilterSettingsAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CheckIpAddressAsync("192.0.2.1"));
            (await _service.IsIpAllowedAsync("192.0.2.1")).Should().BeTrue();

            _mockLogger.Verify(
                x => x.Log(
                    LogLevel.Error,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((o, t) => o.ToString()!.Contains("Error getting IP filter settings")),
                    It.IsAny<Exception>(),
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()),
                Times.Once);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CheckIpAddressAsync_RulesUnavailable_OnlyEnforcementUsesDefault(bool defaultAllow)
        {
            _mockGlobalSettingRepo.Setup(r => r.GetValuesByKeysAsync(It.IsAny<IReadOnlyList<string>>(), default))
                .ReturnsAsync(new Dictionary<string, string>());
            _mockOptions.Setup(o => o.CurrentValue).Returns(new IpFilterOptions { Enabled = true, DefaultAllow = defaultAllow });
            _mockIpFilterRepo.Setup(r => r.GetEnabledAsync(default)).ThrowsAsync(new InvalidOperationException());
            _mockIpFilterRepo.Setup(r => r.ListAsync(default)).ThrowsAsync(new InvalidOperationException());
            _mockIpFilterRepo.Setup(r => r.GetByVirtualKeyIdAsync(2, default)).ThrowsAsync(new InvalidOperationException());

            var all = await Assert.ThrowsAsync<IpFilterLookupException>(() => _service.GetAllFiltersAsync());
            var perKey = await Assert.ThrowsAsync<IpFilterLookupException>(() => _service.GetFiltersByVirtualKeyIdAsync(2));
            Assert.IsType<InvalidOperationException>(all.InnerException);
            Assert.IsType<InvalidOperationException>(perKey.InnerException);
            await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CheckIpAddressAsync("192.0.2.1"));
            (await _service.IsIpAllowedAsync("192.0.2.1")).Should().Be(defaultAllow);
        }

        [Fact]
        public async Task CheckIpAddressAsync_DenyRuleDescriptionWithLineBreaks_IsNotLogged()
        {
            const string marker = "MULTILINE-DESCRIPTION-MARKER";
            const string description = $"internal note\r\n{marker}\nsecond line";
            const string cidr = "10.0.0.0/8";
            _mockOptions.Setup(o => o.CurrentValue).Returns(new IpFilterOptions { Enabled = true, DefaultAllow = true });
            _mockGlobalSettingRepo.Setup(r => r.GetValuesByKeysAsync(It.IsAny<IReadOnlyList<string>>(), default))
                .ReturnsAsync(new Dictionary<string, string>());
            _mockIpFilterRepo.Setup(r => r.GetEnabledAsync(default)).ReturnsAsync(new[]
            {
                new IpFilterEntity
                {
                    Id = 1,
                    FilterType = IpFilterConstants.BLACKLIST,
                    IpAddressOrCidr = cidr,
                    IsEnabled = true,
                    Description = description
                }
            });

            var result = await _service.CheckIpAddressAsync("10.0.0.5");

            result.IsAllowed.Should().BeFalse();
            result.DeniedReason.Should().Contain(description);
            _mockLogger.AssertIpFilterDenial("denied: deny-rule", cidr, marker);
        }

        #endregion
    }
}
