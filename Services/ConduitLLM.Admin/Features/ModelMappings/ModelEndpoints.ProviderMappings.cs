using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Extensions;

namespace ConduitLLM.Admin.Endpoints
{
    public partial class ModelEndpoints
    {
        /// <summary>
        /// Gets all provider mappings for a specific model
        /// </summary>
        /// <param name="id">The model ID</param>
        /// <returns>List of provider mappings for the model</returns>
        public async Task<IResult> GetModelProviderMappings(int id)
        {
            var model = await _modelRepository.GetByIdAsync(id);
            if (model == null)
            {
                return AdminResults.NotFoundEntity("Model", id);
            }

            // Get all mappings for this model
            var mappings = await _mappingService.GetMappingsByModelIdAsync(id);
            var dtos = mappings.Select(m => m.ToDto());

            return Ok(dtos);
        }

        /// <summary>
        /// Creates a new provider mapping for a specific model
        /// </summary>
        /// <param name="id">The model ID</param>
        /// <param name="mappingDto">The provider mapping to create</param>
        /// <returns>The created provider mapping</returns>
        public async Task<IResult> CreateModelProviderMapping(int id, ModelProviderMappingDto mappingDto)
        {
            var result = await _mappingService.AddMappingAsync(mappingDto.ToEntity(), id);
            if (result.Mapping is not { } created)
                return result.ToErrorResult();

            LogAdminAudit("Created", "ModelProviderMapping", created.Id,
                $"ModelId: {id}, ProviderId: {created.ProviderId}");

            return Results.Created($"/v1/admin/models/{id}/provider-mappings", created.ToDto());
        }

        /// <summary>Updates a provider mapping for a specific model.</summary>
        public async Task<IResult> UpdateModelProviderMapping(int id, int mappingId, ModelProviderMappingPatch patch)
        {
            var result = await _mappingService.UpdateMappingAsync(mappingId, patch, id);
            if (result.Mapping is not { } updated)
                return result.ToErrorResult();

            LogAdminAudit("Updated", "ModelProviderMapping", mappingId, $"ModelId: {id}");
            return Ok(updated.ToDto());
        }

        /// <summary>Deletes a provider mapping for a specific model.</summary>
        public async Task<IResult> DeleteModelProviderMapping(int id, int mappingId)
        {
            var result = await _mappingService.DeleteMappingAsync(mappingId, id);
            if (result.Status != ModelMappingWriteStatus.Success)
                return result.ToErrorResult();

            LogAdminAudit("Deleted", "ModelProviderMapping", mappingId, $"ModelId: {id}");
            return NoContent();
        }
    }
}
