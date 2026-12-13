using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.UsageTracking;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Gateway.Endpoints
{
    /// <summary>
    /// Handles legacy completion requests.
    /// </summary>
    public class CompletionsEndpoints : GatewayEndpointHandlerBase
    {
        internal static void MapRoutes(IEndpointRouteBuilder app)
        {
            app.MapPost("/v1/completions",
                ([FromServices] CompletionsEndpoints endpoints) =>
                    endpoints.CreateCompletion())
                .WithMetadata(new UsageTrackingMetadata(RequestOperation.LegacyCompletion, "completion"))
                .RequireAuthorization("VirtualKeyAuthentication")
                .AddEndpointFilter<OperationLoggingEndpointFilter>()
                .WithTags("Completions")
                .WithName("Completions_Create")
                .Produces<OpenAIErrorResponse>(StatusCodes.Status501NotImplemented)
                .ExcludeFromDescription();
        }

        public CompletionsEndpoints(IHttpContextAccessor httpContextAccessor, ILogger<CompletionsEndpoints> logger)
            : base(null, httpContextAccessor, logger)
        {
        }

        /// <summary>
        /// Legacy completions endpoint - not implemented.
        /// </summary>
        /// <returns>A 501 Not Implemented response directing users to use /chat/completions.</returns>
        public IResult CreateCompletion()
        {
            Logger.LogInformation("Legacy /completions endpoint called.");
            return OpenAIError(501, "The /completions endpoint is not implemented. Please use /chat/completions.", "not_implemented");
        }
    }
}
