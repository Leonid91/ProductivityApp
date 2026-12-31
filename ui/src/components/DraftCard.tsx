import { memo, useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import {
  Alert, Box, Button, Checkbox, Chip, Dialog, DialogActions, DialogContent, DialogTitle, FormControlLabel, InputBase, MenuItem, Table, TableBody, TableCell, TableHead, TableRow, TextField, ToggleButton, ToggleButtonGroup, Tooltip, Typography,
} from '@mui/material'
import CheckCircle from '@mui/icons-material/CheckCircleRounded'
import ErrorOutline from '@mui/icons-material/ErrorOutlineRounded'
import HelpOutline from '@mui/icons-material/HelpOutlineRounded'
import ViewColumn from '@mui/icons-material/ViewColumnRounded'
import DocumentScanner from '@mui/icons-material/DocumentScannerRounded'
import { accountKinds, api, currencies, dateFormats, type AccountKind, type DateFormat, type Draft, type DraftEdit } from '../api'
import { useApp } from '../AppContext'
import { formatDate, money, plural, shortDate } from '../format'
import { useAmountsHidden } from '../mask'
import { CategoryPill, Money } from './common'
import { TemplateEditor } from './TemplateEditor'
import { TagList, useCategoryTags } from './tags'
import { ROW_EDIT_WIDTH, RowActions } from './RowActions'

/** A line of the statement being imported, changed from its pencil: its brand, its category, and whether it is imported. */
function DraftRowDialog({ row, onClose, onSave }: {
  row: { label: string; brand: string; categoryId: string; include: boolean } | null
  onClose: () => void
  onSave: (change: { brand: string; categoryId: string; include: boolean }) => void
}) {
  const [brand, setBrand] = useState('')
  const [categoryId, setCategoryId] = useState('other')
  const [include, setInclude] = useState(true)
  useEffect(() => { if (row) { setBrand(row.brand); setCategoryId(row.categoryId); setInclude(row.include) } }, [row])
  return (
    <Dialog open={row !== null} onClose={onClose} maxWidth="xs" fullWidth data-draft-row-dialog>
      <DialogTitle>Edit the line</DialogTitle>
      <DialogContent sx={{ display: 'grid', gap: 2.25, pt: '8px !important' }}>
        <Typography variant="body2" color="text.secondary" className="selectable" sx={{ fontFamily: 'ui-monospace, Consolas, monospace', fontSize: 12.5 }}>{row?.label}</Typography>
        <TextField autoFocus label="Brand name" value={brand} onChange={(e) => setBrand(e.target.value)} slotProps={{ htmlInput: { 'data-field': 'brand' } }} />
        <Box sx={{ display: 'flex', alignItems: 'center', gap: 1.5 }}>
          <Typography variant="body2" color="text.secondary" sx={{ minWidth: 70 }}>Category</Typography>
          <CategoryPill id={categoryId} onChange={setCategoryId} />
        </Box>
        <FormControlLabel label="Import this line"
          control={<Checkbox checked={include} onChange={(e) => setInclude(e.target.checked)} />} />
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2.5 }}>
        <Button onClick={onClose}>Cancel</Button>
        <Button variant="contained" disabled={brand.trim() === ''} onClick={() => { onSave({ brand: brand.trim(), categoryId, include }); onClose() }}>Save</Button>
      </DialogActions>
    </Dialog>
  )
}

type Row = Draft['rows'][number]

/** Whether a line is imported: what the person decided, else every line but the duplicates. */
const isIncluded = (r: Row, e: DraftEdit | undefined) => e?.include ?? !r.duplicate

type LineActions = {
  edit: (index: number, change: Partial<DraftEdit>) => void
  include: (rows: Row[], keep: boolean) => void
  changeCategory: (index: number, id: string, brand: string) => Promise<void>
  open: (index: number) => void
}

/** Lines drawn above and below the ones in view, so a quick scroll shows no gap. */
const LINES_AROUND = 12

type LinesProps = { rows: Row[]; edits: Map<number, DraftEdit>; currency: string; dateFormat: string; actions: LineActions }

/**
 * The lines of a table that are in view: a file can hold tens of thousands. Only these (and a few around) are drawn,
 * the others are kept as the height they take.
 */
