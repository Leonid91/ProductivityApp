import { useEffect, useState } from 'react'
import { Box, Button, ButtonBase, Chip, MenuItem, Step, StepLabel, Stepper, TextField, Typography, alpha } from '@mui/material'
import Check from '@mui/icons-material/CheckRounded'
import { api, type BankingSystem, type HolidayCalendar, type RateSource, type RegionPreset, type SupportedCountry } from '../api'
import { useApp } from '../AppContext'
import { AppMark } from '../components/WindowChrome'
import { CurrencySelect, Row, systems, weekStarts } from '../components/settingRows'
import { amountFormats, amountSample } from '../currency'
import { formatExample } from '../format'

const steps = ['Region', 'Money', 'Display'] as const

/** What the steps choose. */
interface Choice {
  region: string; currency: string; ratesSource: string; system: BankingSystem; banks: string[]
  dateFormat: string; amountFormat: string; calendarFirstDay: string; weekendDays: string; hoursPerWeek: string; holidays: string[]
}

/** Several values to tick, each in one click. */
function Ticks({ options, chosen, fixed = [], onChange }: { options: { value: string; label: string }[]; chosen: string[]; fixed?: string[]; onChange: (v: string[]) => void }) {
  return (
    <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 1, justifyContent: 'flex-end', maxWidth: 440 }}>
      {options.map((o) => {
        const on = chosen.includes(o.value)
        return (
          <Chip key={o.value} data-tick={o.value} label={o.label} icon={on ? <Check /> : undefined} color={on ? 'primary' : 'default'} variant={on ? 'filled' : 'outlined'}
            disabled={fixed.includes(o.value)} role="checkbox" aria-checked={on} onClick={() => onChange(on ? chosen.filter((v) => v !== o.value) : [...chosen, o.value])} />
        )
      })}
    </Box>
  )
}

function RegionCard({ region, chosen, onChoose }: { region: RegionPreset; chosen: boolean; onChoose: () => void }) {
  return (
    <ButtonBase data-region-choice={region.id} role="radio" aria-checked={chosen} onClick={onChoose}
      sx={(t) => ({
        flex: '1 1 0', display: 'grid', gap: 1, justifyItems: 'start', justifyContent: 'start', textAlign: 'left', p: 3, borderRadius: '20px', border: 2, borderColor: chosen ? 'primary.main' : 'divider',
        bgcolor: chosen ? alpha(t.palette.primary.main, t.palette.mode === 'dark' ? 0.14 : 0.06) : 'background.paper', '&:hover': { borderColor: chosen ? 'primary.main' : 'text.disabled' },
        '&:focus-visible': { outline: `2px solid ${t.palette.primary.main}`, outlineOffset: 2 },
      })}>
      <Typography variant="h5">{region.name}</Typography>
      <Box className="tnum" sx={{ display: 'grid', gap: 0.25, color: 'text.secondary', fontSize: 14 }}>
        <span>{region.currency}</span>
        <span>{amountSample(region.amountFormat, region.currency)}</span>
        <span>{formatExample(region.dateFormat)}</span>
      </Box>
    </ButtonBase>
  )
}

/**
 * The installation steps, the same on every system: shown by the app when it opens for the first time (and again from
 * Settings > General > Region). The region chosen fills in the next two steps: its currency, exchange rates, banking
 * system and banks, then how dates, amounts, weeks and holidays are shown; each can be changed before it is finished.
 */
