import { invoke } from './bridge'

export type CategoryKind = 'expense' | 'income' | 'transfer'
export type Granularity = 'month' | 'year' | 'range'
export type ColumnRole = 'ignore' | 'date' | 'valueDate' | 'description' | 'debit' | 'credit' | 'amount' | 'balance' | 'category'
export type DateOrder = 'unknown' | 'dayMonth' | 'monthDay'
export type KindHint = 'auto' | 'bank' | 'creditCard'
/** deferredBank: a French current account with a deferred debit card (the purchases of a month taken on one day). */
export type AccountKind = 'bank' | 'creditCard' | 'savings' | 'deferredBank'
export type Verification = 'verified' | 'mismatch' | 'noBalances' | 'noTransactions'

/** parentId: the category it is nested in (null at the top); color: '#rrggbb' or null; builtIn: comes with the app (cannot be deleted). */
export interface Category { id: string; name: string; kind: CategoryKind; icon: string; parentId: string | null; color: string | null; builtIn: boolean }

export type Settings = Record<'region' | 'setupDue' | 'newBankSystem' | 'amountFormat' | 'currency' | 'dateFormat' | 'theme' | 'reportsFolder' | 'periodTransfers' | 'calendarHideCardPayments' | 'calendarHideTransfers' | 'calendarHideInvestments' | 'pieShowAllCategories' | 'pieShowAllBrands' | 'chartsTopLevel' | 'confirmCashEdits', string> & Record<string, string>

/** A tag the person made; operations counts the operations that carry it themselves (not through a category). */
export interface Tag { id: number; name: string; color: string | null; operations: number }
/** Every tag, and the tags each category gives to its operations (and to those of the categories nested in it). */
export interface TagData { tags: Tag[]; categoryTags: Record<string, number[]> }

export type BankingSystem = 'northAmerica' | 'france'
/** How a bank writes its dates; its files are read with it. */
export type DateFormat = 'dayMonthYear' | 'monthDayYear' | 'yearMonthDay'
export const dateFormats: { value: DateFormat; label: string }[] = [
  { value: 'dayMonthYear', label: 'DD/MM/YYYY' },
  { value: 'monthDayYear', label: 'MM/DD/YYYY' },
  { value: 'yearMonthDay', label: 'YYYY-MM-DD' },
]

/** dateFormat: null when adding a bank, for the format of its country and banking system. */
export interface Bank { id: number; name: string; country: string; system: BankingSystem; currency: string; dateFormat: DateFormat | null }
/** A bank read by itself: made and tested for its statements (considered), read from a real statement (confirmed). */
export interface SupportedBank { name: string; considered: boolean; confirmed: boolean }
/** The banks of a country, by its ISO 3166 code. */
export interface SupportedCountry { code: string; name: string; banks: SupportedBank[] }

export const currencies = ['CAD', 'USD', 'EUR', 'GBP', 'CHF', 'AUD', 'JPY', 'MXN']

/** Account types, named the way the bank's banking system names them. */
export function accountKinds(system: string): { value: AccountKind; label: string }[] {
  return system === 'france'
    ? [{ value: 'bank', label: 'Current account (debit card)' }, { value: 'deferredBank', label: 'Current account (deferred debit card)' }, { value: 'savings', label: 'Savings (livret)' },
      { value: 'creditCard', label: 'Deferred debit card (own statement)' }]
    : [{ value: 'bank', label: 'Chequing account' }, { value: 'savings', label: 'Savings account' }, { value: 'creditCard', label: 'Credit card' }]
}

/** What a region proposes in the installation steps; ratesSource: the layout of its central bank's file. */
export interface RegionPreset {
  id: string; name: string; currency: string; ratesSource: string; system: BankingSystem; dateFormat: string; amountFormat: string
  calendarFirstDay: string; weekendDays: string; hoursPerWeek: string; holidays: string[]
}
/** What was chosen in the installation steps: settings, calendars of holidays (ids). */
export interface SetupChoice { settings: Partial<Settings>; holidays: string[] }

export interface InitInfo {
  version: string
  settings: Settings
  categories: Category[]
  tags: TagData
  dateFormats: string[]
  regions: RegionPreset[]
  /** This window installs the app: only the steps are shown. */
  installing: boolean
  ocrAvailable: boolean
  nonClientRegions: boolean
  /** The window has the system's own title bar and edges (macOS, Linux): the interface draws none. */
  nativeFrame: boolean
  platform: 'windows' | 'macos' | 'linux'
  maximized: boolean
  dataFolder: string
  /** The log file (it can be moved). */
  logFile: string
  /** The update that has just ended (given once): the version before it, or why it failed. */
  update: { from: string | null; failed: string | null } | null
  /** The first launch of this build: what the interface drew is written to its first-launch log. */
  firstLaunch: boolean
}