function useLinesInView(rows: Row[]) {
  const box = useRef<HTMLDivElement>(null)
  const [lineHeight, setLineHeight] = useState(41)
  const [view, setView] = useState({ top: 0, height: 420 })
  const frame = useRef(0)
  const onScroll = () => {
    if (frame.current) return
    frame.current = requestAnimationFrame(() => {
      frame.current = 0
      const b = box.current
      if (b) setView({ top: b.scrollTop, height: b.clientHeight })
    })
  }
  useEffect(() => () => cancelAnimationFrame(frame.current), [])
  // The height of one line, read from a drawn line (every line has the same: one line of text each).
  useLayoutEffect(() => {
    const line = box.current?.querySelector<HTMLElement>('tbody tr[data-line]')
    const b = box.current
    if (b) setView((v) => (v.height === b.clientHeight ? v : { top: b.scrollTop, height: b.clientHeight }))
    if (line && Math.abs(line.offsetHeight - lineHeight) > 0.5) setLineHeight(line.offsetHeight)
  }, [rows, lineHeight])
  const first = Math.max(0, Math.floor(view.top / lineHeight) - LINES_AROUND)
  const last = Math.min(rows.length, Math.ceil((view.top + view.height) / lineHeight) + LINES_AROUND)
  const space = (lines: number) => (lines > 0 ? <tr aria-hidden style={{ height: lines * lineHeight }} /> : null)
  return { box, onScroll, shown: rows.slice(first, last), above: space(first), below: space(rows.length - last) }
}

const DECISIONS = { '& .MuiToggleButton-root': { py: 0.25, px: 1.25, fontSize: 12.5, whiteSpace: 'nowrap' } }

/**
 * The lines the account already has, or may have, beside the operation they are the same as: the person decides which
 * are duplicates and which are operations of their own. The lines the app is not sure of come first.
 */
const DuplicateLines = memo(function DuplicateLines({ rows: all, edits, currency, dateFormat, actions }: LinesProps) {
  const rows = useMemo(() => all.filter((r) => r.same).sort((a, b) => Number(a.duplicate) - Number(b.duplicate) || a.index - b.index), [all])
  const { box, onScroll, shown, above, below } = useLinesInView(rows)
  if (rows.length === 0) return null
  const kept = rows.filter((r) => isIncluded(r, edits.get(r.index))).length
  const decision = (value: boolean | null, of: Row[]) => (
    <ToggleButtonGroup exclusive size="small" value={value} onChange={(_, v: boolean | null) => { if (v !== null) actions.include(of, v) }} sx={DECISIONS}>
      <ToggleButton value={false}>Duplicate</ToggleButton>
      <ToggleButton value={true}>Keep both</ToggleButton>
    </ToggleButtonGroup>
  )
  return (
    <Box data-duplicates sx={{ mb: 2 }}>
      <Box sx={{ display: 'flex', alignItems: 'center', gap: 1.5, mb: 1, flexWrap: 'wrap' }}>
        <Typography variant="subtitle1" sx={{ fontWeight: 650 }}>Possible duplicates</Typography>
        <Typography variant="body2" color="text.secondary" className="tnum">{plural(rows.length, 'operation')}</Typography>
        <Box sx={{ flex: 1 }} />
        {rows.length > 1 && <Box data-all-duplicates sx={{ display: 'flex', alignItems: 'center', gap: 1 }}>
          <Typography variant="body2" color="text.secondary">All</Typography>
          {decision(kept === 0 ? false : kept === rows.length ? true : null, rows)}
        </Box>}
      </Box>
      <Box ref={box} onScroll={onScroll} sx={{ maxHeight: 340, overflow: 'auto', border: 1, borderColor: 'divider', borderRadius: '16px' }}>
        <Table size="small" stickyHeader sx={{ '& th': { bgcolor: 'background.paper', whiteSpace: 'nowrap' } }}>
          <TableHead>
            <TableRow>
              <TableCell>Date</TableCell>
              <TableCell>In this file</TableCell>
              <TableCell>Already in the app</TableCell>
              <TableCell>From</TableCell>
              <TableCell align="right">Amount</TableCell>
              <TableCell align="right" />
            </TableRow>
          </TableHead>
          <TableBody>
            {above}
            {shown.map((r) => (
              <TableRow key={r.index} data-line data-duplicate={r.index} sx={{ '& > td': { whiteSpace: 'nowrap' } }}>
                <TableCell className="tnum" sx={{ color: 'text.secondary' }}>{formatDate(r.date, dateFormat)}</TableCell>
                <TableCell sx={{ maxWidth: 230 }}><Typography variant="body2" noWrap title={r.label} className="selectable">{r.label}</Typography></TableCell>
                <TableCell sx={{ maxWidth: 270 }}>
                  <Typography variant="body2" noWrap title={r.same!.label} className="selectable">
                    <Box component="span" className="tnum" sx={{ color: r.same!.date === r.date ? 'text.secondary' : 'warning.main', mr: 1 }}>{formatDate(r.same!.date, dateFormat)}</Box>
                    {r.same!.label}
                  </Typography>
                </TableCell>
                <TableCell sx={{ maxWidth: 180 }}><Typography variant="body2" color="text.secondary" noWrap title={r.same!.fileName ?? undefined}>{r.same!.fileName ?? 'Entered by hand'}</Typography></TableCell>
                <TableCell align="right"><Money value={r.amount} currency={currency} sign deferred={r.deferred} /></TableCell>
                <TableCell align="right">{decision(isIncluded(r, edits.get(r.index)), [r])}</TableCell>
              </TableRow>
            ))}
            {below}
          </TableBody>
        </Table>
      </Box>
    </Box>
  )
})

