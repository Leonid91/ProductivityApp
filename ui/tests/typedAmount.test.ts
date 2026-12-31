// Run with: node --test tests/  (Node 24 reads TypeScript as it is)
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { amountSetting, signedAmount } from '../src/typedAmount.ts'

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

// The same for an amount of any sign: the amount as typed, then its value ('': nothing typed; null: refused).
const signed: [string, number | '' | null][] = [
  ['500', 500],
  ['-300.00', -300],
  ['\u2212300.00', -300],
  ['+20', 20],
  ['1,430.00', 1430],
  ['1\u00a0430,50', 1430.5],
  ['$1,430.00', 1430],
  ['-$5', -5],
  ['5 €', 5],
  ['0', 0],
  ['-0.00', 0],
  ['', ''],
  ['  ', ''],
  ['-', null],
  ['--5', null],
  ['12a', null],
]
signed.forEach(([text, value]) =>
  test(`signedAmount_TypedAmount_IsItsValueOrRefused (${JSON.stringify(text)})`, () => {
    assert.equal(signedAmount(text), value)
  }))
