/**
 * An amount as typed, without its sign (65000, 65 000, 65,000.50, 65.000,50, 32,5): the last dot or comma followed by one
 * or two digits is the decimal mark, the other dots, commas, spaces (no-break ones too) and apostrophes group the
 * thousands. Written back with a dot ("65000.5"), null when it is not an amount.
 */
function plain(text: string): string | null {
  const t = text.replace(/[\s']/g, '')
  const m = /^([\d.,]*?)(?:[.,](\d{1,2}))?$/.exec(t)
  if (!m || !/^\d+([.,]\d{3})*$|^\d+$/.test(m[1])) return null
  const whole = m[1].replace(/[.,]/g, '').replace(/^0+(?=\d)/, '')
  const value = m[2] ? `${whole}.${m[2]}` : whole
  return /^\d{1,13}(\.\d{1,2})?$/.test(value) ? value : null
}

/** An amount above zero as a setting keeps it: "" for nothing typed, null when it is not one. */
export function amountSetting(text: string): string | null {
  if (text.replace(/[\s']/g, '') === '') return ''
  const value = plain(text)
  return value !== null && Number(value) > 0 ? value : null
}

/** An amount of any sign, zero too, a currency sign around it left out (-300, −1,430.00, $20): "" for nothing typed, null when it is not one. */
export function signedAmount(text: string): number | '' | null {
  const t = text.replace(/[\s'\p{Sc}]/gu, '')
  if (t === '') return ''
  const value = plain(t.replace(/^[+\-−]/, ''))
  return value === null ? null : /^[-−]/.test(t) && Number(value) !== 0 ? -Number(value) : Number(value)
}