/**
 * The lines of the statement being imported, drawn again only when they change (not when the account's name, bank or
 * currency is typed above them).
 */
const DraftLines = memo(function DraftLines({ rows, edits, currency, dateFormat, actions }: LinesProps) {
  const { box, onScroll, shown, above, below } = useLinesInView(rows)
  return (
    <Box ref={box} onScroll={onScroll} data-draft-lines sx={{ maxHeight: 420, overflow: 'auto', border: 1, borderColor: 'divider', borderRadius: '16px' }}>
      <Table size="small" stickyHeader sx={{ '& th': { bgcolor: 'background.paper' } }}>
        <TableHead>
          <TableRow>
            <TableCell padding="checkbox" />
            <TableCell>Date</TableCell>
            <TableCell>Statement label</TableCell>
            <TableCell>Brand Name</TableCell>
            <TableCell>Category</TableCell>
            <TableCell>Tags</TableCell>
            <TableCell align="right">Amount</TableCell>
            <TableCell sx={{ width: ROW_EDIT_WIDTH, px: 0 }} />
          </TableRow>
        </TableHead>
        <TableBody>
          {above}
          {shown.map((r) => (
            <DraftLine key={r.index} row={r} edit={edits.get(r.index)} currency={currency} dateFormat={dateFormat} actions={actions} />
          ))}
          {below}
        </TableBody>
      </Table>
    </Box>
  )
})

