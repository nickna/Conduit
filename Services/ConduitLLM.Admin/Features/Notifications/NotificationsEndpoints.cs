using ConduitLLM.Core.OpenApi;
using ConduitLLM.Admin.Auditing;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Core.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Admin.Endpoints;

public static class NotificationsEndpoints
{
    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/notifications")
            .RequireAuthorization("MasterKeyPolicy")
            .AddEndpointFilter<OperationLoggingEndpointFilter>()
            .WithTags("Notifications");
        group.MapGet("/", GetAll).WithName("Notifications_GetAll")
            .WithSummary("List administrative notifications")
            .ProducesAdminPage<NotificationDto>();
        group.MapGet("/unread", GetUnread).WithName("Notifications_GetUnread")
            .WithSummary("List unread administrative notifications")
            .ProducesAdminPage<NotificationDto>();
        group.MapGet("/{id}", GetById).WithName("Notifications_GetById")
            .WithSummary("Get an administrative notification")
            .WithParameterDescription("id", "Identifier of the Notifications resource.")
            .Produces<NotificationDto>(StatusCodes.Status200OK)
            .Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        group.MapPost("/", Create).WithName("Notifications_Create")
            .WithSummary("Create an administrative notification")
            .Produces<NotificationDto>(StatusCodes.Status201Created)
            .Produces<AdminProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json");
        group.MapPatch("/{id}", Update).AcceptsJsonMergePatch<UpdateNotificationDto>().WithName("Notifications_Update")
            .WithSummary("Update an administrative notification")
            .WithParameterDescription("id", "Identifier of the Notifications resource.")
            .Produces<NotificationDto>()
            .Produces<AdminProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        group.MapPost("/{id}/read", MarkAsRead).WithName("Notifications_MarkAsRead")
            .WithSummary("Mark an administrative notification as read")
            .WithParameterDescription("id", "Identifier of the Notifications resource.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        group.MapPost("/mark-all-read", MarkAllAsRead).WithName("Notifications_MarkAllAsRead")
            .WithSummary("Mark all administrative notifications as read")
            .Produces<int>(StatusCodes.Status200OK);
        group.MapDelete("/{id}", Delete).WithName("Notifications_Delete")
            .WithSummary("Delete an administrative notification")
            .WithParameterDescription("id", "Identifier of the Notifications resource.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        return app;
    }

    private static Task<IResult> GetAll(HttpContext context, [FromServices] IAdminNotificationService service) =>
        GetPage(context, service, unreadOnly: false);

    private static Task<IResult> GetUnread(HttpContext context, [FromServices] IAdminNotificationService service) =>
        GetPage(context, service, unreadOnly: true);

    private static async Task<IResult> GetPage(
        HttpContext context, IAdminNotificationService service, bool unreadOnly)
    {
        var page = AdminPageRequest.From(context.Request);
        var (items, total) = await service.GetNotificationsPageAsync(
            unreadOnly, page.Page, page.PageSize, context.RequestAborted);
        return Results.Ok(page.Result(items, total));
    }

    private static async Task<IResult> GetById(int id, [FromServices] IAdminNotificationService service)
    {
        var value = await service.GetNotificationByIdAsync(id);
        return value is null ? AdminResults.NotFoundEntity("Notification", id) : Results.Ok(value);
    }
    private static async Task<IResult> Create(
        CreateNotificationDto notification,
        [FromServices] IAdminNotificationService service,
        HttpContext context,
        ILoggerFactory loggerFactory)
    {
        var result = await service.CreateNotificationAsync(notification);
        AdminAudit.Log(context, Logger(loggerFactory), "Created", "Notification", result.Id,
            $"Type: {result.Type}, Message: {LoggingSanitizer.S(result.Message)}");
        return Results.Created($"/v1/admin/notifications/{result.Id}", result);
    }
    private static async Task<IResult> Update(
        int id,
        JsonMergePatch<UpdateNotificationDto> patch,
        [FromServices] IAdminNotificationService service,
        HttpContext context,
        ILoggerFactory loggerFactory)
    {
        var notification = patch.Changes.Value;
        if (!await service.PatchNotificationAsync(id, patch.Changes)) throw new KeyNotFoundException();
        AdminAudit.Log(context, Logger(loggerFactory), "Updated", "Notification", id,
            notification.Message is null ? null : $"Message: {LoggingSanitizer.S(notification.Message)}");
        return Results.Ok(await service.GetNotificationByIdAsync(id) ?? throw new KeyNotFoundException());
    }
    private static async Task<IResult> MarkAsRead(
        int id, [FromServices] IAdminNotificationService service, HttpContext context, ILoggerFactory loggerFactory)
    {
        if (!await service.MarkNotificationAsReadAsync(id)) throw new KeyNotFoundException();
        AdminAudit.Log(context, Logger(loggerFactory), "MarkedAsRead", "Notification", id, "IsRead: true");
        return Results.NoContent();
    }
    private static async Task<IResult> MarkAllAsRead(
        [FromServices] IAdminNotificationService service, HttpContext context, ILoggerFactory loggerFactory)
    {
        var count = await service.MarkAllNotificationsAsReadAsync();
        AdminAudit.Log(context, Logger(loggerFactory), "MarkedAllAsRead", "Notification", detail: $"Count: {count}");
        return Results.Ok(count);
    }
    private static async Task<IResult> Delete(
        int id, [FromServices] IAdminNotificationService service, HttpContext context, ILoggerFactory loggerFactory)
    {
        if (!await service.DeleteNotificationAsync(id)) throw new KeyNotFoundException();
        AdminAudit.Log(context, Logger(loggerFactory), "Deleted", "Notification", id, $"Id: {id}");
        return Results.NoContent();
    }
    private static ILogger Logger(ILoggerFactory factory) =>
        factory.CreateLogger("ConduitLLM.Admin.Endpoints.Notifications");
}