/** The latest published version of the app beside the one in use; size: of its download, in bytes. */
export interface UpdateStatus { current: string; latest: string; available: boolean; size: number }
export interface UpdateProgress { stage: 'download' | 'install'; received: number; total: number }

export interface Slice { key: string; label: string; amount: number; share: number }
export interface Bar { key: string; label: string; expenses: number; earnings: number; moved: number; cardPaid: number; invested: number; /** Bought with a deferred debit card (not in the expenses). */ deferred: number }

export interface TransactionView {
  id: number
  date: string
  amount: number
  currency: string
  brand: string
  categoryId: string
  rawLabel: string
  note: string
  accountId: number
  /** Missing (like the fields below that can be empty) when it has none. */
  statementId?: number | null
  /** How often it comes back ("monthly", "twice a month", "yearly"); null when it is not recurring. */
  recurring?: string | null
  linkedId?: number | null
  /** For money back from an investment: the part entered as earned (gain), counted as income. */
  earned?: number | null
  /** Tags put on the operation itself. */
  ownTags: number[]
  /** Every tag it carries: its own and its category's. */
  tags: number[]
  /** Converted operations (all banks together): the amount as the bank wrote it, its currency, the rate and the day of the rate. */
  original?: number | null
  originalCurrency?: string | null
  rate?: number | null
  rateDay?: string | null
  /** Bought with a deferred debit card: for information, the card's debit of the next month is what counts. */
  deferred?: boolean
}

/** One part of a period (a month, or a year for ranges longer than a year) and its balance. */
export interface PeriodBalance { from: string; to: string; title: string; expenses: number; earnings: number; balance: number }

/** One movement of money, once, from an account (or the outside) to another (or the outside). */
export interface MovementView {
  date: string
  categoryId: string
  label: string
  amount: number
  from: string
  to: string
  fromOutside: boolean
  toOutside: boolean
  editId: number
  otherId: number | null
  /** Type of an own account ("Chequing account"); null for the outside. */
  fromType: string | null
  toType: string | null
  /** The own account; null for the outside. */
  fromAccount: number | null
  toAccount: number | null
  /** The bank of an own account; null for the outside. */
  fromBank: string | null
  toBank: string | null
  /** An international transfer: what was sent and received, each in its own currency, and what the banks kept (in the period's currency). */
  sent?: number
  sentCurrency?: string
  received?: number
  receivedCurrency?: string
  lost?: number
}

export interface OutsideParty { name: string; sent: number; received: number }
/** An account box (centre x, y; size w, h) or the outside blob (an ellipse) with who is behind it. */
/** title: the account's full name (inside its bank it is named without the bank's name it starts with). */
export interface DiagramNode { id: string; name: string; type: string; outside: boolean; x: number; y: number; w: number; h: number; parties: OutsideParty[]; title?: string | null }
/** lost: what the banks kept on the international transfers of the arrow (their rate and fees). */
export interface DiagramArrow { from: string; to: string; amount: number; count: number; outside: boolean; path: string; head: string; width: number; labelX: number; labelY: number; lost?: number | null }
/** A bank: a larger box holding its accounts, its name at the top (centre x, y; size w, h). */
export interface DiagramBank { name: string; x: number; y: number; w: number; h: number }
export interface FlowDiagram { width: number; height: number; nodes: DiagramNode[]; arrows: DiagramArrow[]; banks: DiagramBank[] }

/** A line of the transfers timeline: an account (title: its full name when shortened inside its bank) or the outside, with what came in and went out. */
export interface TimelineLane { id: string; name: string; type: string; bank: string | null; outside: boolean; in: number; out: number; net: number; title?: string | null
  /** The money transfers put in the line: at the start of the period, then after each step (one per slot). */
  start: number; levels: number[]
  /** The balance of the account at the start and at the end of the period (none for the outside); known: a file gives it or it was typed, otherwise counted from 0; typed...: that amount was typed by hand. */
  cash?: { start: number; end: number; currency: string; known: boolean; typedStart: boolean; typedEnd: boolean }
  /** The account of the line, and whether its net was typed by hand for this period. */
  account?: number; typedNet: boolean }
