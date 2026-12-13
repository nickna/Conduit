using System.Net.Http.Json;
using System.Text.Json;

using ConduitLLM.Core.Serialization;

namespace ConduitLLM.Tests.Admin.Endpoints;

internal static class AdminPaginationAssertions
{
    internal static async Task<JsonElement> ReadPageAsync(
        HttpClient client, string url, int page, int pageSize, int totalItems, int totalPages)
    {
        var result = await client.GetFromJsonAsync(url, CoreHttpJsonContext.Default.JsonElement);
        Assert.Equal(new[] { "data", "pagination" }, result.EnumerateObject().Select(p => p.Name).Order());
        var metadata = result.GetProperty("pagination");
        Assert.Equal(page, metadata.GetProperty("page").GetInt32());
        Assert.Equal(pageSize, metadata.GetProperty("pageSize").GetInt32());
        Assert.Equal(totalItems, metadata.GetProperty("totalItems").GetInt32());
        Assert.Equal(totalPages, metadata.GetProperty("totalPages").GetInt32());
        var data = result.GetProperty("data");
        Assert.Equal(JsonValueKind.Array, data.ValueKind);
        return data;
    }
}
