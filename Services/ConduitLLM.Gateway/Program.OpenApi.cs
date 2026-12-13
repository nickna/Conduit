public partial class Program
{
    /// <summary>Registers only the services required to describe HTTP endpoints.</summary>
    public static void ConfigureOpenApiServices(WebApplicationBuilder builder)
    {
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddOpenApi("v1", options =>
        {
            // Keep runtime and offline documents on the published OpenAPI 3.1 contract.
            options.OpenApiVersion = Microsoft.OpenApi.OpenApiSpecVersion.OpenApi3_1;
            options.AddDocumentTransformer<ConduitLLM.Gateway.OpenApi.CoreApiDocumentTransformer>();
            options.AddOperationTransformer<ConduitLLM.Core.OpenApi.OperationMetadataTransformer>();
            options.AddOperationTransformer<ConduitLLM.Gateway.OpenApi.VirtualKeySecurityOperationTransformer>();
            options.AddOperationTransformer<ConduitLLM.Gateway.OpenApi.ResponseContractOperationTransformer>();
            options.AddSchemaTransformer<ConduitLLM.Gateway.OpenApi.StructuredJsonSchemaTransformer>();
            options.AddDocumentTransformer<ConduitLLM.Gateway.OpenApi.ProviderChatDocumentTransformer>();
            options.AddDocumentTransformer<ConduitLLM.Core.OpenApi.UnusedSchemaPruningDocumentTransformer>();
            options.AddDocumentTransformer<ConduitLLM.Core.OpenApi.OperationIdValidationDocumentTransformer>();
            options.AddDocumentTransformer<ConduitLLM.Core.OpenApi.DocumentationLineEndingDocumentTransformer>();
        });
    }
}
