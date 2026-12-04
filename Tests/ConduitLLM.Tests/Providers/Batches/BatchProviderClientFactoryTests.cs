using System.Net;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Security;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Providers.Batches;
using ConduitLLM.Providers.Extensions;
using ConduitLLM.Providers.Http;

using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace ConduitLLM.Tests.Providers.Batches;

[Trait("Category", "Unit")]
[Trait("Component", "Providers")]
public sealed class BatchProviderClientFactoryTests
{
    private static readonly BatchProviderAccount Account = new(7, ProviderType.OpenAI, 22, 2);

    private static Provider ConfiguredProvider() => new()
    {
        Id = 7, ProviderType = ProviderType.OpenAI, ProviderName = "test", IsEnabled = true,
        BaseUrl = "https://default.example/v1",
        Settings = new() { ["project"] = "project-one" },
        ProviderKeyCredentials =
        [
            new() { Id = 11, ProviderId = 7, ProviderAccountGroup = 2, ApiKey = "primary", IsPrimary = true },
            new() { Id = 22, ProviderId = 7, ProviderAccountGroup = 2, ApiKey = "stored-one", BaseUrl = "https://selected.example/prefix/v1" }
        ]
    };

    [Fact]
    public async Task ScopedFactoryBindsOnlySelectedCredentialAndRefreshesOnNextResolution()
    {
        var provider = ConfiguredProvider();
        var repository = new Mock<IProviderRepository>(MockBehavior.Strict);
        repository.Setup(x => x.GetByIdAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(provider);
        var protector = new Mock<IProviderSecretProtector>(MockBehavior.Strict);
        protector.Setup(x => x.Reveal("stored-one")).Returns("key-one");
        protector.Setup(x => x.Reveal("stored-two")).Returns("key-two");

        var handler = new RecordingHandler();
        var services = new ServiceCollection().AddProviderServices();
        services.AddSingleton(repository.Object);
        services.AddSingleton(protector.Object);
        services.AddHttpClient(ProviderHttpClientNames.Batch).ConfigurePrimaryHttpMessageHandler(() => handler);
        using var root = services.BuildServiceProvider();
        using var scope = root.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<IBatchProviderClientFactory>();
        var first = await factory.CreateAsync(Account);
        var selected = provider.ProviderKeyCredentials.Single(key => key.Id == 22);
        Assert.Equal("stored-one", selected.ApiKey);

        selected.ApiKey = "stored-two";
        provider.Settings!["project"] = "project-two";
        var second = await factory.CreateAsync(Account);
        await first.GetAsync("job");
        await second.GetAsync("job");

        Assert.Equal("stored-two", selected.ApiKey);
        Assert.Collection(handler.Calls,
            call => Assert.Equal(("https://selected.example/prefix/v1/batches/job", "Bearer key-one", "project-one"), call),
            call => Assert.Equal(("https://selected.example/prefix/v1/batches/job", "Bearer key-two", "project-two"), call));
        repository.Verify(x => x.GetByIdAsync(7, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData("missing-provider")]
    [InlineData("disabled-provider")]
    [InlineData("changed-type")]
    [InlineData("removed-key")]
    [InlineData("disabled-key")]
    [InlineData("changed-owner")]
    [InlineData("changed-group")]
    public async Task MissingOrChangedBindingNeverFallsBackToPrimary(string change)
    {
        var provider = ConfiguredProvider();
        var selected = provider.ProviderKeyCredentials.Single(key => key.Id == 22);
        switch (change)
        {
            case "disabled-provider": provider.IsEnabled = false; break;
            case "changed-type": provider.ProviderType = ProviderType.Groq; break;
            case "removed-key": provider.ProviderKeyCredentials.Remove(selected); break;
            case "disabled-key": selected.IsEnabled = false; break;
            case "changed-owner": selected.ProviderId++; break;
            case "changed-group": selected.ProviderAccountGroup++; break;
        }

        var repository = new Mock<IProviderRepository>();
        repository.Setup(x => x.GetByIdAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(change == "missing-provider" ? null : provider);
        var factory = new BatchProviderClientFactory(repository.Object,
            new Mock<IProviderSecretProtector>(MockBehavior.Strict).Object,
            new Mock<IHttpClientFactory>(MockBehavior.Strict).Object);
        await Assert.ThrowsAsync<ConfigurationException>(() => factory.CreateAsync(Account));
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<(string, string, string)> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization!.ToString(),
                request.Headers.GetValues("OpenAI-Project").Single()));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"job"}""") });
        }
    }
}
