import { useEffect, useState } from 'react'
import {
  Alert, Autocomplete, Box, Button, Dialog, DialogActions, DialogContent, DialogTitle, InputAdornment,
  MenuItem, TextField, ToggleButton, ToggleButtonGroup,
} from '@mui/material'
import East from '@mui/icons-material/EastRounded'
import { DatePicker } from '@mui/x-date-pickers/DatePicker'
import dayjs, { type Dayjs } from 'dayjs'
import { api, type TransactionView, type TransferView } from '../api'
import { useApp } from '../AppContext'
import { typedAmount } from '../currency'
import { today } from '../format'
import { CategorySelect, ConfirmDialog } from './common'
import { EndPicker, type End } from './TransferEnds'

export const pickerFormats: Record<string, string> = {
  'DD month YYYY': 'DD MMMM YYYY', 'YYYY-MM-DD': 'YYYY-MM-DD', 'DD-MM-YYYY': 'DD-MM-YYYY', 'DD/MM/YYYY': 'DD/MM/YYYY', 'MM/DD/YYYY': 'MM/DD/YYYY',
}

const TRANSFER_BRAND = 'Transfer between accounts'
const typed = (text: string) => Number(text.replace(/\s/g, '').replace(',', '.'))
const cents = (v: number) => Math.round(v * 100) / 100

