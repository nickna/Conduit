using ConduitLLM.Configuration.DTOs.IpFilter;
using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Admin.Extensions
{
    public static class IpFilterMappings
    {
        /// <summary>
        /// Maps an IpFilterEntity to an IpFilterDto
        /// </summary>
        public static IpFilterDto ToDto(this IpFilterEntity entity)
        {
            return new IpFilterDto
            {
                Id = entity.Id,
                FilterType = entity.FilterType,
                IpAddressOrCidr = entity.IpAddressOrCidr,
                Name = entity.Name ?? string.Empty,
                Description = entity.Description,
                IsEnabled = entity.IsEnabled,
                CreatedAt = entity.CreatedAt,
                UpdatedAt = entity.UpdatedAt,
                ResourceETag = new ConduitLLM.Configuration.Utilities.ResourceVersion(entity.RowVersion, entity.UpdatedAt).ETag,
                CreatedBy = entity.CreatedBy,
                UpdatedBy = entity.UpdatedBy,
                VirtualKeyId = entity.VirtualKeyId
            };
        }
    }
}
