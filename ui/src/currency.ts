import symbols from './currencySymbols.json' with { type: 'json' }

/**
 * Each currency's symbol (shared with the engine, which writes the PDF reports the same way): the narrow symbol of the
 * browser's data ($, €, kr...), or the symbol of the currency's own country where that data only has the code ("Fr."
 * for CHF); the code when neither has one, and for a currency not in it.
 */
const table = symbols as Record<string, string>

/** The ways of writing amounts (Settings > General > Display), the first one the default. */
export const amountFormats = ['1,234.50', '1 234,50'] as const
let comma = false

/** Amounts written "$1,234.50", or "1 234,50 $" (a comma for the decimals, spaces between thousands, the symbol after). */
export function setAmountFormat(format: string | undefined): void {
  comma = format === amountFormats[1]
}

/** How an amount reads in one of the ways of writing them, whatever the one in use. */
export function amountSample(format: string, currency: string): string {
  const now = comma
  setAmountFormat(format)
  const text = currencyAmount(1234.5, currency)
  comma = now
  return text
}

export const commaDecimals = (): boolean => comma

/** A number written in English ("1,234.50"), in the way of writing amounts in use ("1 234,50"). */
export function numberText(english: string): string {
  return comma ? english.replace(/[.,]/g, (c) => (c === '.' ? ',' : '\u00a0')) : english
}

/** An amount to type over: "1234.50", or "1234,50". */
export const typedAmount = (value: number): string => numberText(value.toFixed(2))

const formats = new Map<string, Intl.NumberFormat>()

function numbers(compact: boolean, whole: boolean): Intl.NumberFormat {
  const key = `${compact}:${whole}`
  let f = formats.get(key)
  if (!f) {
    f = new Intl.NumberFormat('en-CA', compact ? { notation: 'compact', maximumFractionDigits: 1 }
      : whole ? { maximumFractionDigits: 0 } : { minimumFractionDigits: 2, maximumFractionDigits: 2 })
    formats.set(key, f)
  }
  return f
}

/** The symbol a currency is written with. */
export function currencySymbol(currency: string): string {
  return table[currency] ?? currency
}

/**
 * The size of an amount, two decimals (none when whole), with its currency's symbol before it ($1,234.50,
 * Fr. 1,234.50, S/ 1,234.50): a symbol ending with a letter, a dot or a slash is kept apart by a no-break space, as the
 * browser writes currencies. After it (1 234,50 €) when amounts are written so. No sign.
 */
export function currencyAmount(value: number, currency: string, opts: { compact?: boolean; whole?: boolean } = {}): string {
  const symbol = currencySymbol(currency)
  const number = numberText(numbers(opts.compact ?? false, opts.whole ?? false).format(Math.abs(value)))
  if (comma) return `${number}\u00a0${symbol}`
  return /[\p{L}./]$/u.test(symbol) ? `${symbol} ${number}` : symbol + number
}
