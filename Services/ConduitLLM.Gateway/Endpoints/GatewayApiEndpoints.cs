namespace ConduitLLM.Gateway.Endpoints;

/// <summary>Maps the same API routes for the running Gateway and offline OpenAPI generation.</summary>
public static class GatewayApiEndpoints
{
    public static IEndpointRouteBuilder MapGatewayApiEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapModelsEndpoints();
        app.MapBatchFileEndpoints();
        app.MapBatchEndpoints();

        AuthEndpoints.MapRoutes(app);
        CompletionsEndpoints.MapRoutes(app);
        DiscoveryEndpoints.MapRoutes(app);
        TasksEndpoints.MapRoutes(app);
        FunctionsEndpoints.MapRoutes(app);
        RerankEndpoints.MapRoutes(app);
        EmbeddingsEndpoints.MapRoutes(app);
        AudioEndpoints.MapRoutes(app);
        MediaEndpoints.MapRoutes(app);
        DownloadsEndpoints.MapRoutes(app);
        ImagesEndpoints.MapRoutes(app);
        VideosEndpoints.MapRoutes(app);
        ChatEndpoints.MapRoutes(app);
        ResponsesEndpoints.MapRoutes(app);

        return app;
    }
}
