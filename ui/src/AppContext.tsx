import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { Alert, Box, Button, Dialog, DialogActions, DialogContent, DialogTitle, Snackbar, Typography } from '@mui/material'
import { api, type Account, type Bank, type Category, type InitInfo, type RegionPreset, type Settings, type SetupChoice, type Tag, type TagData } from './api'
import { categoryTree, savedOrder, type TreeEntry } from './components/order'
import { pageOpened, record } from './actionLog'
import { setAmountsHidden } from './mask'
import { setAmountFormat } from './currency'

export type Page = 'statements' | 'analytics' | 'logs' | 'calendar' | 'import' | 'settings'

interface Toast {
  key: number
  message: string
  severity: 'success' | 'info' | 'warning' | 'error'
  actions?: { label: string; run: () => void }[]
}

interface AppState {
  info: InitInfo
  settings: Settings
  setSetting: (key: string, value: string) => Promise<void>
  /** The person's region (Canada when none was chosen: a database from before the regions). */
  region: RegionPreset
  /** The installation steps are shown: at the first start until they are done, or opened from Settings. */
  setup: boolean
  openSetup: () => void
  closeSetup: () => void
  finishSetup: (choice: SetupChoice) => Promise<void>
  categories: Category[]
  setCategories: (list: Category[]) => void
  /** Every category as a tree, in the person's order. */
  tree: TreeEntry[]
  category: (id: string) => Category
  /** Every tag, in the person's order, and the tags of each category itself. */
  tags: Tag[]
  categoryTags: Record<string, number[]>
  tag: (id: number) => Tag | undefined
  /** Takes the tags the engine sends back after a change, and lets every view reload. */
  setTagData: (data: TagData) => void
  accounts: Account[]
  refreshAccounts: () => Promise<void>
  banks: Bank[]
  refreshBanks: () => Promise<void>
  /** Folder of the database (it can be moved). */
  dataFolder: string
  setDataFolder: (folder: string) => void
  /** The log file (it can be moved). */
  logFile: string
  setLogFile: (file: string) => void
  /** Increases whenever stored data changes, so every view reloads what it shows. */
  dataVersion: number
  dataChanged: () => void
  notify: (message: string, severity?: Toast['severity'], actions?: Toast['actions']) => void
  fail: (error: unknown) => void
  page: Page
  /** Opens a page; view: a part of it to show ("rates": Settings > Definitions > Exchange rates). */
  go: (page: Page, view?: string) => void
  /** The part of the page asked for with go(), taken by the page once. */
  view: string | null
  takeView: () => void
  /**
   * Asks whether a new category is for this operation only (false) or for every operation of the brand, past and
   * future (true). Null when the person cancels.
   */
  askScope: (brand: string, categoryName: string) => Promise<boolean | null>
}

const Ctx = createContext<AppState | null>(null)

export function useApp(): AppState {
  const v = useContext(Ctx)
  if (!v) throw new Error('useApp outside provider')
  return v
}

