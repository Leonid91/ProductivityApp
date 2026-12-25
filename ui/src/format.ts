import { useMemo } from 'react'
import { amountsHidden, MASK, useAmountsHidden } from './mask'
import { commaDecimals, currencyAmount, currencySymbol, numberText } from './currency'

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']

/** "2025-10-03" -> parts, without going through Date (no time zone surprises). */
export function parts(iso: string): { y: number; m: number; d: number } {
  const [y, m, d] = iso.split('-').map(Number)
  return { y, m, d }
}

export function iso(y: number, m: number, d: number): string {
  return `${y.toString().padStart(4, '0')}-${m.toString().padStart(2, '0')}-${d.toString().padStart(2, '0')}`
}

export function daysInMonth(y: number, m: number): number {
  return new Date(Date.UTC(y, m, 0)).getUTCDate()
}

export function monthName(m: number): string {
  return MONTHS[m - 1]
}

/** The five formats of the Date column menu. */
export function formatDate(isoDate: string, format: string): string {
  const { y, m, d } = parts(isoDate)
  const dd = d.toString().padStart(2, '0')
  const mm = m.toString().padStart(2, '0')
  switch (format) {
    case 'YYYY-MM-DD': return `${y}-${mm}-${dd}`
    case 'DD-MM-YYYY': return `${dd}-${mm}-${y}`
    case 'DD/MM/YYYY': return `${dd}/${mm}/${y}`
    case 'MM/DD/YYYY': return `${mm}/${dd}/${y}`
    default: return `${dd} ${monthName(m)} ${y}`
  }
}

/** Example shown for each format in the menus: today's date (the computer's own day), or the format itself when it cannot be known. */
export const formatExample = (format: string) => {
  const d = new Date()
  return Number.isNaN(d.getTime()) ? format.replace('month', 'Month') : formatDate(iso(d.getFullYear(), d.getMonth() + 1, d.getDate()), format)
}

/** −$45.20, +$2,140.55 (with sign) or $45.20. Uses a true minus sign. Hidden amounts (the eye of the menu) read as dots. */
export function money(value: number, currency: string, opts: { sign?: boolean; compact?: boolean; whole?: boolean } = {}): string {
  if (amountsHidden()) return MASK
  const abs = currencyAmount(value, currency, opts)
  if (value < 0 && abs.replace(/[^1-9]/g, '') !== '') return '−' + abs
  if (opts.sign && value > 0) return '+' + abs
  return abs
}

/** {@link money}, another function once the amounts are hidden, shown or written otherwise: what a memo writes with it is written again. */
export function useMoney(): typeof money {
  const hidden = useAmountsHidden()
  const comma = commaDecimals()
  return useMemo(() => (hidden ? () => MASK : (...args: Parameters<typeof money>) => money(...args)), [hidden, comma]) // eslint-disable-line react-hooks/exhaustive-deps
}

/**
 * An amount shown beside amounts in another currency: its code is added when both write the same sign ("−$70.52 USD"
 * beside Canadian dollars), so the two never read alike.
 */
export function moneyBeside(value: number, currency: string, other: string, opts: { sign?: boolean } = {}): string {
  const text = money(value, currency, opts)
  return currency !== other && currencySymbol(currency) === currencySymbol(other) ? `${text} ${currency}` : text
}

/** A share with two decimals (0.29%, 88.50%): a small share never reads as 0%. */
export function percent(share: number): string {
  if (amountsHidden()) return MASK
  return percentText((share * 100).toFixed(2))
}

/** A share written in English ("88.50"), with its sign: 88.50%, or 88,50 % when amounts are written with a comma. */
export const percentText = (english: string): string => numberText(english) + (commaDecimals() ? '\u00a0%' : '%')

export function today(): string {
  const d = new Date()
  return iso(d.getFullYear(), d.getMonth() + 1, d.getDate())
}

export function fileSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${Math.round(bytes / 1024)} KB`
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`
}

export function shortDate(isoDate: string): string {
  const { y, m, d } = parts(isoDate.slice(0, 10))
  return `${monthName(m).slice(0, 3)} ${d}, ${y}`
}

export function plural(n: number, word: string, many = word + 's'): string {
  return `${numberText(n.toLocaleString('en-CA'))} ${n === 1 ? word : many}`
}
