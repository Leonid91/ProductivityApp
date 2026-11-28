// Run with: node --test tests/  (Node 24 reads TypeScript as it is)
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { amountSetting } from '../src/typedAmount.ts'

// Each case is a test of its own: the amount as typed, then the setting saved (null: refused).
const typed: [string, string | null][] = [
  ['65000', '65000'],
  ['65 000', '65000'],
  ['65\u00a0000', '65000'],
  ['65,000', '65000'],
  ['65.000', '65000'],
  ['65,000.50', '65000.50'],
  ['65.000,50', '65000.50'],
  ["65'000", '65000'],
  ['32,5', '32.5'],
  ['32.50', '32.50'],
  ['007', '7'],
  ['', ''],
  ['  ', ''],
  ['0', null],
  ['0,00', null],
  ['-5', null],
  ['65,00,0', null],
  ['12.345.6789', null],
  ['abc', null],
  ['1e5', null],
  ['10000000000000', null],
]
typed.forEach(([text, saved]) =>
  test(`amountSetting_TypedAmount_IsSavedWithADotOrRefused (${JSON.stringify(text)})`, () => {
    assert.equal(amountSetting(text), saved)
  }))
