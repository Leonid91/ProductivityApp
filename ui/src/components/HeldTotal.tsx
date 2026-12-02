import { useEffect, useState } from 'react'
import { Box, Tooltip, Typography } from '@mui/material'
import WarningAmber from '@mui/icons-material/WarningAmberRounded'
import { api, type HeldIssueKind, type MoneyHeld } from '../api'
import { useApp } from '../AppContext'
import { formatDate, money } from '../format'
import { useAmountsHidden } from '../mask'

/** One short name per kind of issue: every row of the table is made from the issue's own data. */
const KIND: Record<HeldIssueKind, string> = {
  openingUnknown: 'Starting balance unknown',
  notVerified: 'Statement does not add up',
  gap: 'Days without a statement',
  noRate: 'No exchange rate',
  inTransit: 'Card payment in transit',
  accountNotImported: 'From an account not imported',
  cardNotImported: 'To a card not imported',
  heldElsewhere: 'Savings not imported',
}

const COLUMNS = ['Issue', 'Account', 'Amount', 'Dates', 'Operations', 'Waiting for']

/**
 * The money held now, at the top right of the window on every page: every imported account on the last day its data
 * covers, in the display currency. A warning beside it lists, on hover, what keeps it from being exact.
 */
export function HeldTotal() {
  const { dataVersion, settings } = useApp()
  useAmountsHidden()
  const [held, setHeld] = useState<MoneyHeld | null>(null)
  useEffect(() => {
    let live = true
    api.accounts.held().then((h) => { if (live) setHeld(h) }, () => undefined)
    return () => { live = false }
  }, [dataVersion, settings.currency])
  if (!held || held.accounts.length === 0) return null
  const format = settings.dateFormat
  const day = (d: string | null) => (d ? formatDate(d, format) : '')
  const grid = (columns: number) => ({ display: 'grid', gridTemplateColumns: `repeat(${columns}, auto)`, columnGap: 2, rowGap: 0.25, py: 0.25, whiteSpace: 'nowrap' })
  const issues = (
    <Box data-money-held-issues sx={grid(COLUMNS.length)}>
      {COLUMNS.map((c) => <Box key={c} component="span" sx={{ fontWeight: 600 }}>{c}</Box>)}
      {held.issues.map((i, n) => (
        <Box key={n} data-money-held-issue sx={{ display: 'contents' }}>
          <span>{KIND[i.kind]}</span>
          <span>{i.name}</span>
          <span className="tnum" style={{ textAlign: 'right' }}>{i.amount === 0 ? '' : money(i.amount, held.currency)}</span>
          <span>{i.from === null ? '' : i.to === null || i.to === i.from ? day(i.from) : `${day(i.from)} – ${day(i.to)}`}</span>
          <span className="tnum" style={{ textAlign: 'right' }}>{i.operations === 0 ? '' : i.operations}</span>
          <span>{i.others.map((id) => held.accounts.find((a) => a.id === id)).filter((a) => a !== undefined).map((a) => <div key={a.id}>{a.name} ({day(a.asOf)})</div>)}</span>
        </Box>
      ))}
    </Box>
  )
  const breakdown = (
    <Box data-money-held-accounts sx={grid(2)}>
      {held.accounts.map((a) => (
        <Box key={a.id} sx={{ display: 'contents' }}>
          <span>{a.name} <Box component="span" sx={{ opacity: 0.7 }}>({day(a.asOf)})</Box></span>
          <span className="tnum" style={{ textAlign: 'right' }}>{a.converted === null ? money(a.balance, a.currency) : money(a.converted, held.currency)}</span>
        </Box>
      ))}
      {held.inTransit !== 0 && (
        <>
          <span>Card payments in transit</span>
          <span className="tnum" style={{ textAlign: 'right' }}>{money(held.inTransit, held.currency, { sign: true })}</span>
        </>
      )}
    </Box>
  )
  return (
    <Box data-money-held className="no-drag" sx={{ display: 'flex', alignItems: 'center', gap: 0.75, px: 1.5, cursor: 'default' }}>
      {held.issues.length > 0 && (
        <Tooltip title={issues} slotProps={{ tooltip: { sx: { maxWidth: 'calc(100vw - 16px)', overflowX: 'auto', fontSize: 12.5 } } }}>
          <Box component="span" data-money-held-warning tabIndex={0} aria-label="The total is not exact" sx={{ display: 'grid', color: 'warning.main', '& svg': { fontSize: 19 } }}>
            <WarningAmber />
          </Box>
        </Tooltip>
      )}
      <Tooltip title={breakdown} slotProps={{ tooltip: { sx: { maxWidth: 'none', fontSize: 12.5 } } }}>
        <Box sx={{ display: 'flex', alignItems: 'baseline', gap: 0.75 }}>
          <Typography component="span" sx={{ fontSize: 12, color: 'text.secondary' }}>Total</Typography>
          <Typography data-money-held-total component="span" className="tnum" sx={{ fontSize: 14, fontWeight: 650 }}>{money(held.total, held.currency)}</Typography>
        </Box>
      </Tooltip>
    </Box>
  )
}