/** Add or edit one operation by hand (cash spending, a correction, a transfer from an account to another...). */
export function TransactionDialog({ open, tx: opened, brands, defaultDate, onClose }: {
  open: boolean
  tx: TransactionView | null
  brands: string[]
  defaultDate?: string
  onClose: () => void
}) {
  const { accounts, banks, settings, notify, fail, dataChanged, refreshAccounts, refreshBanks, askScope, category } = useApp()
  const [date, setDate] = useState<Dayjs | null>(dayjs())
  const [direction, setDirection] = useState<'out' | 'in'>('out')
  const [amount, setAmount] = useState('')
  const [brand, setBrand] = useState('')
  const [categoryId, setCategoryId] = useState('other')
  const [accountId, setAccountId] = useState<number | ''>('')
  const [note, setNote] = useState('')
  const [earned, setEarned] = useState('')
  const [confirmDelete, setConfirmDelete] = useState(false)
  const [from, setFrom] = useState<End>(undefined)
  const [to, setTo] = useState<End>(undefined)
  // The amount that arrived, in another currency: converted at the rate of the day until it is typed.
  const [received, setReceived] = useState<string | null>(null)
  const [converted, setConverted] = useState('')
  const [transfer, setTransfer] = useState<TransferView | null>(null)
  // A transfer opened from either of its two accounts is the same one: the operation it is made of is edited.
  const tx = transfer?.operation ?? opened
  const loading = opened !== null && transfer === null && category(opened.categoryId).kind === 'transfer'

  useEffect(() => {
    if (!open) return
    void refreshAccounts()
    void refreshBanks()
    const tx = opened
    setTransfer(null)
    setReceived(null)
    setConverted('')
    setFrom(undefined)
    setTo(undefined)
    let live = true
    if (tx && category(tx.categoryId).kind === 'transfer') api.tx.transfer(tx.id).then((t) => {
      if (!live) return
      setTransfer(t)
      setFrom(t.from)
      setTo(t.to)
      setAmount(typedAmount(t.amount))
      setReceived(t.received === null ? null : typedAmount(t.received))
      setNote(t.operation.note)
      setEarned(t.operation.earned ? typedAmount(t.operation.earned) : '')
    }, fail)
    if (tx) {
      setDate(dayjs(tx.date))
      setDirection(tx.amount < 0 ? 'out' : 'in')
      setAmount(typedAmount(Math.abs(tx.amount)))
      setBrand(tx.brand)
      setCategoryId(tx.categoryId)
      setAccountId(tx.accountId)
      setNote(tx.note)
      setEarned(tx.earned ? typedAmount(tx.earned) : '')
    } else {
      setDate(dayjs(defaultDate ?? today()))
      setDirection('out')
      setAmount('')
      setBrand('')
      setCategoryId('other')
      setAccountId('')
      setNote('')
      setEarned('')
    }
    return () => { live = false }
    // (The categories only say whether it is a transfer: a new list of them does not start the window again.)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, opened, defaultDate, refreshAccounts, refreshBanks])
  // A new operation goes in the first account unless another is chosen.
  useEffect(() => { if (open && !opened && accountId === '' && accounts.length) setAccountId(accounts[0].id) }, [open, opened, accountId, accounts])

  const isTransfer = category(categoryId).kind === 'transfer'
  // Made a transfer (by its button or its category): the account an operation is in is one side, the other is to be
  // chosen; a new operation is in none yet, both are.
  const changeCategory = (id: string) => {
    const now = category(id).kind === 'transfer'
    if (now && !isTransfer) {
      const own = opened && accountId !== '' ? accountId : undefined
      setFrom(direction === 'out' ? own : undefined)
      setTo(direction === 'out' ? undefined : own)
      if (!brand.trim()) setBrand(TRANSFER_BRAND)
    } else if (!now && isTransfer) {
      if (typeof from === 'number') { setAccountId(from); setDirection('out') } else if (typeof to === 'number') { setAccountId(to); setDirection('in') }
      if (!opened && brand === TRANSFER_BRAND) setBrand('')
    }
    setCategoryId(id)
  }
  const changeMode = (mode: 'out' | 'in' | 'transfer' | null) => {
    if (!mode) return
    if (mode === 'transfer') { if (!isTransfer) changeCategory('transfers'); return }
    if (isTransfer) changeCategory(mode === 'out' ? 'other' : 'otherincome')
    setDirection(mode)
  }
  const currencyOf = (end: End) => accounts.find((a) => a.id === end)?.currency
  // An amount received typed in one currency is not one in another.
  const changeEnd = (set: (v: End) => void, was: End) => (v: End) => {
    if (v !== undefined && currencyOf(v) !== currencyOf(was)) setReceived(null)
    set(v)
  }
  const [sentIn, receivedIn] = [currencyOf(from), currencyOf(to)]
  const across = isTransfer && !!sentIn && !!receivedIn && sentIn !== receivedIn
  // Each side read from its own account: the other side's amount is that account's, not changed from here.
  const kept = transfer?.bothRead === true && from === transfer.from && to === transfer.to
  const ownArrives = !!tx && tx.amount > 0
  const receivedText = received ?? converted
  const receivedValue = typed(receivedText)

  const value = typed(amount)
  // A transfer inside one account of the app (a file holding two of them), left as it is.
  const within = transfer !== null && typeof from === 'number' && from === to && transfer.from === from && transfer.to === to
  const endsChosen = within || (from !== undefined && to !== undefined && (from !== null || to !== null) && from !== to)
  const valid = !loading && date?.isValid() && Number.isFinite(value) && value > 0 && brand.trim().length > 0
    && (isTransfer ? endsChosen && (!across || (Number.isFinite(receivedValue) && receivedValue > 0)) : accountId !== '')

  // Exactly the same operation already that day (same amount, brand and account): said while typing, never refused
  // (two identical coffees in a day happen).
  const [same, setSame] = useState(0)
  // A transfer is looked for in the account it leaves (or arrives in, from outside).
  const own = isTransfer ? from ?? to ?? null : accountId === '' ? null : accountId
  const signed = cents(value) * ((isTransfer ? from === null : direction === 'in') ? 1 : -1)
  const day = date?.isValid() ? date.format('YYYY-MM-DD') : null
  useEffect(() => {
    if (!open || !valid || !day) { setSame(0); return }
    let live = true
    const t = setTimeout(() => api.tx.sameOnDay(day, signed, brand.trim(), own, tx?.id ?? null, isTransfer)
      .then((r) => { if (live) setSame(r.count) }, () => undefined), 250)
    return () => { live = false; clearTimeout(t) }
  }, [open, valid, day, signed, brand, own, tx, isTransfer])
  useEffect(() => {
    if (!open || !across || !day || !(value > 0)) { setConverted(''); return }
    let live = true
    const t = setTimeout(() => api.tx.convert(cents(value), sentIn, receivedIn, day)
      .then((r) => { if (live) setConverted(r.amount === null ? '' : typedAmount(r.amount)) }, () => undefined), 150)
    return () => { live = false; clearTimeout(t) }
  }, [open, across, day, value, sentIn, receivedIn])

  // Money coming back from an investment (or a transfer in): the person may say how much of it was gain.
  const canEarn = isTransfer && (from === null || (ownArrives && to === tx.accountId))
  const arrived = across ? receivedValue : value
  const earnedValue = earned.trim() === '' ? null : typed(earned)
  const earnedValid = !canEarn || earnedValue === null || (Number.isFinite(earnedValue) && earnedValue >= 0 && earnedValue <= arrived)

  const save = async () => {
    if (!earnedValid) return
    if (!valid || !date) return
    const input = {
      date: date.format('YYYY-MM-DD'),
      amount: within ? cents(value) * Math.sign(tx?.amount ?? -1) : isTransfer ? cents(value) : signed,
      brand: brand.trim(),
      categoryId,
      accountId: own,
      note: note.trim() || null,
      earned: canEarn && earnedValue ? cents(earnedValue) : null,
      ...(isTransfer && !within ? { ends: { from: from ?? null, to: to ?? null, received: across ? cents(receivedValue) : null } } : {}),
    }
    // A new category: for this operation only, or for the whole brand (the person decides).
    let allOfBrand = true
    if (tx && categoryId !== tx.categoryId) {
      const answer = await askScope(input.brand, category(categoryId).name)
      if (answer === null) return
      allOfBrand = answer
    }
    try {
      if (tx) await api.tx.update(tx.id, input, allOfBrand)
      else await api.tx.create(input)
      notify(tx ? 'Operation updated' : 'Operation added')
      dataChanged()
      onClose()
    } catch (e) {
      fail(e)
    }
  }

  const remove = async () => {
    if (!tx) return
    try {
      await api.tx.remove(tx.id)
      notify('Operation deleted')
      dataChanged()
      onClose()
    } catch (e) {
      fail(e)
    }
  }

  return (
    <Dialog open={open} onClose={onClose} maxWidth="sm" fullWidth>
      <DialogTitle>{tx ? 'Edit operation' : 'Add operation'}</DialogTitle>
      <DialogContent sx={{ display: 'grid', gap: 2.25, pt: '8px !important' }}>
        <ToggleButtonGroup exclusive value={isTransfer ? 'transfer' : direction} onChange={(_, v) => changeMode(v)} sx={{ justifySelf: 'start' }}>
          <ToggleButton value="out">Expense</ToggleButton>
          <ToggleButton value="in">Income</ToggleButton>
          <ToggleButton value="transfer">Transfer</ToggleButton>
        </ToggleButtonGroup>
        {isTransfer && (
          <Box sx={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) auto minmax(0, 1fr)', gap: 1.5 }}>
            <EndPicker key={'from' + (opened?.id ?? '')} side="From" value={from} other={to} onChange={changeEnd(setFrom, from)} />
            <East sx={{ color: 'text.disabled', alignSelf: 'center' }} />
            <EndPicker key={'to' + (opened?.id ?? '')} side="To" value={to} other={from} onChange={changeEnd(setTo, to)} />
          </Box>
        )}
        <Box sx={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 2 }}>
          <DatePicker label="Date" value={date} onChange={setDate} format={pickerFormats[settings.dateFormat] ?? 'DD MMMM YYYY'} />
          <TextField
            label={across ? `Amount sent (${sentIn})` : 'Amount'}
            value={amount}
            disabled={across && kept && ownArrives}
            onChange={(e) => setAmount(e.target.value.replace(/[^\d.,]/g, ''))}
            slotProps={{ input: { startAdornment: isTransfer ? undefined : <InputAdornment position="start">{direction === 'out' ? '−' : '+'}</InputAdornment>, className: 'tnum' }, htmlInput: { inputMode: 'decimal' } }}
          />
          {across && (
            <TextField
              data-received
              label={`Amount received (${receivedIn})`}
              value={receivedText}
              disabled={kept && !ownArrives}
              onChange={(e) => setReceived(e.target.value.replace(/[^\d.,]/g, ''))}
              slotProps={{ input: { className: 'tnum' }, htmlInput: { inputMode: 'decimal' } }}
              sx={{ gridColumn: 2 }}
            />
          )}
        </Box>
        <Autocomplete
          freeSolo
          options={brands}
          inputValue={brand}
          onInputChange={(_, v) => setBrand(v)}
          renderInput={(p) => <TextField {...p} label="Brand Name" />}
        />
        <CategorySelect value={categoryId} onChange={changeCategory} />
        {!isTransfer && <TextField select label="Account" value={accountId} error={accountId === ''} onChange={(e) => setAccountId(Number(e.target.value))}>
          {accounts.map((a) => <MenuItem key={a.id} value={a.id}>{a.name} · {banks.find((b) => b.id === a.bankId)?.name}</MenuItem>)}
        </TextField>}
        {canEarn && (
          <TextField
            data-earned
            label="Of which earned (gain, interest)"
            value={earned}
            onChange={(e) => setEarned(e.target.value.replace(/[^\d.,]/g, ''))}
            error={!earnedValid}
            helperText={earnedValid
              ? 'Only this part counts as income. The rest is your own money coming back. Leave empty if you do not know: nothing is guessed.'
              : 'Between 0 and the amount received.'}
            slotProps={{ input: { className: 'tnum' }, htmlInput: { inputMode: 'decimal' } }}
          />
        )}
        {same > 0 && (
          <Alert data-same-operation severity="warning" variant="outlined" sx={{ py: 0 }}>
            {same === 1 ? 'The same operation is already on this day.' : `The same operation is already ${same} times on this day.`}
          </Alert>
        )}
        <TextField label="Note" value={note} onChange={(e) => setNote(e.target.value)} multiline minRows={1} maxRows={4} />
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2.5 }}>
        {tx && <Button color="error" onClick={() => setConfirmDelete(true)} sx={{ mr: 'auto' }}>Delete</Button>}
        <Button onClick={onClose}>Cancel</Button>
        <Button variant="contained" disabled={!valid || !earnedValid} onClick={() => void save()}>{tx ? 'Save' : 'Add'}</Button>
      </DialogActions>
      <ConfirmDialog open={confirmDelete} title="Delete this operation?" confirm="Delete" danger onClose={() => setConfirmDelete(false)} onConfirm={() => void remove()} />
    </Dialog>
  )
}