/** One line of the statement being imported: drawn again only when it changes. */
const DraftLine = memo(function DraftLine({ row: r, edit: e, currency, dateFormat, actions }: {
  row: Draft['rows'][number]
  edit: DraftEdit | undefined
  currency: string
  dateFormat: string
  actions: LineActions
}) {
  const categoryTagsOf = useCategoryTags()
  const include = isIncluded(r, e)
  const brand = e?.brand ?? r.brand
  const categoryId = e?.categoryId ?? r.categoryId
  return (
    <TableRow data-line sx={{ opacity: include ? 1 : 0.45, '& > td': { whiteSpace: 'nowrap' } }}>
      <TableCell padding="checkbox">
        <Tooltip title={r.duplicate ? 'Already imported' : ''}>
          <Checkbox size="small" checked={include} onChange={(ev) => actions.include([r], ev.target.checked)} />
        </Tooltip>
      </TableCell>
      <TableCell className="tnum" sx={{ color: 'text.secondary' }}>{formatDate(r.date, dateFormat)}</TableCell>
      <TableCell sx={{ maxWidth: 280 }}>
        <Typography variant="body2" noWrap title={r.label} className="selectable">{r.label}</Typography>
      </TableCell>
      <TableCell sx={{ minWidth: 150 }}>
        <InputBase
          value={brand}
          onChange={(ev) => actions.edit(r.index, { brand: ev.target.value })}
          sx={{ fontSize: 13.5, fontWeight: 520, width: '100%', px: 1, mx: -1, borderRadius: 2, '&:hover, &.Mui-focused': { bgcolor: 'action.hover' } }}
        />
      </TableCell>
      <TableCell><CategoryPill id={categoryId} onChange={(id) => void actions.changeCategory(r.index, id, brand)} /></TableCell>
      <TableCell sx={{ '& > div': { flexWrap: 'nowrap' } }}><TagList ids={categoryTagsOf(categoryId)} /></TableCell>
      <TableCell align="right" data-deferred={r.deferred || undefined}><Money value={r.amount} currency={currency} sign deferred={r.deferred} /></TableCell>
      <TableCell padding="none" align="right" sx={{ pr: 0.5 }}>
        <RowActions editLabel="Edit the line" onEdit={() => actions.open(r.index)} />
      </TableCell>
    </TableRow>
  )
})

/** The state of a read statement; amounts in <currency>, the currency of the account it is imported into. */
export function StatusChip({ draft, currency }: { draft: Draft; currency: string }) {
  useAmountsHidden()
  if (draft.alreadyImported) return <Chip size="small" color="default" label="Already imported" />
  switch (draft.status) {
    case 'verified':
      return <Chip size="small" color="success" icon={<CheckCircle />} label="Balanced to the cent" variant="outlined" />
    case 'mismatch':
      return <Chip size="small" color="warning" icon={<ErrorOutline />} label={`Off by ${money(Math.abs(draft.difference ?? 0), currency)}`} variant="outlined" />
    case 'noBalances':
      return (
        <Tooltip title={draft.opening === null && draft.closing === null
          ? 'This file prints no opening, closing or running balance, so its total cannot be checked'
          : 'This file prints one balance only, so its total cannot be checked'}>
          <Chip size="small" icon={<HelpOutline />} label="No balances to check against" variant="outlined" />
        </Tooltip>
      )
    default:
      return <Chip size="small" color="error" icon={<ErrorOutline />} label="No operations found" variant="outlined" />
  }
}

/** The balance check in plain words: what the file says it starts and ends with, and what its lines add up to. */
function BalanceCheck({ draft, currency }: { draft: Draft; currency: string }) {
  useAmountsHidden()
  const { settings } = useApp()
  const d = (x: string | null) => (x ? formatDate(x, settings.dateFormat) : '')
  const m = (v: number, sign = false) => money(v, currency, { sign })
  const lines = draft.rows.length
  // The purchases of a deferred debit card move no balance: its debit does.
  const sum = draft.rows.reduce((s, r) => s + (r.deferred ? 0 : r.amount), 0)
  let body: React.ReactNode
  let severity: 'success' | 'warning' | 'info' = 'info'
  if (draft.status === 'verified' && draft.opening !== null && draft.closing !== null) {
    severity = 'success'
    body = (
      <>
        The file starts with a balance of <b>{m(draft.opening)}</b> ({d(draft.periodStart)}) and ends with <b>{m(draft.closing)}</b> ({d(draft.periodEnd)}).
        The {plural(lines, 'operation')} read from it add up to <b>{m(sum, true)}</b>, exactly the difference between the two balances.
        So every line of this file was read, none twice.
      </>
    )
  } else if (draft.status === 'mismatch') {
    severity = 'warning'
    body = (
      <>
        The file starts with <b>{m(draft.opening ?? 0)}</b> and ends with <b>{m(draft.closing ?? 0)}</b>, a change of {m((draft.closing ?? 0) - (draft.opening ?? 0), true)}.
        The operations read add up to {m(sum, true)}: off by <b>{m(Math.abs(draft.difference ?? 0))}</b>. Some lines were misread or skipped:
        set the columns, or check the lines below.
      </>
    )
  } else if (draft.status === 'noBalances') {
    const known = draft.closing ?? draft.opening
    body = (
      <>
        {known === null
          ? 'This file prints no balance (card exports usually do not): the balance of the account is counted from 0, and the app cannot prove that no line is missing.'
          : <>This file prints one balance, <b>{m(known)}</b> ({d(draft.closing === null ? draft.periodStart : draft.closingDay ?? draft.periodEnd)}): the app cannot prove that no line is missing.</>}{' '}
        Its {plural(lines, 'operation')} {lines === 1 ? 'adds' : 'add'} up to <b>{m(sum, true)}</b>: compare with your bank if in doubt.
      </>
    )
  } else return null
  return (
    <Box data-balance-check sx={{ mb: 2, display: 'grid', gap: 1 }}>
      <Alert severity={severity} icon={false} sx={{ '& .MuiAlert-message': { width: '100%' } }}>
        <Typography variant="subtitle2" sx={{ mb: 0.5 }}>Balance check of this file</Typography>
        <Typography variant="body2" component="div">{body}</Typography>
      </Alert>
    </Box>
  )
}

