# WebAdmin guides

WebAdmin manages Conduit through the Admin API and runs inference through
Gateway. Start with [local setup](../README.md#quick-start) or
[production sign-in](../../docs/configuration.md#webadmin-sign-in).
Keep the development stack private. Its sign-in bypass can return the
backend master key to the browser.

## Operate WebAdmin

| Task | Guide |
| --- | --- |
| Set up access | [Check administrator access](SECURITY-CONSIDERATIONS.md#check-access) · [Create an application key](VIRTUAL-KEY-MANAGEMENT.md#create-an-application-key) · [WebAdmin key and group](VIRTUAL-KEY-MANAGEMENT.md#first-use) |
| Make a model available | [Configure a first chat route](../../docs/configuration.md#configure-your-first-chat-route) · [Bulk import mappings](BULK_MAPPING_FEATURE.md) |
| Explain a provider choice | [Routing settings and request logs](admin/routing/README.md) |
| Use tools in chat | [Grant function access](VIRTUAL-KEY-MANAGEMENT.md#function-access) · [Chat controls and attachments](chat-features.md) |
| Check work already submitted | [Recover a video task](websocket-integration.md#recover-a-video-task) · [Manage batches](../README.md#batch-jobs) |
| Diagnose a failure | [Troubleshoot WebAdmin](TROUBLESHOOTING.md) · [Service health and monitoring](../../docs/monitoring.md) |

## Change WebAdmin

Start with the [application architecture](ARCHITECTURE.md) to trace a
request and find the relevant tests. Choose the guide for the code you
are changing.

- [Admin client](ADMIN_API_BOUNDARY.md) covers management operations,
  pagination, imports and conditional updates.
- [Gateway client](GATEWAY_API_BOUNDARY.md) covers discovery, inference,
  streaming and retries.
- [Next.js route standard](API_ROUTE_STANDARD.md) covers server credentials,
  proxy behavior and the list of handlers.

Run the [host checks](../README.md#checks) and follow the
[repository guide](../../AGENTS.md). Keep application workflows here and link
to the [Conduit guides](../../docs/README.md) for platform behavior.
