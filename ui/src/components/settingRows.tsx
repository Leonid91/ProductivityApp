import { Box, MenuItem, TextField, Typography } from '@mui/material'
import { currencies, type BankingSystem } from '../api'

/** The banking systems, as Settings and the installation steps name them. */
export const systems: { value: BankingSystem; label: string }[] = [
  // Credit cards are accounts of their own, paid from the chequing account; or (France) debit cards only: purchases
  // come out of the current account, once a month for a deferred-debit card.
  { value: 'northAmerica', label: 'Credit card system' },
  { value: 'france', label: 'Debit card system' },
]

/** Where the weekend sits: Sunday first and Saturday last in North America, at the right from Monday, at the left from Saturday. */
export const weekStarts: { value: string; label: string }[] = [
  { value: '0', label: 'Sunday (North America)' },
  { value: '1', label: 'Monday (Europe)' },
  { value: '6', label: 'Saturday (Middle East)' },
]

/** A setting: its label on the left, its value on the right; note: a line under the value (an error). */
export function Row({ label, children, note }: { label: string; children: React.ReactNode; note?: React.ReactNode }) {
  return (
    // No line under the last row, nor above a group (the group has its own border).
    <Box sx={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', columnGap: 2, rowGap: 0.75, py: 1.5, borderBottom: 1, borderColor: 'divider', '&:last-of-type, &:has(+ [data-group])': { borderBottom: 0 } }}>
      <Typography sx={{ flex: 1, fontWeight: 520 }}>{label}</Typography>
      {children}
      {note && <Box sx={{ flexBasis: '100%', display: 'flex', justifyContent: 'flex-end' }}>{note}</Box>}
    </Box>
  )
}

export function CurrencySelect({ value, onChange, label, width = 110 }: { value: string; onChange: (c: string) => void; label?: string; width?: number }) {
  return (
    <TextField select size="small" label={label} value={value} onChange={(e) => onChange(e.target.value)} sx={{ width }}>
      {[...new Set([value, ...currencies])].map((c) => <MenuItem key={c} value={c}>{c}</MenuItem>)}
    </TextField>
  )
}
