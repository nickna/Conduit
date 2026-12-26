using ConduitLLM.Admin.Security;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ConduitLLM.Admin.OpenApi;

/// <summary>Documents the credential checked by Admin SecurityService on every published route.</summary>
public sealed class ApiKeySecurityOperationTransformer : IOpenApiOperationTransformer
{
    public const string SecuritySchemeName = "MasterKey";

    internal static bool RequiresFundingCredential(OpenApiOperationTransformerContext context) =>
        context.Description.ActionDescriptor.EndpointMetadata.OfType<IAuthorizeData>()
            .Any(data => data.Policy == FundingAuthentication.Policy);

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        var document = context.Document ?? throw new InvalidOperationException("An OpenAPI document is required.");
        var scheme = SecuritySchemeName;
        if (RequiresFundingCredential(context))
        {
            scheme = FundingAuthentication.Policy;
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes.TryAdd(scheme, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "opaque funding service key",
                Description = "Dedicated server credential scoped to the service and environment of the wallet binding."
            });
        }

        operation.Security =
        [
            new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(scheme, document, null)] = [] }
        ];
        return Task.CompletedTask;
    }
}
