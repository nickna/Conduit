using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Events;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ConduitLLM.Tests.Configuration.Services;

public sealed class ProviderCredentialNotificationTests
{
    private readonly Mock<IProviderKeyCredentialRepository> _keys = new();
    private readonly Mock<IEventBus> _events = new();

    private ProviderService CreateService() => new(
        NullLogger<ProviderService>.Instance, Mock.Of<IProviderRepository>(), _keys.Object,
        new ProviderKeyCredentialValidator(Mock.Of<IDbContextFactory<ConduitDbContext>>(),
            NullLogger<ProviderKeyCredentialValidator>.Instance), _events.Object);

    [Fact]
    public async Task UpdateRetryPublishesInvalidationAfterTheEditCommittedAsync()
    {
        var original = new ProviderKeyCredential { Id = 9, ProviderId = 1, KeyName = "original" };
        var edited = new ProviderKeyCredential { Id = 9, ProviderId = 1, KeyName = "edited" };
        _keys.SetupSequence(repo => repo.GetByIdAsync(9, It.IsAny<CancellationToken>()))
            .ReturnsAsync(original).ReturnsAsync(edited);
        _keys.Setup(repo => repo.UpdateAsync(edited, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _events.SetupSequence(bus => bus.PublishAsync(It.IsAny<ProviderKeyCredentialUpdated>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("publish failed")).Returns(Task.CompletedTask);
        var service = CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateKeyCredentialAsync(9, edited));
        Assert.True(await service.UpdateKeyCredentialAsync(9, edited));

        _events.Verify(bus => bus.PublishAsync(It.Is<ProviderKeyCredentialUpdated>(e =>
            e.ProviderId == 1 && e.KeyId == 9 && e.ChangedProperties.Contains("KeyName")), It.IsAny<CancellationToken>()), Times.Once);
        _events.Verify(bus => bus.PublishAsync(It.Is<ProviderKeyCredentialUpdated>(e =>
            e.ProviderId == 1 && e.KeyId == 9 && e.ChangedProperties.Length == 0), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrimaryRetryPublishesInvalidationEvenWhenTheKeyIsAlreadyPrimaryAsync(bool transactional)
    {
        var target = new ProviderKeyCredential { Id = 9, ProviderId = 1 };
        _keys.Setup(repo => repo.GetByIdAsync(9, It.IsAny<CancellationToken>())).ReturnsAsync(target);
        if (transactional)
        {
            _keys.As<IProviderPrimaryKeyStore>()
                .SetupSequence(store => store.SetPrimaryWithPreviousAsync(1, 9, It.IsAny<CancellationToken>()))
                .ReturnsAsync(7).ReturnsAsync(9);
        }
        else
        {
            _keys.SetupSequence(repo => repo.GetPrimaryKeyAsync(1, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ProviderKeyCredential { Id = 7, ProviderId = 1 }).ReturnsAsync(target);
            _keys.Setup(repo => repo.SetPrimaryKeyAsync(1, 9, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        }
        _events.SetupSequence(bus => bus.PublishAsync(It.IsAny<ProviderKeyCredentialPrimaryChanged>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("publish failed")).Returns(Task.CompletedTask);
        var service = CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SetPrimaryKeyAsync(1, 9));
        Assert.True(await service.SetPrimaryKeyAsync(1, 9));

        foreach (var previous in new[] { 7, 9 })
            _events.Verify(bus => bus.PublishAsync(It.Is<ProviderKeyCredentialPrimaryChanged>(e =>
                e.ProviderId == 1 && e.OldPrimaryKeyId == previous && e.NewPrimaryKeyId == 9),
                It.IsAny<CancellationToken>()), Times.Once);
    }
}