/** A bank of the timeline: the lines of its accounts, from first. */
export interface TimelineBank { name: string; first: number; count: number }
/** Money moved from one line to another in one step of time; kind: inside a bank, between two banks, to or from the outside. */
export interface TimelineEvent {
  slot: number; date: string; from: number; to: number; amount: number; count: number; kind: 'inside' | 'between' | 'outside'
  lost?: number; sent?: number; sentCurrency?: string; received?: number; receivedCurrency?: string
}
/** The transfers of a period over time: steps of a day, a week, a month or a year (slots: the first day of each). */
export interface TransferTimeline {
  unit: 'day' | 'week' | 'month' | 'year'; slots: string[]; lanes: TimelineLane[]; banks: TimelineBank[]; events: TimelineEvent[]
  count: number; inside: number; between: number; sentOutside: number; receivedOutside: number; lost: number | null
}

export interface Flow { from: string; to: string; amount: number; fromOutside: boolean; toOutside: boolean; count: number }


export interface PeriodSummary {
  from: string
  to: string
  granularity: Granularity
  title: string
  currency: string
  expenses: number
  earnings: number
  balance: number
  /** Bought in the period with a deferred debit card: in none of the other totals. */
  deferredExpenses: number
  /** What they are made of, chart by chart (none without a deferred debit card). */
  deferred?: { byCategory: Slice[]; byTopCategory: Slice[]; byBrand: Slice[]; recurringPie: Slice[]; tagPie: Slice[] }
  transfersOut: number
  transfersIn: number
  transactions: TransactionView[]
  /** Set while only the latest operations are there: how many the period has in all. */
  transactionCount?: number
  byCategory: Slice[]
  categoryPie: Slice[]
  /** Expenses per first-level category (nested categories counted in theirs). */
  byTopCategory: Slice[]
  byBrand: Slice[]
  brandPie: Slice[]
  /** Expenses per set of tags: each tagged expense in one slice ("Travel + Work"), never twice. */
  tagPie: Slice[]
  /** The period in months (years for ranges longer than a year), each with its balance. */
  breakdown: PeriodBalance[]
  series: Bar[]
  seriesUnit: 'day' | 'month' | 'year'
  recurringExpenses: number
  recurringExpensePie: Slice[]
  /** Every income by source. */
  incomePie: Slice[]
  movements: MovementView[]
  flows: Flow[]
  diagram: FlowDiagram
  timeline: TransferTimeline
  /** Recurring payments without housing (rent, mortgage). */
  recurringWithoutHousing: number
  /** Shares of earnings; null without earnings. */
  recurringWithoutHousingShare: number | null
  expensesShare: number | null
}

export interface MonthEntry { year: number; month: number; count: number }
/** One bank's part of a period, in the global display currency; native: the currency of its accounts ("other": cash and manual entries). */
export interface BankPart { key: string; name: string; currency: string; native: string; system: BankingSystem | null; summary: PeriodSummary }
export interface RateUse { day: string; rateDay: string; rate: number }
/** How the operations of one bank in one currency were converted to another. */
export interface ConversionLine {
  group: string; from: string; to: string; operations: number
  expenses: number; earnings: number; convertedExpenses: number; convertedEarnings: number
  lowestRate: number | null; highestRate: number | null; effectiveRate: number | null
  rates: RateUse[]; unconverted: number; unconvertedAmount: number; oldRates: number
}
export interface Conversion { to: string; source: string; base: string; url: string; updatedAt: string | null; latest: string | null; lines: ConversionLine[] }
/**
 * A period bank by bank, then every bank together in the global display currency. The operations are in the banks'
 * parts only (global holds the totals and charts): globalTransactions() gives them all in the global currency.
 */
export interface PeriodReport {
  from: string; to: string; title: string; granularity: Granularity; currency: string; banks: BankPart[]; global: PeriodSummary; conversion: Conversion
  /** Operations left out of every total (no rate known for their day): the banks' parts list them in their own currency. */
  unconverted: number[]
  /** The days that are not weekend days, less the holidays of the checked calendars. */
  businessDays: number | null
  salary: SalaryRate | null
}

