// End-to-end check on a slow connection (not a blocked one), off-screen: amounts are converted at once with the rates the
// app has, while the day's downloads arrive little by little, and every download ends well.
//
//   node tests/Finance.EndToEndTests/slow.mjs <ProductivityApp.exe> <French statement.pdf> <output folder> [bytes a second]
import { mkdirSync, rmSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { launch, sleep } from '../Finance.AppDriver/cdp.mjs'
import { setUp } from '../Finance.AppDriver/setup.mjs'
import { slowWeb } from '../Finance.AppDriver/slowWeb.mjs'

const [exe, statement, out] = process.argv.slice(2, 5).map((path) => resolve(path))
if (!exe || !statement || !out) { console.error('usage: slow.mjs <exe> <statement.pdf> <out> [bytes a second]'); process.exit(2) }
rmSync(out, { recursive: true, force: true })
mkdirSync(out, { recursive: true })
const checks = []
const check = (name, ok, detail = '') => { checks.push(!!ok); console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  — ' + detail : ''}`) }

const web = await slowWeb({ speed: Number(process.argv[5] ?? 30_000), delay: 1500 })
Object.assign(process.env, { HTTPS_PROXY: web.address, HTTP_PROXY: web.address, ALL_PROXY: web.address, PRODUCTIVITYAPP_FIRST_LAUNCH_LOG: join(out, 'first-launch.txt') })
const p = await launch(exe, ['--offscreen', '--data-dir', join(out, 'data'), '--size', '1280x860'], 9338)
const started = Date.now()
const seconds = () => Math.round((Date.now() - started) / 1000)
try {
  await setUp(p, { region: 'CA' })
  const draft = await p.engine('import.parseFile', { path: statement })
  const [bank] = (await p.engine('banks.save', { bank: { id: 0, name: 'Banque Exemple', country: 'France', system: 'france', currency: 'EUR' } })).filter((b) => b.name === 'Banque Exemple')
  const read = await p.engine('import.choose', { draftId: draft.id, accountId: null, kind: null, bankId: bank.id })
  await p.engine('import.commit', { draftId: draft.id, accountId: null, newAccountName: null, currency: 'EUR', kind: read.kind ?? 'bank', edits: [], bankId: bank.id })
  const before = Date.now()
  const report = await p.engine('periods.report', { from: read.periodStart, to: read.periodEnd, granularity: 'month' })
  const took = Date.now() - before
  const inUse = async () => (await p.engine('rates.sources')).find((s) => s.inUse)
  check('while it downloads, every operation is converted, without waiting', took < 2000 && (await inUse()).updatedAt === null && report.conversion.lines.length > 0 && report.conversion.lines.every((l) => l.unconverted === 0),
    `${report.conversion.lines.map((l) => l.operations).join()} operations, ${seconds()} s after opening`)
  let rates = 0
  let all = 0
  while (!all && seconds() < 240) {
    await sleep(1000)
    const sources = await p.engine('rates.sources')
    const calendars = await p.engine('holidays.calendars')
    if (!rates && sources.find((s) => s.inUse).updatedAt) rates = seconds()
    if ([...sources, ...calendars].every((x) => x.updatedAt || x.error)) all = seconds()
  }
  check('the rates in use are renewed', rates > 0, `${rates} s after opening`)
  const ended = [...(await p.engine('rates.sources')), ...(await p.engine('holidays.calendars'))]
  check('every download ends well', all > 0 && ended.every((x) => x.updatedAt && !x.error), `${all} s, ${Math.round(web.received() / 1000)} KB${ended.filter((x) => x.error).map((x) => `; ${x.name ?? x.location}: ${x.error}`).join('')}`)
  check('no error in the page', p.consoleErrors.length === 0, p.consoleErrors.join(' | ').slice(0, 300))
} catch (e) {
  checks.push(false)
  console.error('ERROR', e.message)
} finally {
  await p.close()
  web.close()
}
const bad = checks.filter((ok) => !ok).length
console.log(`\n${checks.length - bad}/${checks.length} checks passed`)
process.exit(bad ? 1 : 0)
