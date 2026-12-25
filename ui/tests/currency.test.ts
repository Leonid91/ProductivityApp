// Run with: node --test tests/  (Node 24 reads TypeScript as it is)
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { amountSample, currencyAmount, numberText, setAmountFormat, typedAmount } from '../src/currency.ts'

// Each case is a test of its own: an amount and its currency, how it is written.
const written: [number, string, { compact?: boolean; whole?: boolean }, string][] = [
  [1234.5, 'CAD', {}, '$1,234.50'],
  [1234.5, 'EUR', {}, '€1,234.50'],
  [1234.5, 'CHF', {}, 'Fr. 1,234.50'],
  [1234.5, 'SEK', {}, 'kr 1,234.50'],
  [1234.5, 'PEN', {}, 'S/ 1,234.50'],
  [1234.5, 'JPY', {}, '¥1,234.50'],
  [1234.5, 'BHD', {}, 'BHD 1,234.50'],
  [-45.2, 'GBP', {}, '£45.20'],
  [1234.5, 'XYZ', {}, 'XYZ 1,234.50'],
  [1234.5, 'CHF', { whole: true }, 'Fr. 1,235'],
  [12345, 'USD', { compact: true }, '$12.3K'],
]
written.forEach(([value, currency, opts, text]) =>
  test(`currencyAmount_AmountAndCurrency_WritesItsSymbol (${value} ${currency} ${JSON.stringify(opts)})`, () => {
    assert.equal(currencyAmount(value, currency, opts), text)
  }))

/** Writes amounts the French way during the test, then the usual way again. */
const inFrench = <T>(what: () => T): T => { setAmountFormat('1 234,50'); try { return what() } finally { setAmountFormat('1,234.50') } }

const french: [number, string, { compact?: boolean; whole?: boolean }, string][] = [
  [1234.5, 'EUR', {}, '1\u00A0234,50\u00A0€'],
  [1234567.5, 'CAD', {}, '1\u00A0234\u00A0567,50\u00A0$'],
  [1234.5, 'CHF', { whole: true }, '1\u00A0235\u00A0Fr.'],
  [12345, 'EUR', { compact: true }, '12,3K\u00A0€'],
]
french.forEach(([value, currency, opts, text]) =>
  test(`currencyAmount_FrenchWayOfWritingAmounts_PutsACommaAndTheSymbolAfter (${value} ${currency} ${JSON.stringify(opts)})`, () => {
    assert.equal(inFrench(() => currencyAmount(value, currency, opts)), text)
  }))

test('numberText_FrenchWayOfWritingAmounts_WritesTheNumberThatWay', () => {
  assert.equal(inFrench(() => numberText('1,234.56')), '1\u00A0234,56')
})

test('typedAmount_FrenchWayOfWritingAmounts_KeepsTheCommaTyped', () => {
  assert.equal(inFrench(() => typedAmount(1234.5)), '1234,50')
})

test('amountSample_AnotherWayThanTheOneInUse_ShowsItAndKeepsTheOneInUse', () => {
  const sample = amountSample('1 234,50', 'EUR')

  assert.equal(sample, '1\u00A0234,50\u00A0€')
  assert.equal(currencyAmount(1234.5, 'EUR'), '€1,234.50')
})