export function AppProvider({ info, children, onTheme }: { info: InitInfo; children: ReactNode; onTheme: (t: 'light' | 'dark') => void }) {
  // The amounts are hidden from the first drawing when they were hidden when the app was closed.
  const [settings, setSettings] = useState<Settings>(() => {
    setAmountsHidden(info.settings.hideAmounts === 'true')
    setAmountFormat(info.settings.amountFormat)
    return info.settings
  })
  const takeSettings = useCallback((next: Settings) => { setAmountFormat(next.amountFormat); setSettings(next) }, [])
  const region = info.regions.find((r) => r.id === settings.region) ?? info.regions[0]
  const [setupOpened, setSetupOpened] = useState(false)
  const setup = info.installing || setupOpened || settings.setupDue === 'true'
  const openSetup = useCallback(() => setSetupOpened(true), [])
  const closeSetup = useCallback(() => setSetupOpened(false), [])
  const [accounts, setAccounts] = useState<Account[]>([])
  const [banks, setBanks] = useState<Bank[]>([])
  const [categories, setCategories] = useState<Category[]>(info.categories)
  const [tagData, setTagDataState] = useState<TagData>(info.tags)
  const [dataFolder, setDataFolder] = useState(info.dataFolder)
  const [logFile, setLogFile] = useState(info.logFile)
  const [dataVersion, setDataVersion] = useState(0)
  const [page, setPage] = useState<Page>('statements')
  const [view, setView] = useState<string | null>(null)
  const go = useCallback((p: Page, v?: string) => {
    pageOpened(p, v ?? null)
    setPage(p)
    setView(v ?? null)
  }, [])
  const takeView = useCallback(() => setView(null), [])
  const [toast, setToast] = useState<Toast | null>(null)
  const counter = useRef(0)
  const [scope, setScope] = useState<{ brand: string; category: string; resolve: (v: boolean | null) => void } | null>(null)

  const askScope = useCallback((brand: string, categoryName: string) => new Promise<boolean | null>((resolve) => {
    setScope({ brand, category: categoryName, resolve })
  }), [])
  const answer = (v: boolean | null) => { scope?.resolve(v); setScope(null) }

  const byId = useMemo(() => new Map(categories.map((c) => [c.id, c])), [categories])
  const tagById = useMemo(() => new Map(tagData.tags.map((t) => [t.id, t])), [tagData])
  const setTagData = useCallback((data: TagData) => { setTagDataState(data); setDataVersion((v) => v + 1) }, [])
  const tree = useMemo(() => categoryTree(categories, savedOrder(settings, 'categories')), [categories, settings])

  const notify = useCallback((message: string, severity: Toast['severity'] = 'success', actions?: Toast['actions']) => {
    record('toast', { severity, message, actions: actions?.map((a) => a.label) ?? [] }, 'app', severity === 'error' ? 'error' : severity === 'warning' ? 'warning' : 'info')
    setToast({ key: ++counter.current, message, severity, actions })
  }, [])

  const fail = useCallback((error: unknown) => {
    // The error as it is (with its stack), then the message shown.
    record('fail', { error: error instanceof Error ? error : String(error) }, 'app', 'error')
    notify(error instanceof Error ? error.message : String(error), 'error')
  }, [notify])

  const refreshAccounts = useCallback(async () => {
    setAccounts(await api.accounts.list())
  }, [])

  const refreshBanks = useCallback(async () => {
    setBanks(await api.banks.list())
  }, [])

  const setSetting = useCallback(async (key: string, value: string) => {
    try {
      const next = await api.setSetting(key, value)
      takeSettings(next)
      if (key === 'theme') onTheme(value === 'dark' ? 'dark' : 'light')
    } catch (e) {
      fail(e)
    }
  }, [fail, onTheme, takeSettings])

  const dataChanged = useCallback(() => {
    setDataVersion((v) => v + 1)
    void refreshAccounts()
    void refreshBanks()
  }, [refreshAccounts, refreshBanks])

  const finishSetup = useCallback(async (choice: SetupChoice) => {
    try {
      takeSettings(await api.finishSetup(choice))
      setSetupOpened(false)
      dataChanged()
    } catch (e) {
      fail(e)
    }
  }, [takeSettings, dataChanged, fail])

  // Exchange rates of the chosen source: downloaded again every day (checked at start and at each new day; a source chosen
  // in Settings is downloaded there at once, which checks it); the periods are drawn again with them.
  // Not while the app is installed: that window closes a moment later.
  const lastSource = useRef(settings.ratesSource)
  useEffect(() => {
    if (info.installing) return
    const changed = lastSource.current !== settings.ratesSource
    lastSource.current = settings.ratesSource
    let again = 0
    let stopped = false
    const check = () => api.rates.ensure().then((r) => {
      if (r.updated) setDataVersion((v) => v + 1)
      // Not downloaded (no Internet, the bank's server down): tried again ten minutes later, until it is.
      window.clearTimeout(again)
      if (r.status.error && !stopped) again = window.setTimeout(() => void check(), 600_000)
    }, () => undefined)
    if (changed) setDataVersion((v) => v + 1)
    else void check()
    // Then once a day, at the first minute of each new day while the app stays open.
    let daily = 0
    const tomorrow = () => {
      const at = new Date()
      at.setHours(24, 1, 0, 0)
      daily = window.setTimeout(() => { void check(); tomorrow() }, at.getTime() - Date.now())
    }
    tomorrow()
    return () => { stopped = true; clearTimeout(daily); clearTimeout(again) }
  }, [settings.ratesSource, info.installing])

  // Calendars of holidays: downloaded again every day too (checked at start and every hour); the periods and the
  // calendar are drawn again when a checked one changed.
  useEffect(() => {
    if (info.installing) return
    const check = () => api.holidays.ensure().then((r) => { if (r.updated) setDataVersion((v) => v + 1) }, () => undefined)
    void check()
    const hourly = setInterval(() => void check(), 3600_000)
    return () => clearInterval(hourly)
  }, [info.installing])

  const category = useCallback((id: string) => byId.get(id) ?? byId.get('other') ?? categories[0], [byId, categories])
  const tag = useCallback((id: number) => tagById.get(id), [tagById])

  // One value for every view, made again only when something in it changes: a message shown or closed, or a dialog
  // opened, no longer draws every period and table again.
  const value = useMemo<AppState>(() => ({
    info,
    settings,
    setSetting,
    region,
    setup,
    openSetup,
    closeSetup,
    finishSetup,
    categories,
    setCategories,
    tree,
    category,
    tags: tagData.tags,
    categoryTags: tagData.categoryTags,
    tag,
    setTagData,
    accounts,
    refreshAccounts,
    banks,
    refreshBanks,
    dataFolder,
    setDataFolder,
    logFile,
    setLogFile,
    dataVersion,
    dataChanged,
    notify,
    fail,
    page,
    go,
    view,
    takeView,
    askScope,
  }), [info, settings, setSetting, region, setup, openSetup, closeSetup, finishSetup, categories, tree, category, tagData, tag, setTagData, accounts, refreshAccounts, banks, refreshBanks, dataFolder,
    logFile, dataVersion, dataChanged, notify, fail, page, go, view, takeView, askScope])

  return (
    <Ctx.Provider value={value}>
      {children}
      <Dialog open={scope !== null} onClose={() => answer(null)} maxWidth="xs" fullWidth data-scope-dialog>
        <DialogTitle>Change the category to “{scope?.category}”</DialogTitle>
        <DialogContent>
          <Typography color="text.secondary">
            For this operation only, or for every “{scope?.brand}” operation? Every operation also covers the ones already saved and the
            ones you will import later.
          </Typography>
        </DialogContent>
        <DialogActions sx={{ px: 3, pb: 2.5, flexWrap: 'wrap', gap: 1 }}>
          <Button onClick={() => answer(null)}>Cancel</Button>
          <Box sx={{ flex: 1 }} />
          <Button variant="outlined" onClick={() => answer(false)}>Only this one</Button>
          <Button variant="contained" onClick={() => answer(true)} sx={{ ml: '0 !important' }}>All “{scope?.brand}”</Button>
        </DialogActions>
      </Dialog>
      <Snackbar
        key={toast?.key}
        open={toast !== null}
        autoHideDuration={toast?.actions ? 9000 : 4500}
        onClose={(_, reason) => { if (reason !== 'clickaway') setToast(null) }}
        anchorOrigin={{ vertical: 'bottom', horizontal: 'center' }}
      >
        {toast ? (
          <Alert
            severity={toast.severity}
            variant="filled"
            onClose={() => setToast(null)}
            sx={{ alignItems: 'center', minWidth: 320, boxShadow: '0 10px 30px rgba(0,0,0,.18)' }}
            action={toast.actions?.map((a) => (
              <Button key={a.label} color="inherit" size="small" onClick={() => { a.run(); setToast(null) }} sx={{ fontWeight: 650 }}>
                {a.label}
              </Button>
            ))}
          >
            {toast.message}
          </Alert>
        ) : undefined}
      </Snackbar>
    </Ctx.Provider>
  )
}
