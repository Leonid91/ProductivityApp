/**
 * An amount as typed (65000, 65 000, 65,000.50, 65.000,50, 32,5): the last dot or comma followed by one or two digits
 * is the decimal mark, the other dots, commas, spaces (no-break ones too) and apostrophes group the thousands. The
 * setting's form back ("65000.5"), "" for nothing typed, null when it is not an amount above zero.
 */
export function amountSetting(text: string): string | null {
  const t = text.replace(/[\s']/g, '')
  if (t === '') return ''
  const m = /^([\d.,]*?)(?:[.,](\d{1,2}))?$/.exec(t)
  if (!m || !/^\d+([.,]\d{3})*$|^\d+$/.test(m[1])) return null
  const whole = m[1].replace(/[.,]/g, '').replace(/^0+(?=\d)/, '')
  const value = m[2] ? `${whole}.${m[2]}` : whole
  return /^\d{1,13}(\.\d{1,2})?$/.test(value) && Number(value) > 0 ? value : null
}
