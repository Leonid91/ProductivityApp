import symbols from './currencySymbols.json' with { type: 'json' }

/**
 * Each currency's symbol (shared with the engine, which writes the PDF reports the same way): the narrow symbol of the
 * browser's data ($, €, kr...), or the symbol of the currency's own country where that data only has the code ("Fr."
 * for CHF); the code when neither has one, and for a currency not in it.
 */
const table = symbols as Record<string, string>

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
 * browser writes currencies. No sign.
 */
export function currencyAmount(value: number, currency: string, opts: { compact?: boolean; whole?: boolean } = {}): string {
  const symbol = currencySymbol(currency)
  const number = numbers(opts.compact ?? false, opts.whole ?? false).format(Math.abs(value))
  return /[\p{L}./]$/u.test(symbol) ? `${symbol} ${number}` : symbol + number
}
