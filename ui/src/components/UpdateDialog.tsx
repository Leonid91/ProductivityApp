import { useCallback, useEffect, useRef, useState } from 'react'
import { Box, Button, Dialog, DialogActions, DialogContent, DialogTitle, LinearProgress, Typography } from '@mui/material'
import ArrowForward from '@mui/icons-material/ArrowForwardRounded'
import { api, type UpdateProgress, type UpdateStatus } from '../api'
import { on } from '../bridge'
import { useApp } from '../AppContext'

/** What the pop-up shows (null: closed). */
type Step =
  | { kind: 'checking' }
  | { kind: 'latest'; version: string }
  | { kind: 'available'; status: UpdateStatus }
  | { kind: 'working'; status: UpdateStatus; progress: UpdateProgress }
  | { kind: 'failed'; title: string; message: string }

export interface Update {
  step: Step | null
  /** A newer version is published. */
  available: boolean
  /** The menu's Update button: checks now, and says what was found. */
  ask: () => void
  install: (status: UpdateStatus) => void
  cancel: () => void
  close: () => void
}

const messageOf = (e: unknown) => (e instanceof Error ? e.message : String(e))
const DAY = 24 * 3600_000

/**
 * The updates of the app: checked when it opens and once a day after. A new version is proposed once by itself; after
 * "Later", the menu's button (marked with a dot) still proposes it.
 */
export function useUpdate(): Update {
  const { info, settings, setSetting, notify } = useApp()
  const [step, setStep] = useState<Step | null>(null)
  const [found, setFound] = useState<UpdateStatus | null>(null)
  const later = useRef(settings.updateLater)
  useEffect(() => { later.current = settings.updateLater }, [settings.updateLater])
  /** The check asked for last: the answer of one closed or asked again before is not shown. */
  const asked = useRef(0)

  useEffect(() => {
    if (info.update?.failed) notify(info.update.failed, 'error')
    else if (info.update?.from) notify(`Updated from version ${info.update.from} to ${info.version}`)
  }, [info, notify])

  useEffect(() => {
    // By itself, only a new version is said: no answer (no Internet) is not the person's concern here.
    const check = () => api.updates.check().then((status) => {
      setFound(status)
      if (status.available && later.current !== status.latest) setStep((now) => now ?? { kind: 'available', status })
    }, () => undefined)
    void check()
    const daily = window.setInterval(() => void check(), DAY)
    return () => window.clearInterval(daily)
  }, [])

  useEffect(() => on<UpdateProgress>('updates.progress', (progress) => setStep((now) => (now?.kind === 'working' ? { ...now, progress } : now))), [])

  const ask = useCallback(() => {
    const mine = ++asked.current
    setStep({ kind: 'checking' })
    api.updates.check().then((status) => {
      setFound(status)
      if (mine === asked.current) setStep(status.available ? { kind: 'available', status } : { kind: 'latest', version: status.current })
    }, (e) => { if (mine === asked.current) setStep({ kind: 'failed', title: 'Updates could not be checked', message: messageOf(e) }) })
  }, [])

  const close = useCallback(() => {
    asked.current++
    if (step?.kind === 'available' && later.current !== step.status.latest) void setSetting('updateLater', step.status.latest)
    setStep(null)
  }, [step, setSetting])

  const install = useCallback((status: UpdateStatus) => {
    setStep({ kind: 'working', status, progress: { stage: 'download', received: 0, total: status.size } })
    // Installed: the window closes by itself, and the new version opens.
    api.updates.install().then((r) => { if (!r.installed) setStep(null) },
      (e) => setStep({ kind: 'failed', title: 'The update was not installed', message: messageOf(e) }))
  }, [])

  const cancel = useCallback(() => void api.updates.cancel(), [])

  return { step, available: found?.available ?? false, ask, install, cancel, close }
}

const megabytes = (bytes: number) => `${Math.round(bytes / 1048576)} MB`

/** From the version in use to the new one. */
function Versions({ status }: { status: UpdateStatus }) {
  return (
    <Box data-update-versions sx={{ display: 'flex', alignItems: 'center', justifyContent: 'center', gap: 2.5, py: 1.5 }}>
      {([['Current', status.current], ['New', status.latest]] as const).map(([label, version], i) => (
        <Box key={label} sx={{ display: 'contents' }}>
          {i > 0 && <ArrowForward sx={{ color: 'text.secondary' }} />}
          <Box sx={{ textAlign: 'center' }}>
            <Typography sx={{ fontSize: 12, color: 'text.secondary' }}>{label}</Typography>
            <Typography sx={{ fontSize: 24, fontWeight: 650, color: i > 0 ? 'primary.main' : 'text.primary' }}>{version}</Typography>
          </Box>
        </Box>
      ))}
    </Box>
  )
}

export function UpdateDialog({ update }: { update: Update }) {
  const { step, install, cancel, close } = update
  // What was shown stays while the pop-up fades away.
  const last = useRef<Step | null>(null)
  useEffect(() => { if (step) last.current = step }, [step])
  const shown = step ?? last.current
  if (!shown) return null
  const working = shown.kind === 'working'
  const title = {
    checking: 'Checking for updates', latest: 'No update available', available: 'New version available', working: 'Updating',
    failed: shown.kind === 'failed' ? shown.title : '',
  }[shown.kind]
  return (
    <Dialog open={step !== null} onClose={() => { if (!working) close() }} maxWidth="xs" fullWidth data-update-dialog={shown.kind}>
      <DialogTitle>{title}</DialogTitle>
      <DialogContent>
        {shown.kind === 'checking' && <LinearProgress sx={{ my: 1.5 }} />}
        {shown.kind === 'latest' && <Typography color="text.secondary">Version {shown.version} is the latest.</Typography>}
        {shown.kind === 'failed' && <Typography color="text.secondary">{shown.message}</Typography>}
        {shown.kind === 'available' && (
          <>
            <Versions status={shown.status} />
            <Typography color="text.secondary" sx={{ textAlign: 'center' }}>The app will close and open again.</Typography>
          </>
        )}
        {shown.kind === 'working' && (
          <>
            <Versions status={shown.status} />
            {shown.progress.stage === 'download'
              ? <LinearProgress variant="determinate" value={shown.progress.total > 0 ? Math.min(100, (100 * shown.progress.received) / shown.progress.total) : 0} />
              : <LinearProgress />}
            <Typography color="text.secondary" sx={{ mt: 1, fontSize: 13 }}>
              {shown.progress.stage === 'download' ? `Downloading: ${megabytes(shown.progress.received)} of ${megabytes(shown.progress.total)}` : 'Installing'}
            </Typography>
          </>
        )}
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2.5 }}>
        {(shown.kind === 'latest' || shown.kind === 'failed') && <Button variant="contained" onClick={close}>OK</Button>}
        {shown.kind === 'checking' && <Button onClick={close}>Cancel</Button>}
        {shown.kind === 'available' && (
          <>
            <Button onClick={close}>Later</Button>
            <Button variant="contained" onClick={() => install(shown.status)}>Update</Button>
          </>
        )}
        {working && <Button onClick={cancel} disabled={shown.progress.stage !== 'download'}>Cancel</Button>}
      </DialogActions>
    </Dialog>
  )
}
