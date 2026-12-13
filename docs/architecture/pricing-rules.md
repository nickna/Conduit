# Pricing rules for Admin previews and Gateway charges

Admin's `/v1/admin/pricing-tools/simulate` and Gateway billing both call
[PricingRulesEvaluator](../../Shared/ConduitLLM.Core/Services/PricingRulesEvaluator.cs)
with the proposed or stored configuration and a `Usage` instance.
[PricingRuleInputs](../../Shared/ConduitLLM.Core/Services/PricingRuleInputs.cs)
supplies missing condition keys. A key explicitly present in `parameters`
or provider pricing data takes precedence over the default for that key.

| Input | Derived condition keys |
| --- | --- |
| Image quality | `quality`, `image_quality` |
| Image size | `resolution`, `image_resolution` |
| Image count | `count` |
| Video resolution | `resolution`, normalized from dimensions such as `1920x1080` to `1080p` |
| Video duration in seconds | `duration` |
| Inference steps | `inference_steps` |

For a preview, supply the typed image or video fields and any extra conditions,
such as `parameters.with_audio` or `parameters.style`. Supply a positive integer
in `parameters.inference_steps` for a per-step preview. Rule conditions compare
values for equality, ignoring case. Every condition must match. The highest
priority wins. The default rate applies when no rule matches.

The typed quantity determines the charge. For example, an image worker estimates
with the requested count and settles with delivered usage. A video worker uses
provider-reported duration and dimensions when available. A preview of the
request can differ from settlement when the provider delivers different output.

## Image inference steps

Use per-step rules only with an adapter and model that return a step count.
Both synchronous and queued image charges use the provider's typed
`usage.inference_steps` when available. The OpenRouter adapter reads that
field if the response includes it. Forwarding a request option such as
`num_inference_steps` or mapping Cloudflare's `steps` and `num_steps`
does not establish how many steps the provider performed.

Gateway ignores client-supplied step counts for billing and reservations.
The starter per-step rule uses a quantity of one for an estimate or a
response without typed steps. This can substantially underestimate the
final charge. For example, 50 reported steps cost 50 times the matching
rate, while a missing count costs one unit at the standard rate.

## Compatibility

Stored rules and priorities remain unchanged. Review existing rules that rely
on a missing key falling through to the default rate. A synchronous HD image
can now match a `quality` condition that used to match only in the worker.
Use the same input and explicit parameters in Admin to check the selected rule,
rate, quantity and cost before deploying.

Admin advertises `per_unit`, `per_second` and `per_step` rules and the `eq`
operator. Token billing is a separate pricing model. New
[starter templates](../../Shared/ConduitLLM.Core/Models/Pricing/PricingRuleTemplates.cs)
prioritize the 1080p audio rule above the resolution-only fallback and match
exactly 50 steps for the example step override. Existing saved templates retain
their prior conditions. A key ending in `_gte` is a literal key.

[PricingRuleParityTests](../../Tests/ConduitLLM.Tests/Admin/Endpoints/PricingRuleParityTests.cs)
exercise the advertised templates through Admin HTTP and the billing calculator.