/** A statement read from a PDF, waiting for the person to check it and save it. */
export function DraftCard({ draft: initial, onDone }: { draft: Draft; onDone: (saved: boolean) => void }) {
  useAmountsHidden()
  const { accounts, banks, settings, notify, fail, dataChanged, refreshAccounts, refreshBanks, askScope, category, dataVersion } = useApp()
  const [draft, setDraft] = useState(initial)
  // Nothing is chosen for the person: the file waits until they say which account it belongs to.
  const [accountId, setAccountId] = useState<number | 'new' | ''>('')
  const [name, setName] = useState('')
  const [kind, setKind] = useState<AccountKind | ''>('')
  // A new account goes to a bank of the list (the one the statement names, if any) or to a new bank.
  const [bankId, setBankId] = useState<number | 'new' | ''>(initial.suggestedBankId ?? '')
  const [bankName, setBankName] = useState(initial.bank ?? '')
  const [currency, setCurrency] = useState(banks.find((b) => b.id === initial.suggestedBankId)?.currency ?? (initial.currency || settings.currency))
  const [edits, setEdits] = useState<Map<number, DraftEdit>>(new Map())
  const [editingRow, setEditingRow] = useState<number | null>(null)
  const [busy, setBusy] = useState(false)
  const [editingColumns, setEditingColumns] = useState(false)

  useEffect(() => { void refreshAccounts(); void refreshBanks() }, [refreshAccounts, refreshBanks])

  const choose = async (account: number | 'new', newKind: AccountKind | '', bank: number | 'new' | '' = bankId, dateFormat: DateFormat | null = null) => {
    setAccountId(account)
    const a = accounts.find((x) => x.id === account)
    if (a) { setCurrency(a.currency); setKind(a.kind) }
    else setKind(newKind)
    // The file is read once its bank is known: the bank of the account, or the one chosen for the new account.
    if (account === 'new' && bank === '') return
    try {
      // Read with the bank's banking system and date format (or the format chosen here), checked against that account only.
      const now = await api.imports.choose(draft.id, account === 'new' ? null : account, account === 'new' && newKind !== '' ? newKind : null, typeof bank === 'number' ? bank : null, dateFormat)
      setDraft(now)
      // What was decided about the duplicates of one account says nothing about another's.
      if (account !== accountId) setEdits((prev) => new Map([...prev].map(([i, e]) => [i, draft.rows.some((r) => r.index === i && r.same) ? { ...e, include: null } : e])))
      // The statement itself shows a deferred debit card, as it shows its bank.
      if (account === 'new' && newKind === '' && now.deferredCard) setKind('deferredBank')
    } catch (e) {
      fail(e)
    }
  }

  const chooseBank = (b: number | 'new') => {
    setBankId(b)
    const found = banks.find((x) => x.id === b)
    if (found) setCurrency(found.currency)
    void choose('new', kind, b)
  }

  const system = accountId === 'new' ? banks.find((b) => b.id === bankId)?.system ?? settings.newBankSystem : 'northAmerica'
  const kindLabel = (k: AccountKind, s = system) => accountKinds(s).find((x) => x.value === k)?.label ?? k
  const read = draft.dateFormat !== null
  const chosen = read && !draft.dateFormatMismatch && accountId !== '' && (accountId !== 'new' || (kind !== '' && bankId !== '' && (bankId !== 'new' || bankName.trim() !== '')))

  const edit = useCallback((index: number, change: Partial<DraftEdit>) => setEdits((prev) => {
    const next = new Map(prev)
    const current = next.get(index) ?? { index, brand: null, categoryId: null, include: null }
    next.set(index, { ...current, ...change })
    return next
  }), [])

  const include = useCallback((rows: Row[], keep: boolean) => setEdits((prev) => {
    const next = new Map(prev)
    for (const r of rows) {
      const current = next.get(r.index) ?? { index: r.index, brand: null, categoryId: null, include: null }
      next.set(r.index, { ...current, include: keep === !r.duplicate ? null : keep })
    }
    return next
  }), [])

  // Another file imported into the same account (or one deleted) changes which lines are already there.
  const seen = useRef(dataVersion)
  useEffect(() => {
    if (seen.current === dataVersion) return
    seen.current = dataVersion
    if (typeof accountId !== 'number' || draft.alreadyImported) return
    let live = true
    api.imports.choose(draft.id, accountId, null, null, null).then((now) => { if (live) setDraft(now) }, (e) => { if (live) fail(e) })
    return () => { live = false }
  }, [dataVersion, accountId, draft.id, draft.alreadyImported, fail])

  /** A new category for one line: for it only, or for every line of the same brand (and learned for later imports). */
  const changeCategory = useCallback(async (index: number, id: string, brandNow: string) => {
    const row = draft.rows.find((r) => r.index === index)
    if (!row) return
    const brand = brandNow
    const all = await askScope(brand, category(id).name)
    if (all === null) return
    setEdits((prev) => {
      const next = new Map(prev)
      const targets = all ? draft.rows.filter((r) => (prev.get(r.index)?.brand ?? r.brand).toLowerCase() === brand.toLowerCase()) : [row]
      for (const r of targets) {
        const current = next.get(r.index) ?? { index: r.index, brand: null, categoryId: null, include: null }
        next.set(r.index, { ...current, categoryId: id, allOfBrand: all })
      }
      return next
    })
  }, [draft.rows, askScope, category])

  // What the lines call: the same functions while the file's lines stay the same, so typing above them draws no line.
  const lineActions = useMemo<LineActions>(() => ({ edit, include, changeCategory, open: setEditingRow }), [edit, include, changeCategory])

  const included = useMemo(() => draft.rows.filter((r) => isIncluded(r, edits.get(r.index))), [draft.rows, edits])
  const duplicates = useMemo(() => draft.rows.filter((r) => r.same && !isIncluded(r, edits.get(r.index))).length, [draft.rows, edits])

  const commit = async () => {
    setBusy(true)
    try {
      const r = await api.imports.commit({
        draftId: draft.id,
        accountId: accountId === 'new' || accountId === '' ? null : accountId,
        newAccountName: accountId === 'new' ? name : null,
        currency,
        kind: kind === '' ? null : kind,
        edits: [...edits.values()],
        bankId: accountId === 'new' && typeof bankId === 'number' ? bankId : null,
        newBankName: accountId === 'new' && bankId === 'new' ? bankName.trim() : null,
      })
      notify(`${plural(r.added, 'operation')} imported` + (r.skippedDuplicates ? ` · ${r.skippedDuplicates} already there` : ''))
      dataChanged()
      onDone(true)
    } catch (e) {
      fail(e)
    } finally {
      setBusy(false)
    }
  }

  const discard = async () => {
    await api.imports.discard(draft.id).catch(() => undefined)
    onDone(false)
  }

  const period = read && draft.periodStart && draft.periodEnd ? `${shortDate(draft.periodStart)} – ${shortDate(draft.periodEnd)}` : null
  // A table not recognised needs its columns before anything is read; a total that differs is said once the file is read.
  const needsColumns = !draft.alreadyImported && (draft.status === 'noTransactions' || (read && draft.status === 'mismatch'))

  return (
    <Box data-draft={draft.fileName} sx={{ border: 1, borderColor: 'divider', borderRadius: '24px', bgcolor: 'background.paper', p: { xs: 2.5, md: 3 } }}>
      <Box sx={{ display: 'flex', alignItems: 'flex-start', gap: 2, flexWrap: 'wrap', mb: 2 }}>
        <Box sx={{ flex: '1 1 300px', minWidth: 0 }}>
          <Typography variant="h6" noWrap>{draft.fileName}</Typography>
          <Typography variant="body2" color="text.secondary">
            {[draft.bank, period, read ? plural(draft.rows.length, 'operation') : null].filter(Boolean).join(' · ')}
          </Typography>
        </Box>
        <Box sx={{ display: 'flex', gap: 1, flexWrap: 'wrap', alignItems: 'center' }}>
          {draft.usedOcr && <Chip size="small" icon={<DocumentScanner />} label="Scanned" variant="outlined" />}
          {draft.method === 'CSV' && <Chip size="small" label="CSV" variant="outlined" />}
          {draft.template && <Chip size="small" icon={<ViewColumn />} label={draft.template.name} variant="outlined" />}
          {(read || draft.alreadyImported) && <StatusChip draft={draft} currency={currency} />}
        </Box>
      </Box>

      {read && !draft.alreadyImported && <BalanceCheck draft={draft} currency={currency} />}
      {needsColumns && draft.pageCount > 0 && (
        <Alert
          severity={draft.status === 'mismatch' ? 'warning' : 'error'}
          sx={{ mb: 2 }}
          action={<Button color="inherit" size="small" startIcon={<ViewColumn />} onClick={() => setEditingColumns(true)}>Set columns</Button>}
        >
          {draft.status === 'mismatch'
            ? `The operations add up to ${money(draft.computedClosing ?? 0, currency)}, the statement says ${money(draft.closing ?? 0, currency)}.`
            : 'The table of this statement was not recognised.'}
        </Alert>
      )}

      {!draft.alreadyImported && (draft.rows.length > 0 || draft.dateFormatMismatch) && (
        <>
          <Box sx={{ display: 'flex', gap: 1.5, flexWrap: 'wrap', mb: 2 }}>
            <TextField
              select
              size="small"
              label="Account"
              value={accountId}
              error={accountId === ''}
              onChange={(e) => void choose(e.target.value === 'new' ? 'new' : Number(e.target.value), '')}
              sx={{ minWidth: 280 }}
              slotProps={{ select: { displayEmpty: true, renderValue: (v) => v === '' ? 'Choose the account' : v === 'new' ? 'New account' : accounts.find((a) => a.id === v)?.name ?? '' }, inputLabel: { shrink: true } }}
            >
              {accounts.map((a) => (
                <MenuItem key={a.id} value={a.id}>
                  <Box sx={{ flex: 1 }}>{a.name}</Box>
                  <Typography variant="body2" color="text.secondary" sx={{ ml: 2 }}>{kindLabel(a.kind, a.system)} · {a.currency}</Typography>
                </MenuItem>
              ))}
              <MenuItem value="new">New account</MenuItem>
            </TextField>
            {accountId === 'new' && (
              <>
                <TextField
                  select
                  size="small"
                  label="Bank"
                  value={bankId}
                  error={bankId === ''}
                  onChange={(e) => chooseBank(e.target.value === 'new' ? 'new' : Number(e.target.value))}
                  sx={{ width: 230 }}
                  slotProps={{ select: { displayEmpty: true, renderValue: (v) => v === '' ? 'Choose the bank' : v === 'new' ? 'New bank' : banks.find((b) => b.id === v)?.name ?? '' }, inputLabel: { shrink: true } }}
                >
                  {banks.map((b) => <MenuItem key={b.id} value={b.id}>{b.name}</MenuItem>)}
                  <MenuItem value="new">New bank</MenuItem>
                </TextField>
                {bankId === 'new' && (
                  <TextField size="small" label="Bank name" value={bankName} error={bankName.trim() === ''} onChange={(e) => setBankName(e.target.value)} sx={{ width: 220 }} slotProps={{ inputLabel: { shrink: true } }} />
                )}
                <TextField
                  select
                  size="small"
                  label="Type"
                  value={kind}
                  error={kind === ''}
                  onChange={(e) => void choose('new', e.target.value as AccountKind)}
                  sx={{ width: system === 'france' ? 340 : 210 }}
                  slotProps={{ select: { displayEmpty: true, renderValue: (v) => v === '' ? 'Choose the type' : kindLabel(v as AccountKind) }, inputLabel: { shrink: true } }}
                >
                  {accountKinds(system).map((k) => <MenuItem key={k.value} value={k.value}>{k.label}</MenuItem>)}
                </TextField>
                <TextField size="small" label="Name" value={name} placeholder={draft.defaultAccountName} onChange={(e) => setName(e.target.value)} sx={{ minWidth: 260, flex: '1 1 260px' }} slotProps={{ inputLabel: { shrink: true } }} />
                <TextField select size="small" label="Currency" value={currency} onChange={(e) => setCurrency(e.target.value)} sx={{ width: 110 }}>
                  {[...new Set([currency, ...currencies])].map((c) => <MenuItem key={c} value={c}>{c}</MenuItem>)}
                </TextField>
              </>
            )}
            {read && (
              <TextField
                select
                size="small"
                label="Date format"
                value={draft.dateFormat ?? ''}
                error={!!draft.dateFormatMismatch}
                onChange={(e) => void choose(accountId === '' ? 'new' : accountId, kind, bankId, e.target.value as DateFormat)}
                sx={{ width: 150 }}
                slotProps={{ htmlInput: { 'data-date-format': '' } }}
              >
                {dateFormats.map((f) => <MenuItem key={f.value} value={f.value}>{f.label}</MenuItem>)}
              </TextField>
            )}
          </Box>
          {draft.dateFormatMismatch && <Alert severity="warning" sx={{ mb: 2 }} data-date-format-mismatch>{draft.dateFormatMismatch}</Alert>}

          {read && accountId !== 'new' && <DuplicateLines rows={draft.rows} edits={edits} currency={currency} dateFormat={settings.dateFormat} actions={lineActions} />}
          {read && <DraftLines rows={draft.rows} edits={edits} currency={currency} dateFormat={settings.dateFormat} actions={lineActions} />}
          {(() => {
            const r = editingRow === null ? undefined : draft.rows.find((x) => x.index === editingRow)
            const e = r && edits.get(r.index)
            return (
              <DraftRowDialog
                row={r ? { label: r.label, brand: e?.brand ?? r.brand, categoryId: e?.categoryId ?? r.categoryId, include: isIncluded(r, e) } : null}
                onClose={() => setEditingRow(null)}
                onSave={(change) => {
                  if (!r) return
                  edit(r.index, { brand: change.brand })
                  include([r], change.include)
                  if (change.categoryId !== (e?.categoryId ?? r.categoryId)) void changeCategory(r.index, change.categoryId, change.brand)
                }}
              />
            )
          })()}
        </>
      )}

      <Box sx={{ display: 'flex', alignItems: 'center', gap: 1, mt: 2.5, flexWrap: 'wrap' }}>
        {!draft.alreadyImported && draft.pageCount > 0 && (
          <Button startIcon={<ViewColumn />} onClick={() => setEditingColumns(true)}>Columns</Button>
        )}
        <Box sx={{ flex: 1 }} />
        {duplicates > 0 && !draft.alreadyImported && (
          <Typography variant="body2" color="text.secondary" sx={{ mr: 1 }}>{duplicates} already imported</Typography>
        )}
        <Button onClick={() => void discard()}>{draft.alreadyImported ? 'Close' : 'Discard'}</Button>
        {!draft.alreadyImported && (
          <Button variant="contained" disabled={busy || !chosen || included.length === 0} onClick={() => void commit()}>
            {read ? `Import ${plural(included.length, 'operation')}` : 'Import'}
          </Button>
        )}
      </Box>

      {editingColumns && (
        <TemplateEditor
          draft={draft}
          currency={currency}
          onClose={(next) => { setEditingColumns(false); if (next) { setDraft(next); setEdits(new Map()) } }}
        />
      )}
    </Box>
  )
}
