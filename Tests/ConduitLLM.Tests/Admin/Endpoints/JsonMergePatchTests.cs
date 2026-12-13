using System.Text.Json;
using System.Text;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.DTOs.VirtualKey;

using AwesomeAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class JsonMergePatchTests
{
    private static JsonSerializerOptions Options()
        => AdminJsonOptions.Create();

    private static MergePatch<T> Parse<T>(string json) where T : class
    {
        using var document = JsonDocument.Parse(json);
        return MergePatch<T>.Parse(document.RootElement, Options());
    }

    [Fact]
    public void Parser_PreservesAbsenceClearsNullAndMergesNestedObjects()
    {
        var request = Parse<UpdateProviderRequest>(
            """
            {
              "baseUrl": null,
              "settings": {
                "removed": null,
                "added": "new"
              }
            }
            """);

        request.IsDefined(nameof(UpdateProviderRequest.ProviderName)).Should().BeFalse();
        request.IsDefined(nameof(UpdateProviderRequest.BaseUrl)).Should().BeTrue();

        request.TryGetPatchedProperty(
                nameof(UpdateProviderRequest.BaseUrl),
                "https://old.example",
                out string? baseUrl)
            .Should().BeTrue();
        baseUrl.Should().BeNull();

        request.TryGetPatchedProperty(
                nameof(UpdateProviderRequest.Settings),
                new Dictionary<string, string>
                {
                    ["kept"] = "original",
                    ["removed"] = "old"
                },
                out Dictionary<string, string>? settings)
            .Should().BeTrue();
        settings.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["kept"] = "original",
            ["added"] = "new"
        });
    }

    [Fact]
    public void NestedPatch_ReplacesArraysAndDeletesMembersWithoutChangingTheOriginal()
    {
        var patch = Parse<UpdateVirtualKeyRequestDto>(
            """{"Metadata":{"team":{"remove":null,"labels":["new"]},"drop":null}}""");
        var current = new Dictionary<string, JsonElement>
        {
            ["team"] = JsonSerializer.SerializeToElement(new { remove = true, keep = 1, labels = new[] { "a", "b" } }),
            ["drop"] = JsonSerializer.SerializeToElement("old")
        };

        Assert.True(patch.TryGetPatchedProperty(nameof(UpdateVirtualKeyRequestDto.Metadata), current, out var merged));
        Assert.False(merged.ContainsKey("drop"));
        Assert.False(merged["team"].TryGetProperty("remove", out _));
        Assert.Equal(1, merged["team"].GetProperty("keep").GetInt32());
        Assert.Equal("new", Assert.Single(merged["team"].GetProperty("labels").EnumerateArray()).GetString());
        Assert.Equal(2, current["team"].GetProperty("labels").GetArrayLength());
    }

    [Fact]
    public void DirectDto_OmitsNullAndReplacesObjectMembers()
    {
        var patch = MergePatch<UpdateProviderRequest>.FromValue(new UpdateProviderRequest
        {
            BaseUrl = null, Settings = new() { ["added"] = "value" }
        });
        Assert.False(patch.IsDefined(nameof(UpdateProviderRequest.BaseUrl)));
        Assert.True(patch.TryGetPatchedProperty(nameof(UpdateProviderRequest.Settings),
            new Dictionary<string, string> { ["old"] = "value" }, out var settings));
        Assert.Equal("added", Assert.Single(settings).Key);
    }

    [Fact]
    public void Parser_RejectsUnknownProperties()
    {
        var act = () => Parse<UpdateProviderRequest>(
            """{"notAProviderProperty":true}""");

        act.Should().Throw<JsonException>()
            .WithMessage("*notAProviderProperty*not writable*");
    }

    [Fact]
    public void Parser_RejectsNullForNonNullableRequestProperties()
    {
        var act = () => Parse<UpdateProviderRequest>(
            """{"isEnabled":null}""");

        act.Should().Throw<JsonException>()
            .WithMessage("*isEnabled*");
    }

    [Fact]
    public async Task Binder_UsesMergePatchParsingAndRequiresItsMediaType()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton(Microsoft.Extensions.Options.Options.Create(
                    new Microsoft.AspNetCore.Http.Json.JsonOptions()))
                .BuildServiceProvider()
        };
        context.Request.ContentType = "application/merge-patch+json; charset=utf-8";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(
            """{"settings":{"added":"value"}}"""));

        var patch = await JsonMergePatch<UpdateProviderRequest>.BindAsync(context, null!);

        patch.Changes.TryGetPatchedProperty(
                nameof(UpdateProviderRequest.Settings),
                new Dictionary<string, string> { ["kept"] = "value" },
                out Dictionary<string, string>? settings)
            .Should().BeTrue();
        settings.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["kept"] = "value",
            ["added"] = "value"
        });

        context.Request.ContentType = "application/json";
        var act = async () => await JsonMergePatch<UpdateProviderRequest>.BindAsync(context, null!);
        (await act.Should().ThrowAsync<BadHttpRequestException>())
            .Which.StatusCode.Should().Be(StatusCodes.Status415UnsupportedMediaType);
    }
}
