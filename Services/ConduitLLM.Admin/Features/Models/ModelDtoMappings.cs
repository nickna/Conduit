using ConduitLLM.Admin.Models.ModelAuthors;
using ConduitLLM.Admin.Models.Models;
using ConduitLLM.Admin.Models.ModelSeries;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Models;
using ConduitLLM.Functions.Utilities;

namespace ConduitLLM.Admin.Extensions
{
    public static class ModelDtoMappings
    {
        /// <summary>
        /// Maps a ModelSeries entity to a ModelSeriesDto
        /// </summary>
        public static ModelSeriesDto ToDto(this ModelSeries series)
        {
            return new ModelSeriesDto
            {
                Id = series.Id,
                AuthorId = series.AuthorId,
                AuthorName = series.Author?.Name,
                Name = series.Name,
                Description = series.Description,
                TokenizerType = series.TokenizerType,
                Parameters = StructuredJson.ParseObject(series.Parameters) ?? new()
            };
        }

        /// <summary>
        /// Maps a model with its full identifier list.
        /// </summary>
        public static ModelDto ToDto(this Model model)
        {
            var dto = MapModel<ModelDto>(model);
            dto.Identifiers = model.Identifiers?.Select(identifier => identifier.ToDto()).ToList();
            return dto;
        }

        // The repository includes all identifiers. Bulk preview requires an enabled match for this provider.
        public static ModelWithProviderIdDto? ToProviderDto(this Model model, ProviderType providerType)
        {
            var providerModelId = model.Identifiers?
                .Where(identifier => identifier.Provider == providerType && identifier.IsEnabled)
                .OrderByDescending(identifier => identifier.IsPrimary)
                .ThenBy(identifier => identifier.Id)
                .Select(identifier => identifier.Identifier)
                .FirstOrDefault();
            if (providerModelId is null)
            {
                return null;
            }

            var dto = MapModel<ModelWithProviderIdDto>(model);
            dto.ProviderModelId = providerModelId;
            return dto;
        }

        private static T MapModel<T>(Model model) where T : ModelDto, new()
        {
            var capabilities = ModelCapabilityResolver.Resolve(model);
            return new T
            {
                Id = model.Id,
                Name = model.Name,
                ModelSeriesId = model.ModelSeriesId,
                IsActive = model.IsActive,
                CreatedAt = model.CreatedAt,
                UpdatedAt = model.UpdatedAt,
                Series = model.Series?.ToDto(),
                ModelParameters = StructuredJson.ParseObject(model.ModelParameters),
                InputModalities = capabilities.InputModalities,
                OutputModalities = capabilities.OutputModalities,
                CapabilitySource = capabilities.CapabilitySource,
                CapabilitiesLastVerifiedAt = capabilities.CapabilitiesLastVerifiedAt,
                SupportsImageInput = capabilities.SupportsImageInput,
                SupportsVideoInput = capabilities.SupportsVideoInput,
                SupportsAudioInput = capabilities.SupportsAudioInput,
                SupportsFileInput = capabilities.SupportsFileInput,
                SupportsVideoUnderstanding = capabilities.SupportsVideoUnderstanding,
                SupportsChat = model.SupportsChat,
                SupportsVision = model.SupportsVision,
                SupportsImageGeneration = model.SupportsImageGeneration,
                SupportsVideoGeneration = model.SupportsVideoGeneration,
                SupportsSpeechToText = model.SupportsSpeechToText,
                SupportsTextToSpeech = model.SupportsTextToSpeech,
                SupportsRerank = model.SupportsRerank,
                SupportsEmbeddings = model.SupportsEmbeddings,
                SupportsFunctionCalling = model.SupportsFunctionCalling,
                SupportsStreaming = model.SupportsStreaming,
                MaxInputTokens = model.MaxInputTokens,
                MaxOutputTokens = model.MaxOutputTokens,
                TokenizerType = model.TokenizerType
            };
        }

        public static ModelIdentifierDto ToDto(this ModelProviderTypeAssociation identifier) => new()
        {
            Id = identifier.Id,
            Identifier = identifier.Identifier,
            Provider = (int?)identifier.Provider,
            IsPrimary = identifier.IsPrimary,
            Metadata = StructuredJson.ParseObject(identifier.Metadata),
            MaxInputTokens = identifier.MaxInputTokens,
            MaxOutputTokens = identifier.MaxOutputTokens,
            SpeedScore = identifier.SpeedScore,
            QualityScore = identifier.QualityScore,
            ProviderVariation = identifier.ProviderVariation,
            ModelCostId = identifier.ModelCostId,
            InputModalities = ModelModalities.Parse(identifier.InputModalitiesJson),
            OutputModalities = ModelModalities.Parse(identifier.OutputModalitiesJson),
            OperationalCapabilities = ModelCapabilityResolver.DeserializeOverrides(identifier.OperationalCapabilitiesJson),
            CapabilitySource = identifier.CapabilitySource,
            CapabilitiesLastVerifiedAt = identifier.CapabilitiesLastVerifiedAt
        };

        /// <summary>
        /// Maps a ModelAuthor entity to a ModelAuthorDto
        /// </summary>
        public static ModelAuthorDto ToDto(this ModelAuthor author)
        {
            return new ModelAuthorDto
            {
                Id = author.Id,
                Name = author.Name,
                Description = author.Description,
                WebsiteUrl = author.WebsiteUrl
            };
        }
    }
}
