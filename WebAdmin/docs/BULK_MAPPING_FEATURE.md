# Bulk Mapping Feature

## Overview
The Bulk Mapping feature allows administrators to quickly add multiple model mappings from a single provider, automatically discovering model capabilities and checking for conflicts.

## How to Use

1. **Navigate to Model Mappings**
   - Go to the Model Mappings page in the WebAdmin
   - Click the "Bulk Import" button in the top right

2. **Select a Provider**
   - Choose a provider from the dropdown
   - WebAdmin loads models for that provider type and previews mappings for the selected provider ID.

3. **Review Discovered Models**
   - Models are displayed in a table with:
     - Model ID and Display Name
     - Capabilities (icons show supported features)
     - Context length
     - Status (Available, Exists or Unavailable)
   - WebAdmin selects available models and disables conflicting or unresolved mappings.

4. **Configure Settings**
   - **Default Priority**: Set the priority for all new mappings (0-100)
   - **Enable by default**: Toggle whether mappings should be active immediately

5. **Select Models**
   - Use checkboxes to select individual models
   - Use "Select All Available" to select all non-conflicting models
   - The counter shows how many models are selected

6. **Create Mappings**
   - Click "Create X Mappings" to create all selected mappings
   - The system will show success/failure counts
   - Any failures will be detailed in the response

## Technical Details

### API Endpoints

The [mapping hooks](../src/hooks/useModelMappingsApi.ts) call the local
[Admin client](ADMIN_API_BOUNDARY.md). The [mapping service](../src/lib/admin-api/services/FetchModelMappingsService.ts)
uses two operations for this flow.

- `POST /v1/admin/model-provider-mappings/bulk/preview` resolves proposed
  mappings and reports conflicts for the selected provider.
- `POST /v1/admin/model-provider-mappings/bulk` creates selected mappings
  and reports created, existing and failed items separately.

Both operations report a `Validation` error for an item whose alias or
provider model ID contains a NUL character (`U+0000`). Other items in the
same request can still be previewed or created.

### Capabilities Detected

The feature automatically detects and displays:
- Vision support
- Image generation
- Audio transcription
- Text-to-speech
- Realtime audio
- Function calling
- Streaming support
- Video generation
- Embeddings
- Context length limits

### Conflict Detection

The [dialog](../src/components/modelmappings/BulkMappingModal.tsx) uses
the server's preview result for each row. An unresolved association or
missing result prevents selection. The create response can still report a
mapping that another operator created after preview.

### Error Handling

- Network errors are caught and displayed as notifications
- Partial failures are supported - successful mappings are created even if some fail
- Detailed error messages are provided for each failed mapping