export function RegionSetup() {
  const { info, settings, banks, refreshBanks, closeSetup, finishSetup, fail } = useApp()
  const first = settings.setupDue === 'true'
  const [step, setStep] = useState(0)
  const [busy, setBusy] = useState(false)
  const [sources, setSources] = useState<RateSource[] | null>(null)
  const [calendars, setCalendars] = useState<HolidayCalendar[]>([])
  const [countries, setCountries] = useState<SupportedCountry[]>([])
  const [choice, setChoice] = useState<Choice | null>(null)
  useEffect(() => {
    void refreshBanks()
    // What is in use, when the steps are opened again; nothing is chosen the first time.
    Promise.all([api.rates.sources(), api.holidays.calendars(), api.banks.supported()]).then(([s, h, c]) => {
      setSources(s)
      setCalendars(h)
      setCountries(c)
      if (!first && settings.region) setChoice({
        region: settings.region, currency: settings.currency, ratesSource: settings.ratesSource, system: settings.newBankSystem as BankingSystem, banks: [],
        dateFormat: settings.dateFormat, amountFormat: settings.amountFormat, calendarFirstDay: settings.calendarFirstDay, weekendDays: settings.weekendDays,
        hoursPerWeek: settings.hoursPerWeek, holidays: h.filter((x) => x.active).map((x) => x.id),
      })
    }, fail)
  }, []) // eslint-disable-line react-hooks/exhaustive-deps
  if (!sources) return null

  const set = (change: Partial<Choice>) => setChoice((c) => c && { ...c, ...change })
  const choose = (r: RegionPreset) => setChoice({
    region: r.id, currency: r.currency, ratesSource: (sources.find((s) => s.format === r.ratesSource) ?? sources[0])?.id ?? '', system: r.system, banks: first ? r.banks : [],
    dateFormat: r.dateFormat, amountFormat: r.amountFormat, calendarFirstDay: r.calendarFirstDay, weekendDays: r.weekendDays, hoursPerWeek: r.hoursPerWeek,
    holidays: r.holidays.filter((id) => calendars.some((c) => c.id === id)),
  })
  // Opened again: the banks already in the person's list stay in it.
  const kept = first ? [] : banks.map((b) => b.name)
  const offered = countries.find((c) => c.code === choice?.region)?.banks ?? []
  const finish = () => {
    if (!choice) return
    setBusy(true)
    const { region, currency, ratesSource, system, dateFormat, amountFormat, calendarFirstDay, weekendDays, hoursPerWeek, holidays } = choice
    void finishSetup({
      settings: { region, currency, ...(ratesSource ? { ratesSource } : {}), newBankSystem: system, dateFormat, amountFormat, calendarFirstDay, weekendDays, hoursPerWeek },
      holidays,
      banks: choice.banks,
    }).finally(() => setBusy(false))
  }
  const select = (value: string, onChange: (v: string) => void, options: { value: string; label: string }[], field: string) => (
    <TextField select size="small" value={value} onChange={(e) => onChange(e.target.value)} sx={{ width: 260 }} slotProps={{ htmlInput: { 'data-setup': field } }}>
      {options.map((o) => <MenuItem key={o.value} value={o.value}>{o.label}</MenuItem>)}
    </TextField>
  )
  return (
    <Box data-setup-step={steps[step]} sx={{ flex: 1, minHeight: 0, overflow: 'auto', display: 'grid', justifyItems: 'center', alignContent: 'start', px: 3, pt: 'max(24px, 12vh)', pb: 4 }}>
      <Box sx={{ width: '100%', maxWidth: 760, display: 'grid', gap: 3.5 }}>
        <Box sx={{ display: 'flex', alignItems: 'center', gap: 1.75 }}>
          <AppMark size={36} />
          <Typography variant="h4">Set up Finances</Typography>
        </Box>
        <Stepper activeStep={step}>
          {steps.map((s) => <Step key={s}><StepLabel>{s}</StepLabel></Step>)}
        </Stepper>
        {step === 0 && (
          <Box role="radiogroup" aria-label="Region" sx={{ display: 'flex', gap: 2 }}>
            {info.regions.map((r) => <RegionCard key={r.id} region={r} chosen={choice?.region === r.id} onChoose={() => choose(r)} />)}
          </Box>
        )}
        {step > 0 && choice && (
          <Box sx={{ border: 1, borderColor: 'divider', borderRadius: '24px', bgcolor: 'background.paper', px: 3, py: 1 }}>
            {step === 1 && (
              <>
                <Row label="Main currency"><CurrencySelect value={choice.currency} onChange={(currency) => set({ currency })} width={260} /></Row>
                <Row label="Exchange rates">{select(choice.ratesSource, (ratesSource) => set({ ratesSource }), sources.map((s) => ({ value: s.id, label: s.name })), 'ratesSource')}</Row>
                <Row label="Banking system">{select(choice.system, (v) => set({ system: v as BankingSystem }), systems, 'system')}</Row>
                <Row label="Your banks">
                  <Ticks options={offered.map((b) => ({ value: b.name, label: b.name }))} chosen={[...choice.banks, ...kept]} fixed={kept} onChange={(v) => set({ banks: v.filter((n) => !kept.includes(n)) })} />
                </Row>
              </>
            )}
            {step === 2 && (
              <>
                <Row label="Date format">{select(choice.dateFormat, (dateFormat) => set({ dateFormat }), info.dateFormats.map((f) => ({ value: f, label: formatExample(f) })), 'dateFormat')}</Row>
                <Row label="Amounts">{select(choice.amountFormat, (amountFormat) => set({ amountFormat }), amountFormats.map((f) => ({ value: f, label: amountSample(f, choice.currency) })), 'amountFormat')}</Row>
                <Row label="Week starts on">{select(choice.calendarFirstDay, (calendarFirstDay) => set({ calendarFirstDay }), weekStarts, 'calendarFirstDay')}</Row>
                <Row label="Holidays">
                  <Ticks options={calendars.map((c) => ({ value: c.id, label: c.location }))} chosen={choice.holidays} onChange={(holidays) => set({ holidays })} />
                </Row>
                <Row label="Hours worked per week">
                  {select(choice.hoursPerWeek, (hoursPerWeek) => set({ hoursPerWeek }), [...new Set([choice.hoursPerWeek, '35', '37', '39', '40'])].sort((a, b) => Number(a) - Number(b)).map((h) => ({ value: h, label: `${h} hours` })), 'hoursPerWeek')}
                </Row>
              </>
            )}
          </Box>
        )}
        <Box sx={{ display: 'flex', gap: 1.5 }}>
          {!first && <Button onClick={closeSetup}>Cancel</Button>}
          <Box sx={{ flex: 1 }} />
          {step > 0 && <Button onClick={() => setStep(step - 1)}>Back</Button>}
          {step < 2
            ? <Button variant="contained" data-setup-next disabled={!choice} onClick={() => setStep(step + 1)}>Next</Button>
            : <Button variant="contained" data-setup-finish disabled={!choice || busy} onClick={finish}>Finish</Button>}
        </Box>
      </Box>
    </Box>
  )
}
