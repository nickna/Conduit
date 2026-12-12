using ConduitLLM.Configuration.Entities;

using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.Tests.Admin.Services;

public partial class AdminVirtualKeyServiceTests
{
    [Fact]
    public async Task GetVirtualKeysPageAsync_WithoutFilter_ReadsOnlyRequestedPageAcrossGroups()
    {
        using var source = new CancellationTokenSource();
        var keys = new List<VirtualKey>
        {
            new() { Id = 3, KeyName = "Key3", VirtualKeyGroupId = 1 },
            new() { Id = 4, KeyName = "Key4", VirtualKeyGroupId = 2 }
        };
        _mockVirtualKeyRepository.Setup(repo => repo.GetPaginatedAsync(2, 2, source.Token))
            .ReturnsAsync((keys, 17));

        var (items, total) = await _service.GetVirtualKeysPageAsync(2, 2, null, source.Token);

        Assert.Equal(17, total);
        Assert.Equal(new[] { 3, 4 }, items.Select(key => key.Id));
        Assert.Equal(new[] { 1, 2 }, items.Select(key => key.VirtualKeyGroupId));
        _mockVirtualKeyRepository.Verify(repo => repo.GetPaginatedAsync(2, 2, source.Token), Times.Once);
        _mockVirtualKeyRepository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetVirtualKeysPageAsync_WithFilter_PassesGroupAndCancellationToRepository()
    {
        using var source = new CancellationTokenSource();
        var keys = new List<VirtualKey> { new() { Id = 11, KeyName = "Key11", VirtualKeyGroupId = 7 } };
        _mockVirtualKeyRepository.Setup(repo => repo.GetByVirtualKeyGroupIdPaginatedAsync(7, 3, 5, source.Token))
            .ReturnsAsync((keys, 11));

        var (items, total) = await _service.GetVirtualKeysPageAsync(3, 5, 7, source.Token);

        Assert.Equal(11, total);
        Assert.Equal(7, Assert.Single(items).VirtualKeyGroupId);
        _mockVirtualKeyRepository.Verify(repo => repo.GetByVirtualKeyGroupIdPaginatedAsync(
            7, 3, 5, source.Token), Times.Once);
        _mockVirtualKeyRepository.VerifyNoOtherCalls();
        _mockLogger.Verify(logger => logger.Log(
            LogLevel.Debug,
            It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((value, type) => value.ToString()!.Contains("Listing virtual keys for group 7")),
            It.IsAny<Exception>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }
}
