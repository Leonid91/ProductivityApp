import { useState } from 'react'
import { Box, ListSubheader, Menu, MenuItem, TextField, Typography } from '@mui/material'
import type { Account, Bank } from '../api'
import { useApp } from '../AppContext'

/** One side of a transfer: one of the person's accounts, null for outside the app, undefined while nothing is chosen. */
export type End = number | null | undefined

const OUTSIDE = 'outside'
/** Accounts at no bank of the list. */
const NO_BANK = 'none'

/** The banks holding accounts, in the order of the list, each with its accounts. */
function byBank(banks: Bank[], accounts: Account[]) {
  const groups = banks.map((b) => ({ key: String(b.id), name: b.name, accounts: accounts.filter((a) => a.bankId === b.id) }))
  groups.push({ key: NO_BANK, name: 'Other accounts', accounts: accounts.filter((a) => !banks.some((b) => b.id === a.bankId)) })
  return groups.filter((g) => g.accounts.length > 0)
}

/** From or To of a transfer: the bank, then the account of that bank, or outside the app. */
export function EndPicker({ side, value, other, onChange }: { side: 'From' | 'To'; value: End; other: End; onChange: (v: End) => void }) {
  const { accounts, banks } = useApp()
  const groups = byBank(banks, accounts)
  // The bank picked while its account is still to be chosen.
  const [picked, setPicked] = useState('')
  const bank = value === null ? OUTSIDE : value === undefined ? picked : groups.find((g) => g.accounts.some((a) => a.id === value))?.key ?? ''
  const group = groups.find((g) => g.key === bank)
  const pickBank = (key: string) => {
    setPicked(key)
    if (key === OUTSIDE) { onChange(null); return }
    // A bank with a single account left to choose: that one.
    const free = groups.find((g) => g.key === key)!.accounts.filter((a) => a.id !== other)
    onChange(free.length === 1 ? free[0].id : undefined)
  }
  return (
    <Box data-transfer-end={side} sx={{ border: 1, borderColor: 'divider', borderRadius: '16px', p: 2, display: 'grid', gap: 2, alignContent: 'start', minWidth: 0 }}>
      <Typography sx={{ fontWeight: 650 }}>{side}</Typography>
      <TextField select size="small" label="Bank" value={bank} error={bank === ''} onChange={(e) => pickBank(e.target.value)}>
        {groups.map((g) => <MenuItem key={g.key} value={g.key} disabled={g.accounts.every((a) => a.id === other)}>{g.name}</MenuItem>)}
        <MenuItem value={OUTSIDE} disabled={other === null} sx={{ color: 'outside' }}>Outside the app</MenuItem>
      </TextField>
      {group && (
        <TextField select size="small" label="Account" value={value ?? ''} error={value == null} onChange={(e) => onChange(Number(e.target.value))}>
          {group.accounts.map((a) => <MenuItem key={a.id} value={a.id} disabled={a.id === other}>{a.name}</MenuItem>)}
        </TextField>
      )}
    </Box>
  )
}

/** The same choice in one menu, opened from a line of the transfers table: every account under its bank, then outside. */
export function EndMenu({ anchor, value, other, onClose, onPick }: { anchor: HTMLElement; value: number | null; other: number | null; onClose: () => void; onPick: (v: number | null) => void }) {
  const { accounts, banks } = useApp()
  const pick = (v: number | null) => { onClose(); if (v !== value) onPick(v) }
  return (
    <Menu open anchorEl={anchor} onClose={onClose} slotProps={{ paper: { sx: { minWidth: 260, maxWidth: 380, maxHeight: 480 } } }}>
      {byBank(banks, accounts).flatMap((g) => [
        <ListSubheader key={g.key} sx={{ lineHeight: '30px', fontSize: 11.5, fontWeight: 650, letterSpacing: '.04em', textTransform: 'uppercase', bgcolor: 'background.paper' }}>{g.name}</ListSubheader>,
        ...g.accounts.map((a) => <MenuItem key={a.id} selected={a.id === value} disabled={a.id === other} onClick={() => pick(a.id)} sx={{ whiteSpace: 'normal' }}>{a.name}</MenuItem>),
      ])}
      <MenuItem selected={value === null} disabled={other === null} divider={false} onClick={() => pick(null)} sx={{ color: 'outside', borderTop: 1, borderColor: 'divider' }}>Outside the app</MenuItem>
    </Menu>
  )
}
