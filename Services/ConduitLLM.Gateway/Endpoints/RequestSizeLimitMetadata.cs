using Microsoft.AspNetCore.Http.Metadata;

namespace ConduitLLM.Gateway.Endpoints;

internal sealed record RequestSizeLimitMetadata(long? MaxRequestBodySize) : IRequestSizeLimitMetadata;
