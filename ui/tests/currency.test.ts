// Run with: node --test tests/  (Node 24 reads TypeScript as it is)
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { currencyAmount } from '../src/currency.ts'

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
