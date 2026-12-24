import { useState } from 'react';
import { MantineProvider } from '@mantine/core';
import { fireEvent, render, screen } from '@testing-library/react';
import { PricingModel } from '@/lib/admin-api';
import { modelCostFormValidation } from '../utils/modelCostForm';
import presets from '../utils/pricingPresets.json';
import { PricingModelSelector } from './PricingModelSelector';

function Editor() {
  const [value, setValue] = useState(JSON.stringify(presets.rulesBased));
  return <MantineProvider env="test">
    <PricingModelSelector
      pricingModel={PricingModel.RulesBased}
      pricingConfiguration={value}
      onPricingModelChange={jest.fn()}
      onConfigurationChange={setValue}
    />
  </MantineProvider>;
}

const selectEditor = (name: string) => fireEvent.click(screen.getByRole('tab', { name }));
const json = () => screen.getByLabelText<HTMLTextAreaElement>(/Pricing Configuration \(JSON\)/);

it('shares valid changes between both editors, including additional JSON fields', () => {
  render(<Editor />);
  selectEditor('JSON Editor');
  const draft = { ...presets.rulesBased, defaultRate: 0.29, note: 'Preserve me' };
  fireEvent.change(json(), { target: { value: JSON.stringify(draft) } });
  selectEditor('Visual Editor');
  const input = screen.getByLabelText(/Default Rate/, { selector: 'input' });
  expect(input).toHaveValue('0.29');
  fireEvent.change(input, { target: { value: '0.31' } });
  selectEditor('JSON Editor');
  expect(JSON.parse(json().value)).toEqual({ ...draft, defaultRate: 0.31 });
});

it.each(['{"rules":', '{"rules":null}', '{"rules":[null]}'])('preserves an invalid draft for repair (%s)', draft => {
  render(<Editor />);
  selectEditor('JSON Editor');
  fireEvent.change(json(), { target: { value: draft } });
  selectEditor('Visual Editor');
  expect(screen.getByText('Correct the configuration in the JSON Editor')).toBeInTheDocument();
  selectEditor('JSON Editor');
  expect(json()).toHaveValue(draft);
  expect(modelCostFormValidation.pricingConfiguration(draft, { pricingModel: PricingModel.RulesBased })).toBeTruthy();
});

it('rejects a zero fallback in the visual editor and at submission', () => {
  render(<Editor />);
  fireEvent.change(screen.getByLabelText(/Default Rate/, { selector: 'input' }), { target: { value: '0' } });
  expect(screen.getByText('Validation Errors')).toBeInTheDocument();
  expect(screen.queryByText('Configuration is valid')).not.toBeInTheDocument();
  const invalid = JSON.stringify({ ...presets.rulesBased, defaultRate: 0 });
  expect(modelCostFormValidation.pricingConfiguration(invalid, { pricingModel: PricingModel.RulesBased }))
    .toContain('greater than zero');
});