/** Every operation of every bank in the global currency (converted ones keep the amount the bank wrote, and the rate). */
export function globalTransactions(r: PeriodReport): TransactionView[] {
  const before = (a: TransactionView, b: TransactionView) => a.date < b.date || (a.date === b.date && a.id < b.id)
  const lists = r.banks.map((b) => b.summary.transactions.filter((t) => t.currency === r.currency))
  // Each bank lists its operations by date, then id: merged, they stay in that order (sorted if one is not).
  for (const l of lists) for (let i = 1; i < l.length; i++) if (before(l[i], l[i - 1])) { l.sort((a, b) => (before(a, b) ? -1 : before(b, a) ? 1 : 0)); break }
  const at = lists.map(() => 0)
  const out: TransactionView[] = []
  for (;;) {
    let k = -1
    for (let i = 0; i < lists.length; i++) if (at[i] < lists[i].length && (k < 0 || before(lists[i][at[i]], lists[k][at[k]]))) k = i
    if (k < 0) return out
    out.push(lists[k][at[k]++])
  }
}
export interface RatesStatus {
  sourceId: string; source: string; base: string; url: string; updatedAt: string | null; latest: string | null; first: string | null
  currencies: number; error: string | null
  /** The latest download could not be read: the copy before it is used. */
  fromPrevious: boolean
}
/**
 * A central bank the daily exchange rates are downloaded from (Definitions > Exchange rates): which bank (format), the
 * address of its file of rates, what its copy in use holds (number of currencies and last day: none without a copy)
 * and why its last download failed.
 */
export interface RateSource {
  id: string; name: string; format: string; url: string; base: string; latest: string | null; currencies: number
  updatedAt: string | null; error: string | null; inUse: boolean
}
/** A central bank whose file the app reads: its file's layout (format), its currency and the address to start with. */
export interface CentralBank { format: string; name: string; currency: string; defaultUrl: string }
/**
 * A calendar of public holidays (Definitions > Holidays): its place (free text), the address of its file ("{year}"
 * stands for each year), whether it is checked, the country's calendar it sits under (parent: a province or a state),
 * and the number of holidays of this year (year) in its copy in use (none without a copy); with why its last download
 * failed.
 */
export interface HolidayCalendar {
  id: string; location: string; url: string; active: boolean; parent: string | null; perYear: number | null; year: number; updatedAt: string | null; error: string | null
}
/** A calendar every database starts with (offered again for a new line). */
export interface HolidayPreset { id: string; location: string; url: string; active: boolean; parent: string | null }
/** A holiday of a checked calendar, with the place of its calendar; observed: the day off for one on a weekend. */
export interface Holiday { day: string; name: string; location: string; observed: boolean }
/**
 * The net salary of a period (the salary alone, no other income) per working day, per hour and per year, in the display
 * currency: over the working days of the period (every day but the weekend: holidays are paid), of hoursPerDay hours
 * (the hours of a week in Settings shared by the working days of the week); per year, the same daily pay over the
 * working days of a year.
 */
export interface SalaryRate { net: number; workingDays: number; hoursPerDay: number; perDay: number; perHour: number; yearWorkingDays: number; perYear: number; hoursPerWeek: number; perTwoWeeks: number; perMonth: number; gross: GrossRate | null; taxes: TaxEstimate | null }
/** What a gross salary entered in Settings is for. */
export type SalaryPer = 'hour' | 'day' | 'twoWeeks' | 'month' | 'year'
/** The gross salary entered in Settings (entered, in enteredCurrency, for enteredPer) worked out as the net salary is, in the display currency. */
export interface GrossRate { entered: number; enteredCurrency: string; enteredPer: SalaryPer; perHour: number; perDay: number; perTwoWeeks: number; perMonth: number; perYear: number }
/** The gross shown less the net shown, figure by figure; rate: that share of the gross, in percent. */
export interface TaxEstimate { perHour: number; perDay: number; perTwoWeeks: number; perMonth: number; perYear: number; rate: number }

export interface PeriodIndex { months: MonthEntry[]; years: number[]; currencies: string[]; first: string | null; last: string | null }

/** An account in the money held: its balance on the last day its data covers (asOf), converted (null: no rate). */
export interface HeldAccount { id: number; name: string; kind: AccountKind; currency: string; balance: number; asOf: string; converted: number | null; fromStatement: boolean }
export type HeldIssueKind = 'openingUnknown' | 'notVerified' | 'gap' | 'noRate' | 'inTransit' | 'accountNotImported' | 'cardNotImported' | 'heldElsewhere'
/** What keeps the total from being exact; amount in the display currency; others: accounts that may hold the other half. */
export interface HeldIssue { kind: HeldIssueKind; accountId: number | null; name: string; amount: number; from: string | null; to: string | null; operations: number; others: number[] }
/** inTransit: card payments counted as moved already (the accounts plus it make the total). */
export interface MoneyHeld { currency: string; total: number; inTransit: number; accounts: HeldAccount[]; issues: HeldIssue[] }
export interface Account { id: number; name: string; currency: string; kind: AccountKind; bank: string | null; last4: string | null; bankId: number | null; system: BankingSystem }

