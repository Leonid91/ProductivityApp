// End-to-end check of the installation steps, off-screen and with no Internet: a new data folder opens on them, France
// is chosen, a French statement is imported, amounts are written and converted with the rates inside the app; the steps
// are done once, and opened again from Settings.
//
//   node tests/Finance.EndToEndTests/region.mjs <ProductivityApp.exe> <French statement.pdf> <output folder>
import { existsSync, mkdirSync, rmSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { launch, sleep } from '../Finance.AppDriver/cdp.mjs'
import { chooseIn, opened, step } from '../Finance.AppDriver/setup.mjs'

const [exe, statement, out] = process.argv.slice(2).map((path) => resolve(path))
if (!exe || !statement || !out) { console.error('usage: region.mjs <exe> <statement.pdf> <out>'); process.exit(2) }
rmSync(out, { recursive: true, force: true })
mkdirSync(out, { recursive: true })
const checks = []
const check = (name, ok, detail = '') => { checks.push(!!ok); console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  — ' + detail : ''}`) }

// Nothing is listening there: every download fails, as with no connection.
const nowhere = 'http://127.0.0.1:9'
Object.assign(process.env, { HTTPS_PROXY: nowhere, HTTP_PROXY: nowhere, ALL_PROXY: nowhere, PRODUCTIVITYAPP_FIRST_LAUNCH_LOG: join(out, 'first-launch.txt') })
const open = () => launch(exe, ['--offscreen', '--data-dir', join(out, 'data'), '--size', '1280x860'], 9337)
const shot = (name) => p.shot(join(out, name))
const picked = (field) => p.eval(`document.querySelector('[data-setup="${field}"]').value`)
const ticked = () => p.eval(`[...document.querySelectorAll('[data-tick][aria-checked=true]')].map((t) => t.dataset.tick).join()`)
const next = async (name) => { await p.click('[data-setup-next]'); await step(p, name) }
const settingsNow = async () => (await p.engine('app.init')).settings
const text = () => p.eval(`document.body.innerText.replace(/\\u00a0/g, ' ')`)

let p = await open()
try {
  check('a new data folder opens on the installation steps, without the menu', await opened(p) && await p.eval(`document.querySelector('nav') === null`))
  check('no region is chosen for the person, and none means no next step', await p.eval(`document.querySelector('[data-setup-next]').disabled && document.querySelectorAll('[data-region-choice][aria-checked=true]').length === 0`))

  await p.click('[data-region-choice="CA"]')
  await next('Money')
  check('Canada: Canadian dollars, the Bank of Canada, credit cards', await picked('ratesSource') === 'boc' && await picked('system') === 'northAmerica')
  await next('Display')
  check('Canada: its dates, amounts, week and holidays', await picked('dateFormat') === 'YYYY-MM-DD' && await picked('amountFormat') === '1,234.50' && await picked('calendarFirstDay') === '0' && await picked('hoursPerWeek') === '40' && await ticked() === 'ca,qc')
  await p.clickText('Back')
  await p.clickText('Back')
  await step(p, 'Region')

  await p.click('[data-region-choice="FR"]')
  await shot('1-region.png')
  await next('Money')
  check('France: the European Central Bank, debit cards', await picked('ratesSource') === 'ecb' && await picked('system') === 'france')
  check('no bank is asked: only these three settings', await p.eval(`document.querySelectorAll('[data-setup-step] [role=combobox]').length === 3 && document.querySelectorAll('[data-tick]').length === 0`))
  await shot('2-money.png')
  await next('Display')
  check('France: its dates, amounts, week and holidays', await picked('dateFormat') === 'DD/MM/YYYY' && await picked('amountFormat') === '1 234,50' && await picked('calendarFirstDay') === '1' && await picked('hoursPerWeek') === '35' && await ticked() === 'fr')
  await chooseIn(p, 'hoursPerWeek', '39 hours')
  await shot('3-display.png')
  await p.click('[data-setup-finish]')
  await p.waitFor(`document.querySelector('nav') !== null`)
  const chosen = await settingsNow()
  check('finished: everything chosen is in use, the change to the region included', chosen.region === 'FR' && chosen.currency === 'EUR' && chosen.ratesSource === 'ecb' && chosen.dateFormat === 'DD/MM/YYYY'
    && chosen.amountFormat === '1 234,50' && chosen.calendarFirstDay === '1' && chosen.hoursPerWeek === '39' && chosen.setupDue === 'false')
  check('finished: no bank in the list yet', (await p.engine('banks.list')).length === 0)

  // A French statement, then its amounts in another currency: the rates are the ones inside the app.
  const draft = await p.engine('import.parseFile', { path: statement })
  const read = await p.engine('import.choose', { draftId: draft.id, accountId: null, kind: null, bankId: null })
  check('the French statement is balanced to the cent', read.status === 'verified' && read.currency === 'EUR', `${read.rows.length} operations`)
  await p.engine('import.commit', { draftId: draft.id, accountId: null, newAccountName: null, currency: 'EUR', kind: read.kind ?? 'bank', edits: [], bankId: null, newBankName: 'Caisse d\'Epargne' })
  const banks = await p.engine('banks.list')
  check('the bank comes with its first file, on the banking system of the region', banks.length === 1 && banks[0].name === 'Caisse d\'Epargne' && banks[0].system === 'france' && banks[0].currency === 'EUR')
  const [from, to] = [read.periodStart, read.periodEnd]
  const reload = async () => { await p.eval(`window.__old = true; setTimeout(() => location.reload(), 0)`); await p.waitFor(`!window.__old && document.querySelector('section[data-period]') !== null`); await sleep(1200) }
  await reload()
  check('amounts are written the French way', /\d{1,3}( \d{3})*,\d{2} €/.test(await text()) && !/€\d/.test(await text()))
  await shot('4-statements.png')
  await p.clickText('Analytics', { selector: 'nav button' })
  await sleep(1800)
  check('charts too, with their shares', /\d,\d{2} %/.test(await text()) && !/\d\.\d{2}%/.test(await text()))
  await shot('5-analytics.png')
  await p.engine('settings.set', { key: 'currency', value: 'CAD' })
  await p.clickText('Statements', { selector: 'nav button' })
  await reload()
  const report = await p.engine('periods.report', { from, to, granularity: 'month' })
  check('with no Internet, every operation is converted, at the rate of its day', report.currency === 'CAD' && report.conversion.lines.length > 0 && report.conversion.lines.every((l) => l.unconverted === 0 && l.oldRates === 0 && l.rates.length > 0), report.conversion.lines.map((l) => `${l.operations} operations at ${l.lowestRate} to ${l.highestRate}`).join())
  const entered = await p.engine('accounts.held')
  check('with no Internet, the money held is converted', entered.currency === 'CAD' && entered.accounts.every((a) => a.converted !== null && a.converted !== a.balance))
  await shot('6-converted.png')
  await p.engine('report.export', { from, to, granularity: 'month', folder: out, fileName: 'report' })
  check('the PDF report is made', existsSync(join(out, 'report.pdf')))
  await p.clickText('Calendar', { selector: 'nav button' })
  await sleep(1500)
  await shot('7-calendar.png')

  // Settings: the steps again, with what is in use; Cancel changes nothing.
  const openAgain = async () => { await p.clickText('Settings', { selector: 'nav button' }); await p.waitFor(`document.querySelector('[data-region-change]') !== null`); await p.click('[data-region-change]'); await step(p, 'Region') }
  // Without what the downloads note by themselves meanwhile.
  const own = async () => JSON.stringify(Object.entries(await settingsNow()).filter(([key]) => !/^(rates|holidays)\./.test(key)).sort())
  await openAgain()
  const inUse = await own()
  check('opened again: the region in use is chosen', await p.eval(`document.querySelector('[data-region-choice="FR"]').getAttribute('aria-checked') === 'true'`))
  await next('Money')
  check('opened again: what is in use', await p.eval(`document.body.innerText.includes('CAD')`) && await picked('ratesSource') === 'ecb')
  await p.clickText('Cancel')
  await p.waitFor(`document.querySelector('[data-region]')?.dataset.region === 'FR'`)
  check('Cancel changes nothing', await own() === inUse)
  await openAgain()
  await p.click('[data-region-choice="CA"]')
  await next('Money')
  await next('Display')
  await p.click('[data-setup-finish]')
  await p.waitFor(`document.querySelector('[data-region]')?.dataset.region === 'CA'`)
  check('another region chosen: its settings, the bank and its operations kept', (await settingsNow()).amountFormat === '1,234.50' && (await p.engine('banks.list')).length === 1 && (await p.engine('accounts.list')).length === 1)
  await shot('8-settings.png')
  await p.close()
  await sleep(1500)
  p = await open()
  check('the steps are done once: the app opens on its menu', !(await opened(p)))
  check('no error in the page', p.consoleErrors.length === 0, p.consoleErrors.join(' | ').slice(0, 300))
} catch (e) {
  checks.push(false)
  console.error('ERROR', e.message)
  try { await shot('error.png') } catch { /* window gone */ }
} finally {
  await p.close()
}
const bad = checks.filter((ok) => !ok).length
console.log(`\n${checks.length - bad}/${checks.length} checks passed`)
process.exitCode = bad ? 1 : 0
