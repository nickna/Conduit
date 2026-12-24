import { capabilityPatch, overrideDraft } from './providerOverrides';

const partial = {
  identifier: 'model', inputModalities: ['text'], outputModalities: null,
  operationalCapabilities: { supportsFunctionCalling: true, supportsStreaming: false },
};

it('omits unchanged capability fields and provenance on a metadata-only edit', () => {
  expect(capabilityPatch(partial, overrideDraft(partial))).toEqual({});
});
it('distinguishes inherit, disabled, and empty output modalities', () => {
  const draft = overrideDraft(partial);
  draft.operations.supportsStreaming = null;
  draft.operations.supportsChat = false;
  draft.overrideOutputs = true;
  expect(capabilityPatch(partial, draft)).toEqual({
    outputModalities: [], capabilitySource: 'manual',
    operationalCapabilities: { supportsChat: false, supportsStreaming: null },
  });
});
it('clears the source when the last override is removed', () => {
  expect(capabilityPatch(partial, overrideDraft())).toEqual({
    inputModalities: null, operationalCapabilities: null, capabilitySource: null,
  });
});
