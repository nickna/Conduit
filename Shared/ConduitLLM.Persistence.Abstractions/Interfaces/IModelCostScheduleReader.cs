using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Persistence.Interfaces;

/// <summary>
/// A managed lookup can see scheduled prices as well as the current winner.
/// The cache supplies its clock so selection and expiration use the same timeline.
/// </summary>
public interface IModelCostScheduleReader
{
    /// <summary>Includes the scheduled start of a price that is not yet effective.</summary>
    Task<ModelCostSelection> SelectByIdAsync(int id, TimeProvider clock, CancellationToken cancellationToken);

    /// <summary>Includes the earliest scheduled change to the winning price for an identifier.</summary>
    Task<ModelCostSelection> SelectForModelAsync(string modelId, TimeProvider clock, CancellationToken cancellationToken);
}

/// <summary>RefreshAt bounds both a positive price and a missing result.</summary>
public readonly record struct ModelCostSelection(ModelCost? Price, DateTime? RefreshAt)
{
    /// <summary>Evaluates a single price without exposing inactive prices to billing.</summary>
    public static ModelCostSelection At(ModelCost? price, DateTime utcNow) =>
        new(price?.IsEffectiveAt(utcNow) == true ? price : null, price?.NextTransitionAfter(utcNow));
}
