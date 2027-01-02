using System.Net;
using System.Net.Http.Headers;
using System.Text;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.DTOs;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class GlobalSettingsAuditTests
{
    [Fact]
    public async Task Update_AuditLog_OmitsValuesAndDescriptionsButKeepsChangedFieldNames()
    {
        var service = new Mock<IAdminGlobalSettingService>();
        service.SetupSequence(x => x.GetSettingByIdAsync(7))
            .ReturnsAsync(new GlobalSettingDto
            {
                Id = 7,
                Key = "Audit.Test.Key",
                Value = "OLD_VALUE_MARKER",
                Description = "OLD_DESCRIPTION_MARKER"
            })
            .ReturnsAsync(new GlobalSettingDto
            {
                Id = 7,
                Key = "Audit.Test.Key",
                Value = "NEW_VALUE_MARKER",
                Description = "NEW_DESCRIPTION_MARKER"
            });
        service.Setup(x => x.PatchSettingAsync(7, It.IsAny<MergePatch<UpdateGlobalSettingDto>>()))
            .ReturnsAsync(true);
        var logs = new IpFilterTestLogs();

        using var host = AdminEndpointTestHost.Create(services =>
        {
            services.AddSingleton(service.Object);
            services.AddSingleton<ILoggerProvider>(logs);
        }, endpoints => endpoints.MapGlobalSettingsEndpoints());

        using var request = new HttpRequestMessage(HttpMethod.Patch, "/v1/admin/global-settings/7")
        {
            Content = new StringContent(
                "{\"value\":\"NEW_VALUE_MARKER\",\"description\":\"NEW_DESCRIPTION_MARKER\"}",
                Encoding.UTF8,
                "application/merge-patch+json")
        };
        using var response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = logs.Text;
        Assert.Contains("Updated GlobalSetting 7", text);
        Assert.Contains("Audit.Test.Key", text);
        Assert.Contains("Changed: [Value, Description]", text);
        Assert.DoesNotContain("OLD_VALUE_MARKER", text);
        Assert.DoesNotContain("NEW_VALUE_MARKER", text);
        Assert.DoesNotContain("OLD_DESCRIPTION_MARKER", text);
        Assert.DoesNotContain("NEW_DESCRIPTION_MARKER", text);
    }
}
