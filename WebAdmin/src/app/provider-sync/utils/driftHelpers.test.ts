import { driftWarnings } from './driftHelpers';

const item = {
  id: 1, modelProviderMappingId: 7, modelAlias: 'demo', providerId: 9,
  providerName: 'Router Europe', openRouterModelId: 'vendor/demo', status: 'Pending',
  currentValues: {}, proposedValues: { expirationDate: '2099-05-01' },
  firstDetectedAt: '', lastDetectedAt: '', resolvedAt: null, resolvedBy: null,
};

it.each(['ModelDeprecated', 'ModelRemoved'])('makes the immediate mapping change explicit for %s', driftType => {
  expect(driftWarnings({ ...item, driftType })[0].message).toMatch(/immediately disables.*demo.*Router Europe.*provider #9, mapping #7/);
});
it('identifies the OpenRouter override for capability drift', () => {
  expect(driftWarnings({ ...item, driftType: 'Capabilities' })[0].message).toContain('OpenRouter identifier vendor/demo');
});
