import { describeRate, priceChanges, priceForm, template } from './priceForm';
import type { FunctionCostDto, FunctionPricingModel } from '../types';

const saved: FunctionCostDto = {
  id: 23, costName: 'Lookup', providerType: 'exa', purpose: 'search', pricingModel: 'flatRate',
  costPerExecution: 0.01234567, priority: 1, pricingConfiguration: '{}', functionConfigurationIds: [1, 2],
  isActive: true, effectiveDate: '2026-01-15T14:20:33.426Z', expiryDate: '2027-01-15T14:20:33.426Z',
  createdAt: '', updatedAt: '',
};

it('does not overwrite rates, assignments or date precision on a name-only edit', () => {
  const form = priceForm(saved);
  expect(priceChanges({ ...form, costName: 'Lookup V2' }, saved)).toEqual({ costName: 'Lookup V2' });
  expect(priceChanges({ ...form, functionConfigurationIds: [], expiryDate: '', purpose: null }, saved))
    .toEqual({ functionConfigurationIds: [], expiryDate: null, purpose: null });
  expect(describeRate(saved)).toBe('$0.01234567 per execution');
});

it.each<[FunctionPricingModel, string]>([
  ['flatRate', 'costPerExecution'], ['perToken', 'costPerToken'],
  ['perResult', 'costPerResult'], ['timeBased', 'costPerMinute'],
])('sends %s in runtime units, including an explicit zero', (pricingModel, field) => {
  const draft = { ...priceForm(saved), pricingModel, rate: '0' };
  expect(priceChanges(draft, saved)).toMatchObject({ [field]: 0 });
  expect(() => priceChanges({ ...draft, rate: '' }, saved)).toThrow();
  expect(() => priceChanges({ ...draft, rate: '0.000000001' }, saved)).toThrow();
});

it('keeps tiered and provider-specific JSON in separate fields', () => {
  const rate = '{"billingUnit":"result","tiers":[{"costPerUnit":0.25}]}';
  expect(priceChanges({ ...priceForm(saved), pricingModel: 'tiered', rate }, saved))
    .toEqual({ pricingModel: 'tiered', tieredPricing: rate });
  expect(template('hybrid', 'exa')).toContain('searchCosts');
  expect(template('hybrid', 'tavily')).toContain('costPerCredit');
  expect(template('hybrid', 'perplexity')).toContain('baseRequestCost');
});