export interface TemplateColumn { role: ColumnRole; left: number; right: number }
export interface BankTemplate { id: number; name: string; matchText: string; columns: TemplateColumn[]; dateOrder: DateOrder; kind: KindHint; updatedAt?: string }

export interface DraftRow {
  index: number
  date: string
  label: string
  amount: number
  balance: number | null
  brand: string
  categoryId: string
  brandSource: string
  categorySource: string
  /** Already in the account: left out unless the person keeps it. */
  duplicate: boolean
  /** Bought with a deferred debit card (not counted). */
  deferred: boolean
  /** The operation of the account it is the same as, or may be (duplicate false); fileName null: entered by hand. */
  same: { date: string; label: string; fileName: string | null } | null
  page: number
  top: number
}

export interface Draft {
  id: string
  /** The other accounts of the same file, each its own draft. */
  others?: Draft[]
  fileName: string
  alreadyImported: boolean
  status: Verification
  difference: number | null
  computedClosing: number | null
  opening: number | null
  closing: number | null
  /** The day of the closing balance, when it is not the last one of the file. */
  closingDay: string | null
  periodStart: string | null
  periodEnd: string | null
  currency: string
  kind: AccountKind | null
  /** The purchases of a month are taken on one day: the account's card is a deferred debit card (France). */
  deferredCard: boolean
  bank: string | null
  last4: string | null
  method: string
  usedOcr: boolean
  profile: string | null
  newestFirst: boolean
  zeroRowsSkipped: number
  dateOrder: DateOrder
  /** The date format the file is read with (its bank's, or the one chosen for it); null until a bank is chosen. */
  dateFormat: DateFormat | null
  /** Why the dates do not fit that format; the file cannot be imported until they do. */
  dateFormatMismatch: string | null
  rowChecks: number
  rowMismatches: number
  /** Account and type chosen by the person; null until they choose. */
  accountId: number | null
  defaultAccountName: string
  /** The bank of the list the statement names, if any. */
  suggestedBankId: number | null
  template: BankTemplate | null
  columns: TemplateColumn[]
  pageCount: number
  suggestedMatch: string
  rows: DraftRow[]
}

/** allOfBrand false: the new category is for this line only. */
export interface DraftEdit { index: number; brand: string | null; categoryId: string | null; include: boolean | null; allOfBrand?: boolean }
export interface CommitResult { statementId: number; accountId: number; added: number; skippedDuplicates: number; firstDate: string | null; lastDate: string | null }

export interface StatementInfo {
  id: number
  bankId: number | null
  bank: string | null
  accountId: number
  account: string
  fileName: string
  periodStart: string | null
  periodEnd: string | null
  openingBalance: number | null
  closingBalance: number | null
  verified: boolean
  method: string
  importedAt: string
  transactionCount: number
  currency: string
}

export interface PageImage { png: string; widthPt: number; heightPt: number; pageCount: number; fromOcr: boolean }

export interface Place { name: string; path: string; icon: string }
export interface FsEntry { name: string; path: string; isFolder: boolean; size: number; modified: string }
export interface FolderListing { path: string; parent: string | null; entries: FsEntry[] }

export interface BrandInfo { brand: string; count: number; spent: number; received: number; categoryId: string; learned: boolean; currency: string; lastDate: string; wordings: string[] }
export interface BrandRule { id: number; merchantKey: string; brand: string; categoryId: string | null; updatedAt: string }

export interface TransactionInput { date: string; amount: number; brand: string; categoryId: string; accountId: number | null; note: string | null; earned?: number | null; ends?: TransferEnds }
/** The two sides of a transfer: an account, or null for outside the app. received: what arrived, when it is in another currency. */
export interface TransferEnds { from: number | null; to: number | null; received?: number | null }
/** A transfer as it is edited; bothRead: each side is a line of its own account, whose amount stays as it is. */
export interface TransferView { operation: TransactionView; from: number | null; to: number | null; amount: number; received: number | null; bothRead: boolean }

