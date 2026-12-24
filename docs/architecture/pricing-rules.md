# Pricing rules and duration precision

[Admin simulation](../../Services/ConduitLLM.Admin/Features/ModelCosts/PricingEndpoints.Simulation.cs)
and [Gateway rules-based pricing](../../Shared/ConduitLLM.Core/Services/CostCalculationService.PricingModels.cs)
share a calculation. **Conditions select a rate. Typed usage determines the quantity.**
The rule cost is their product.

When investigating a charge, first check the [calculator](../../Shared/ConduitLLM.Core/Services/CostCalculationService.cs).
A trusted provider charge can take precedence over local pricing. Only
`PricingModel.RulesBased` uses this evaluator. Other models, including token
pricing, have separate formulas.

## Compare a preview with settlement

1. Use the saved rules or fetch a [starter template](../../Shared/ConduitLLM.Core/Models/Pricing/PricingRuleTemplates.cs)
   with `GET /v1/admin/pricing-tools/template?pricingType=per_second`.
   Changing a template leaves saved rules intact.
2. Send `POST /v1/admin/pricing-tools/simulate` with the rules as a
   `pricingConfiguration` object alongside the relevant inputs below.
3. Inspect `matchedRule`, `usedDefaultRate`, `appliedRate`, `quantity` and
   `calculatedCost`. Use the requested inputs to reproduce an estimate, then
   repeat with the delivered usage to explain a different charge.

| Admin simulation field | Derived condition keys |
| --- | --- |
| `imageCount` | `count` |
| `imageQuality` | `quality`, `image_quality` |
| `imageResolution` | `resolution`, `image_resolution` |
| `videoResolution` | `resolution`, [normalized](../../Shared/ConduitLLM.Core/Utilities/VideoUtils.cs) from dimensions such as `1920x1080` to `1080p` |
| `videoDurationSeconds` | `duration` |
| `parameters.inference_steps` | `inference_steps`. Supply a positive integer for a step quantity. |

[PricingRuleInputs](../../Shared/ConduitLLM.Core/Services/PricingRuleInputs.cs)
fills missing keys on a billing copy. An explicit parameter overrides that
key alone. For example, `parameters.quality` can override `quality` while
`image_quality` still comes from `imageQuality`. Include the same extra
conditions in the preview that the adapter or worker supplies.

- The [image worker](../../Shared/ConduitLLM.Core/Services/ImageGenerationOrchestrator.cs)
  estimates the requested count and settles the delivered count. It retains
  provider pricing parameters and fills missing `style` from the request.
- The [video worker](../../Shared/ConduitLLM.Core/Services/VideoGenerationOrchestrator.cs)
  uses delivered dimensions and duration when available. In the
  [parity test](../../Tests/ConduitLLM.Tests/Admin/Endpoints/PricingRuleParityTests.cs),
  five requested seconds at 720p with `parameters.with_audio=true` cost
  `5 × 0.025 = 0.125` USD. Delivering six seconds at 1080p selects the
  higher-priority audio rule and costs `6 × 0.15 = 0.90` USD.

## Match rules and quantities

[PricingRulesEvaluator](../../Shared/ConduitLLM.Core/Services/PricingRulesEvaluator.cs)
takes the first match in descending priority. Every condition must match.
Keys are literal, including a suffix such as `_gte`. The only operator is
`eq`, which compares string representations of values ignoring case.
An empty condition set matches everything. Assign distinct priorities to
overlapping rules. If nothing matches, the evaluator uses `defaultRate`.
[Validation](../../Shared/ConduitLLM.Core/Services/PricingRulesValidator.cs)
requires a positive default even if a catch-all rule exists.

`per_second` uses typed video seconds and `per_step` uses typed inference
steps when present. Otherwise both fall back to `unitField`, as `per_unit`
always does. `ImageCount` and `InferenceSteps` default to one when absent.
`VideoCount` always bills one. Missing `VideoDurationSeconds` gives zero
and fails the positive quantity check. An omitted or unrecognized `unitField`
can silently price a single unit, so review validation warnings.

## Image inference steps

[Synchronous](../../Services/ConduitLLM.Gateway/Features/Images/ImageGeneration.cs)
and queued images use positive `usage.inference_steps` reported by the provider.
[Client options](../../Tests/ConduitLLM.Tests/Services/Orchestrators/ImageGenerationOrchestratorTests.cs)
such as `num_inference_steps` cannot establish billable usage.
Confirm that the adapter and model report steps before enabling per-step rules.

The starter `per_step` template has a special rate for exactly 50 steps.
Without a reported count, both the estimate and the charge use one step
at the catch-all rate. The estimate can fall well short of the cost when
the provider later reports many steps. The separate
`PricingModel.InferenceSteps` formula uses its configured `DefaultSteps`
when the count is absent.

## Duration precision

Audio and video usage carry seconds as `double`. Convert seconds with
[`BillingDurationConversion.ToDecimal`](../../Shared/ConduitLLM.Core/Services/BillingDurationConversion.cs)
before computing audio minutes, per-second video costs, rule quantities or
historical refund ratios. The helper rejects nonfinite values and magnitudes
at or above `2^96`, formats with invariant `G15`, parses as `decimal` and
normalizes zero and underflow to `0m`. Keep token counts, decimal rates and
provider costs out of this conversion.

`G15` preserves the 15-significant-digit quantities used for billing on .NET 10.
A direct cast on .NET 11 can shift a monetary midpoint. At 0.00000005 USD per
second, 0.3 seconds costs exactly 0.000000015 USD under this policy.
[Queued spending](../../Shared/ConduitLLM.Configuration/Services/BatchSpendUpdateService.cs)
rounds midpoint ties away from zero to two units of 0.00000001 USD.
[Historical refunds](../../Shared/ConduitLLM.Core/Services/CostCalculationService.Refunds.cs)
prorate the recorded amount and round to eight decimals with ties to even.
Refunding 0.1 seconds of one second charged at 0.00000005 USD rounds to zero.

[BillingDurationCompatibilityTests](../../Tests/ConduitLLM.Tests/Core/Services/BillingDurationCompatibilityTests.cs)
check these results across cultures, including the Redis spend conversion,
refunds, range limits and zero. Supply expected amounts as decimal literals.
