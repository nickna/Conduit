using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;

using Moq;

namespace ConduitLLM.Tests.Admin.Services
{
    /// <summary>
    /// Log operation tests for AnalyticsServiceTests
    /// </summary>
    public partial class AnalyticsServiceTests
    {
        #region GetLogsAsync Tests

        [Fact]
        public async Task GetLogsAsync_ReturnsPagedResults()
        {
            // Arrange
            var testLogs = GenerateTestLogs(25);
            // Return only the first 10 items for page 1, pageSize 10
            var pagedLogs = testLogs.Take(10).ToList();
            _mockRequestLogRepository
                .Setup(x => x.GetByDateRangePaginatedAsync(
                    It.IsAny<DateTime>(), 
                    It.IsAny<DateTime>(), 
                    It.IsAny<int>(), 
                    It.IsAny<int>(), 
                    null, null, null, null, false, default(CancellationToken)))
                .ReturnsAsync((pagedLogs, 25));

            // Act
            var result = await _service.GetLogsAsync(page: 1, pageSize: 10);

            // Assert
            Assert.NotNull(result);
            Assert.Equal(1, result.CurrentPage);
            Assert.Equal(10, result.PageSize);
            Assert.Equal(25, result.TotalCount);
            Assert.Equal(3, result.TotalPages);
            Assert.Equal(10, result.Items.Count);
        }

        [Fact]
        public async Task GetLogsAsync_FiltersById()
        {
            // Arrange
            var testLogs = GenerateTestLogs(10);
            testLogs[3].VirtualKeyId = 999;
            
            _mockRequestLogRepository
                .Setup(x => x.GetByDateRangePaginatedAsync(
                    It.IsAny<DateTime>(), 
                    It.IsAny<DateTime>(), 
                    It.IsAny<int>(), 
                    It.IsAny<int>(), 
                    null, 999, null, null, false, default(CancellationToken)))
                .ReturnsAsync(([testLogs[3]], 1));

            // Act
            var result = await _service.GetLogsAsync(virtualKeyId: 999);

            // Assert
            Assert.Single(result.Items);
            Assert.Equal(999, result.Items.First().VirtualKeyId);
        }

        [Fact]
        public async Task GetLogsAsync_FiltersById_Model()
        {
            // Arrange
            var testLogs = new List<RequestLog>
            {
                new() { Id = 1, ModelName = "gpt-3.5-turbo", VirtualKeyId = 1, Timestamp = DateTime.UtcNow },
                new() { Id = 2, ModelName = "claude-3", VirtualKeyId = 1, Timestamp = DateTime.UtcNow },
                new() { Id = 3, ModelName = "gpt-4-turbo", VirtualKeyId = 1, Timestamp = DateTime.UtcNow },
                new() { Id = 4, ModelName = "gpt-4", VirtualKeyId = 1, Timestamp = DateTime.UtcNow },
                new() { Id = 5, ModelName = "claude-2", VirtualKeyId = 1, Timestamp = DateTime.UtcNow }
            };
            
            _mockRequestLogRepository
                .Setup(x => x.GetByDateRangePaginatedAsync(
                    It.IsAny<DateTime>(), 
                    It.IsAny<DateTime>(), 
                    It.IsAny<int>(), 
                    It.IsAny<int>(), 
                    "gpt-4", null, null, null, false, default(CancellationToken)))
                .ReturnsAsync(([testLogs[2], testLogs[3]], 2));

            // Act
            var result = await _service.GetLogsAsync(model: "gpt-4");

            // Assert
            Assert.Equal(2, result.Items.Count); // Should match both "gpt-4" and "gpt-4-turbo"
            Assert.All(result.Items, item => Assert.Contains("gpt-4", item.ModelName));
        }

        [Theory]
        [InlineData("error", null, 400, 599)]
        [InlineData("success", null, 200, 299)]
        [InlineData(null, 429, 429, 429)]
        public async Task GetLogsAsync_StatusFilterPreservesFilteredTotal(string? group, int? status, int min, int max)
        {
            _mockRequestLogRepository
                .Setup(x => x.GetByDateRangePaginatedAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(),
                    2, 10, null, null, min, max, false, default))
                .ReturnsAsync((GenerateTestLogs(1), 11));
            var page = await _service.GetLogsAsync(2, 10, status: status, statusGroup: group);
            Assert.Equal(11, page.TotalCount);
            Assert.Equal(2, page.TotalPages);
            Assert.Single(page.Items);
        }