/**
 * An entry of the log: its number, date (to the second), type, and its full details: who wrote it and what, everything
 * about it, then the call stack of where it was written (more: cut here, read in full with logs.entry).
 */
export interface LogEntry { n: number; time: string; level: 'debug' | 'info' | 'warning' | 'error'; detail: string; more: boolean; size: number }

export const api = {
  init: () => invoke<InitInfo>('app.init'),
  ready: () => invoke<null>('app.ready'),
  updates: {
    check: () => invoke<UpdateStatus>('updates.check'),
    /** Downloads and installs the latest version (event updates.progress), then the app closes and opens again; false when cancelled. */
    install: () => invoke<{ installed: boolean }>('updates.install'),
    cancel: () => invoke<null>('updates.cancel'),
  },
  drawn: (what: Record<string, unknown>) => invoke<null>('app.drawn', what),
  window: {
    minimize: () => invoke<null>('window.minimize'),
    toggleMaximize: () => invoke<{ maximized: boolean }>('window.toggleMaximize'),
    close: () => invoke<null>('window.close'),
    drag: () => invoke<null>('window.drag'),
    resize: (edge: string) => invoke<null>('window.resize', { edge }),
  },
  /** The installation steps finished. */
  finishSetup: (choice: SetupChoice) => invoke<Settings>('setup.finish', { choice }),
  /** The last step of an installation: the installed app opens and this window closes. */
  install: (choice: SetupChoice) => invoke<null>('setup.install', { choice }),
  setSetting: (key: string, value: string) => invoke<Settings>('settings.set', { key, value }),
  periods: {
    index: (currency?: string) => invoke<PeriodIndex>('periods.index', { currency }),
    summary: (from: string, to: string, granularity: Granularity, currency?: string) =>
      invoke<PeriodSummary>('periods.summary', { from, to, granularity, currency }),
    /** Every bank on its own, then all of them in the global display currency. */
    /** first: only the latest operations of each bank (summary.transactionCount says how many there are in all). */
    report: (from: string, to: string, granularity: Granularity, first?: number) => invoke<PeriodReport>('periods.report', { from, to, granularity, first }),
    /** The operations of a bank of the period from one place to another, in the order they are listed in. */
    operations: (from: string, to: string, granularity: Granularity, bank: string, start: number, end: number) =>
      invoke<TransactionView[]>('periods.operations', { from, to, granularity, bank, start, end }),
  },
  rates: {
    sources: () => invoke<RateSource[]>('rates.sources'),
    status: () => invoke<RatesStatus>('rates.status'),
    /** Downloads a source's rates again (the chosen one by default), which checks its address too. */
    update: (id?: string) => invoke<RatesStatus>('rates.update', { id }),
    /** The central banks the app reads. */
    banks: () => invoke<CentralBank[]>('rates.banks'),
    /** A new bank of the table (format), or a new address for one (id). */
    /** The currencies of the rates in use. */
    currencies: () => invoke<string[]>('rates.currencies'),
    /** What one from is worth in to, each day from start to end (at most 62 days). */
    pair: (from: string, to: string, start: string, end: string) => invoke<RateUse[]>('rates.pair', { from, to, start, end }),
    saveSource: (source: { id?: string; format?: string; url: string }) => invoke<{ id: string; sources: RateSource[] }>('rates.saveSource', source),
    removeSource: (id: string) => invoke<RateSource[]>('rates.removeSource', { id }),
    /** Downloads every bank of the table again now; updated: the rates in use changed. */
    refresh: () => invoke<{ updated: boolean; sources: RateSource[] }>('rates.refresh'),
    /** Downloads every bank without today's copy; says whether the rates in use changed. */
    ensure: () => invoke<{ updated: boolean; status: RatesStatus }>('rates.ensure'),
  },
  holidays: {
    calendars: () => invoke<HolidayCalendar[]>('holidays.calendars'),
    presets: () => invoke<HolidayPreset[]>('holidays.presets'),
    /** A new calendar (no id; under a country's calendar: parent), or a new place or address for one. */
    save: (c: { id?: string; location: string; url: string; parent?: string | null }) => invoke<{ id: string; calendars: HolidayCalendar[] }>('holidays.save', c),
    setActive: (id: string, active: boolean) => invoke<HolidayCalendar[]>('holidays.setActive', { id, active }),
    /** The holidays of a year (this one by default) in the checked calendars together, each day once. */
    total: (year?: number) => invoke<{ year: number; total: number }>('holidays.total', { year }),
    remove: (id: string) => invoke<HolidayCalendar[]>('holidays.remove', { id }),
    /** Downloads a calendar again, which checks its address too. */
    update: (id: string) => invoke<HolidayCalendar>('holidays.update', { id }),
    /** Downloads every calendar again now; updated: a checked one changed. */
    refresh: () => invoke<{ updated: boolean; calendars: HolidayCalendar[] }>('holidays.refresh'),
    /** Downloads every calendar without today's copy; says whether a checked one changed. */
    ensure: () => invoke<{ updated: boolean }>('holidays.ensure'),
    /** The holidays of the checked calendars over a period. */
    list: (from: string, to: string) => invoke<Holiday[]>('holidays.list', { from, to }),
  },
  tx: {
    setCategory: (id: number, categoryId: string, allOfBrand: boolean) => invoke<{ changed: number }>('tx.setCategory', { id, categoryId, allOfBrand }),
    setBrand: (id: number, brand: string) => invoke<{ changed: number }>('tx.setBrand', { id, brand }),
    /** The operation as its bank wrote it (not converted). */
    get: (id: number) => invoke<TransactionView>('tx.get', { id }),
    create: (input: TransactionInput) => invoke<TransactionView>('tx.create', { input }),
    /** How many operations of that day are exactly this one (same amount, brand and account). */
    sameOnDay: (date: string, amount: number, brand: string, accountId: number | null, except: number | null, transfer: boolean) =>
      invoke<{ count: number }>('tx.sameOnDay', { date, amount, brand, accountId, except, transfer }),
    transfer: (id: number) => invoke<TransferView>('tx.transfer', { id }),
    /** The two sides of a transfer, everything else kept. */
    setEnds: (id: number, ends: TransferEnds) => invoke<TransactionView>('tx.setEnds', { id, ends }),
    /** An amount in another currency at the rate of a day (null: none known). */
    convert: (amount: number, from: string, to: string, date: string) => invoke<{ amount: number | null }>('tx.convert', { amount, from, to, date }),
    update: (id: number, input: TransactionInput, allOfBrand = true) => invoke<TransactionView>('tx.update', { id, input, allOfBrand }),
    remove: (id: number) => invoke<null>('tx.delete', { id }),
  },
  brands: {
    list: () => invoke<{ brands: BrandInfo[]; rules: BrandRule[]; builtInCount: number }>('brands.list'),
    setCategory: (brand: string, categoryId: string) => invoke<{ changed: number }>('brands.setCategory', { brand, categoryId }),
    /** A brand renamed everywhere: its operations and what was learned for it. */
    rename: (from: string, to: string) => invoke<{ changed: number }>('brands.rename', { from, to }),
    forget: (brand: string) => invoke<{ changed: number }>('brands.forget', { brand }),
  },
  categories: {
    create: (c: { name: string; parentId: string | null; kind: CategoryKind; color: string | null }) => invoke<Category[]>('categories.create', c),
    update: (c: { id: string; name: string; parentId: string | null; color: string | null }) => invoke<Category[]>('categories.update', c),
    remove: (id: string) => invoke<Category[]>('categories.delete', { id }),
  },
  tags: {
    list: () => invoke<TagData>('tags.list'),
    create: (t: { name: string; color: string | null }) => invoke<TagData>('tags.create', t),
    update: (t: { id: number; name: string; color: string | null }) => invoke<TagData>('tags.update', t),
    remove: (id: number) => invoke<TagData>('tags.delete', { id }),
    setForOperation: (id: number, tagIds: number[]) => invoke<TagData>('tags.setForOperation', { id, tagIds }),
    setForCategory: (categoryId: string, tagIds: number[]) => invoke<TagData>('tags.setForCategory', { categoryId, tagIds }),
  },
  banks: {
    list: () => invoke<Bank[]>('banks.list'),
    /** The banks read by themselves, by country. */
    supported: () => invoke<SupportedCountry[]>('banks.supported'),
    /** Changes a bank of Settings > Information (found by its country and name); the new list comes back. */
    supportedSave: (country: string, name: string, bank: SupportedBank) => invoke<SupportedCountry[]>('banks.supportedSave', { country, name, bank }),
    save: (bank: Bank) => invoke<Bank[]>('banks.save', { bank }),
    remove: (id: number) => invoke<Bank[]>('banks.delete', { id }),
  },
  accounts: {
    list: () => invoke<Account[]>('accounts.list'),
    /** The money held now, in the display currency (top of the window). */
    held: () => invoke<MoneyHeld>('accounts.held'),
    /** The balance of an account at the start or the end of a period, typed by hand in the currency it is shown in (null: back to the one worked out). */
    setCash: (id: number, from: string, to: string, atEnd: boolean, amount: number | null, currency: string) =>
      invoke<null>('accounts.setCash', { id, from, to, atEnd, amount, currency }),
    /** What the transfers of an account come to over a period, typed by hand (null: back to what they add up to). */
    setNet: (id: number, from: string, to: string, amount: number | null, currency: string) => invoke<null>('accounts.setNet', { id, from, to, amount, currency }),
    add: (a: { bankId: number; name: string; kind: AccountKind; currency: string }) => invoke<Account>('accounts.add', a),
    /** bankId 0: no bank. */
    update: (a: Account, change: { name?: string; kind?: AccountKind; currency?: string; bankId?: number }) =>
      invoke<Account>('accounts.update', { id: a.id, name: a.name, ...change }),
    remove: (id: number) => invoke<null>('accounts.delete', { id }),
  },
  statements: {
    list: () => invoke<StatementInfo[]>('statements.list'),
    remove: (id: number) => invoke<null>('statements.delete', { id }),
  },
  imports: {
    /** A file of several accounts (a French statement of every account) gives one draft per account: the others in "others". */
    parseFile: (path: string) => invoke<Draft>('import.parseFile', { path }),
    parseBytes: (name: string, base64: string) => invoke<Draft>('import.parseBytes', { name, base64 }),
    choose: (draftId: string, accountId: number | null, kind: AccountKind | null, bankId: number | null, dateFormat: DateFormat | null = null) =>
      invoke<Draft>('import.choose', { draftId, accountId, kind, bankId, dateFormat }),
    commit: (p: { draftId: string; accountId: number | null; newAccountName: string | null; currency: string; kind: AccountKind | null; edits: DraftEdit[]; bankId: number | null; newBankName: string | null }) =>
      invoke<CommitResult>('import.commit', p),
    discard: (draftId: string) => invoke<null>('import.discard', { draftId }),
    page: (draftId: string, page: number, width: number) => invoke<PageImage>('import.page', { draftId, page, width }),
    preview: (draftId: string, template: BankTemplate | null) => invoke<Draft>('import.preview', { draftId, template }),
  },
  templates: {
    list: () => invoke<BankTemplate[]>('templates.list'),
    save: (template: BankTemplate) => invoke<BankTemplate>('templates.save', { template }),
    remove: (id: number) => invoke<null>('templates.delete', { id }),
  },
  fs: {
    places: () => invoke<Place[]>('fs.places'),
    list: (path: string, foldersOnly = false) => invoke<FolderListing>('fs.list', { path, foldersOnly }),
  },
  shell: {
    open: (path: string) => invoke<null>('shell.open', { path }),
    reveal: (path: string) => invoke<null>('shell.reveal', { path }),
  },
  report: {
    defaults: (from: string, to: string, granularity: Granularity, currency: string) =>
      invoke<{ folder: string; fileName: string }>('report.defaults', { from, to, granularity, currency }),
    export: (p: {
      from: string; to: string; granularity: Granularity; currency: string; folder: string; fileName: string
      /** The views of the period the PDF holds. */
      parts: { summary: boolean; statements: boolean; analytics: boolean; transfers: boolean }
      /** The transfers over time as drawn on the screen (SVG). */
      timelineSvg?: string
    }) =>
      invoke<{ path: string }>('report.export', p),
  },
  eraseAll: () => invoke<null>('data.eraseAll'),
  moveDatabase: (folder: string) => invoke<{ dataFolder: string }>('data.moveDatabase', { folder }),
  logs: {
    /** A page of the log, newest first (page 0: the latest). */
    read: (page: number, size: number) => invoke<{ total: number; entries: LogEntry[]; file: string }>('logs.read', { page, size }),
    /** One entry in full. */
    entry: (n: number) => invoke<LogEntry>('logs.entry', { n }),
    /** The Logs page is open (told of new entries) or not. */
    watch: (on: boolean) => invoke<null>('logs.watch', { on }),
    clear: () => invoke<null>('logs.clear'),
    move: (folder: string) => invoke<{ logFile: string }>('logs.move', { folder }),
  },
}