        #endregion

        #region GetLogByIdAsync Tests

        [Fact]
        public async Task GetLogByIdAsync_ReturnsLog_WhenExists()
        {
            // Arrange
            var testLog = new RequestLog
            {
                Id = 123,
                VirtualKeyId = 1,
                ModelName = "gpt-4",
                Cost = 0.05m,
                Timestamp = DateTime.UtcNow
            };
            
            _mockRequestLogRepository
                .Setup(x => x.GetByIdAsync(123, It.IsAny<CancellationToken>()))
                .ReturnsAsync(testLog);

            // Act
            var result = await _service.GetLogByIdAsync(123);

            // Assert
            Assert.NotNull(result);
            Assert.Equal(123, result.Id);
            Assert.Equal("gpt-4", result.ModelName);
        }

        [Fact]
        public async Task GetLogByIdAsync_MapsDiagnosticFields()
        {
            // Arrange
            var billedAt = DateTime.UtcNow.AddMinutes(-1);
            var testLog = new RequestLog
            {
                Id = 124,
                VirtualKeyId = 7,
                ModelName = "gpt-4",
                ProviderId = 12,
                ProviderType = "OpenAI",
                ModelProviderMappingId = 34,
                PromptCachingEligible = true,
                PromptCachingPolicyApplied = true,
                CachedReadSavings = 0.004m,
                CacheWritePremium = 0.001m,
                RoutingAffinityUsed = true,
                RoutingDecisionReason = "cache-affinity",
                RoutingFailoverCount = 2,
                CachedInputTokens = 800,
                CachedWriteTokens = 100,
                Cost = 0.05m,
                BillingMethod = RequestBillingMethod.ProviderReportedCost,
                ProviderReportedCostUsd = 0.04m,
                ProviderCostMarkupMultiplier = 1.25m,
                BilledAtUtc = billedAt,
                Timestamp = DateTime.UtcNow
            };

            _mockRequestLogRepository
                .Setup(x => x.GetByIdAsync(124, It.IsAny<CancellationToken>()))
                .ReturnsAsync(testLog);

            // Act
            var result = await _service.GetLogByIdAsync(124);

            // Assert
            Assert.NotNull(result);
            Assert.Equal(12, result.ProviderId);
            Assert.Equal("OpenAI", result.ProviderType);
            Assert.Equal(34, result.ModelProviderMappingId);
            Assert.True(result.PromptCachingEligible);
            Assert.True(result.PromptCachingPolicyApplied);
            Assert.Equal(0.004m, result.CachedReadSavings);
            Assert.Equal(0.001m, result.CacheWritePremium);
            Assert.True(result.RoutingAffinityUsed);
            Assert.Equal("cache-affinity", result.RoutingDecisionReason);
            Assert.Equal(2, result.RoutingFailoverCount);
            Assert.Equal(800, result.CachedInputTokens);
            Assert.Equal(100, result.CachedWriteTokens);
            Assert.Equal(RequestBillingMethod.ProviderReportedCost, result.BillingMethod);
            Assert.Equal(0.04m, result.ProviderReportedCostUsd);
            Assert.Equal(1.25m, result.ProviderCostMarkupMultiplier);
            Assert.Equal(billedAt, result.BilledAtUtc);
        }

        [Fact]
        public async Task GetLogByIdAsync_IgnoresMalformedHistoricalMetadata()
        {
            var testLog = new RequestLog
            {
                Id = 125,
                VirtualKeyId = 7,
                ModelName = "gpt-4",
                Metadata = "{not-json",
                Timestamp = DateTime.UtcNow
            };

            _mockRequestLogRepository
                .Setup(x => x.GetByIdAsync(125, It.IsAny<CancellationToken>()))
                .ReturnsAsync(testLog);

            var result = await _service.GetLogByIdAsync(125);

            Assert.NotNull(result);
            Assert.Null(result.Metadata);
        }

        [Fact]
        public async Task GetLogByIdAsync_ReturnsNull_WhenNotExists()
        {
            // Arrange
            _mockRequestLogRepository
                .Setup(x => x.GetByIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((RequestLog?)null);

            // Act
            var result = await _service.GetLogByIdAsync(999);

            // Assert
            Assert.Null(result);
        }

        #endregion
    }
}
