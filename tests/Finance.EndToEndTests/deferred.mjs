// End-to-end check of a French account with deferred debit cards, off-screen: its export holds every purchase on its day
// and the debit of the month that pays them. The purchases are yellow and in a total of their own on the Calendar, in
// Statements and in the import; the debit is an expense like any other.
//
//   node tests/Finance.EndToEndTests/deferred.mjs <ProductivityApp.exe> <output folder>
import { mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { launch, sleep } from '../Finance.AppDriver/cdp.mjs'
import { setUp } from '../Finance.AppDriver/setup.mjs'

const [exe, out] = process.argv.slice(2).map((path) => resolve(path))
if (!exe || !out) { console.error('usage: deferred.mjs <exe> <out>'); process.exit(2) }
rmSync(out, { recursive: true, force: true })
mkdirSync(out, { recursive: true })
const checks = []
const check = (name, ok, detail = '') => { checks.push(!!ok); console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  — ' + detail : ''}`) }

// The app opens on the current month: the operations are around it.
const now = new Date()
const day = (months, d) => { const at = new Date(Date.UTC(now.getFullYear(), now.getMonth() + months, d)); return at.toISOString().slice(0, 10) }
const card = 'Carte bancaire'
const lines = [
  ['CB CINEMA LE PHARE', card, 'Loisirs', '-18.00', '', day(-1, 24), day(0, 4)],
  ['CB BOULANGERIE DES QUAIS', card, 'Alimentation', '-4.20', '', day(-1, 24), day(0, 4)],
  ['CB PHARMACIE DU LAC', card, 'Sante', '-31.40', '', day(-1, 12), day(0, 4)],
  ['OPERATEUR MOBILE', 'Prelevement', 'Logement - maison', '-19.99', '', day(-1, 12), day(-1, 12)],
  ['SALAIRE EXEMPLE SARL', 'Virement recu', 'Revenus', '', '1800.00', day(-1, 27), day(-1, 27)],
  ['DEBIT DIFFERE N° ...1111', card, 'Transaction exclue', '-250.00', '', day(-1, 4), day(-1, 4)],
  ['DEBIT DIFFERE N° ...1111', card, 'Transaction exclue', '-22.20', '', day(0, 4), day(0, 4)],
  ['DEBIT DIFFERE N° ...2222', card, 'Transaction exclue', '-31.40', '', day(0, 4), day(0, 4)],
]
const file = join(out, 'operations.csv')
writeFileSync(file, ['Libelle simplifie;Type operation;Categorie;Sous categorie;Debit;Credit;Date operation;Date de valeur',
  ...lines.map(([label, kind, category, debit, credit, date, value]) => [label, kind, category, category, debit, credit, date, value].join(';'))].join('\r\n'))

const p = await launch(exe, ['--offscreen', '--data-dir', join(out, 'data'), '--size', '1500x1000'], 9344)
const shot = (name) => p.shot(join(out, name))
const colour = (selector) => p.eval(`(() => { const e = document.querySelector('${selector}'); return e ? getComputedStyle(e).color : null })()`)
/** Yellow: red and green near each other and well above blue. */
const yellow = (rgb) => { const [r, g, b] = (rgb?.match(/\d+/g) ?? []).map(Number); return r > b + 60 && g > b + 60 && Math.abs(r - g) < 80 }
const text = (selector) => p.eval(`document.querySelector('${selector}')?.innerText.replace(/\\s+/g, ' ')`)
const reload = async () => {
  await p.eval(`window.__old = true; setTimeout(() => location.reload(), 0)`)
  await p.waitFor(`!window.__old && document.querySelector('nav') !== null`)
  await sleep(1000)
}
const view = async (name) => { await p.clickText(name, { selector: 'nav button' }); await sleep(1200) }

try {
  await setUp(p, { region: 'FR' })
  await p.engine('banks.save', { bank: { id: 0, name: "Caisse d'Epargne", country: 'France', system: 'france', currency: 'EUR' } })
  const bank = (await p.engine('banks.list'))[0].id
  await p.engine('accounts.add', { bankId: bank, name: 'Current', currency: 'EUR', kind: 'bank' })
  await reload()

  // The file dropped on the window, as from the desktop, into the account.
  await view('Import')
  await p.eval(`(() => {
    const data = new DataTransfer()
    data.items.add(new File([Uint8Array.from(atob('${readFileSync(file).toString('base64')}'), (c) => c.charCodeAt(0))], 'operations.csv', { type: 'text/csv' }))
    const zone = [...document.querySelectorAll('button')].find((b) => b.textContent.includes('Browse') || b.textContent.includes('Choose')) ?? document.querySelector('main')
    for (const type of ['dragenter', 'dragover', 'drop']) zone.dispatchEvent(new DragEvent(type, { bubbles: true, cancelable: true, dataTransfer: data }))
  })()`)
  await p.waitFor(`document.querySelector('[data-draft="operations.csv"]') !== null`, 15000, 'the file read')
  await p.mouseClick('[data-draft="operations.csv"] [role=combobox]')
  await p.clickText('Current', { selector: '[role=option]', partial: true })
  await sleep(1200)
  await shot('1-import.png')
  const marked = await p.eval(`[...document.querySelectorAll('[data-draft="operations.csv"] [data-deferred]')].map((r) => r.innerText.replace(/\\s+/g, ' '))`)
  check('import: the three purchases are marked, not the debits', marked.length === 3 && marked.every((l) => !/debit/i.test(l)), marked.join(' ; '))
  await p.eval(`[...document.querySelectorAll('[data-draft="operations.csv"] button')].find((b) => b.textContent.startsWith('Import')).click()`)
  await p.waitFor(`document.querySelector('[data-draft="operations.csv"]') === null`, 15000, 'imported')
  check('the account is one with a deferred debit card', (await p.engine('accounts.list'))[0].kind === 'deferredBank')
  await reload()

  await view('Calendar')
  await p.waitFor(`document.querySelector('[aria-label="Previous month"]') !== null`, 20000, 'the calendar')
  await p.click('[aria-label="Previous month"]')
  await sleep(900)
  const totals = await text('[data-month-totals]')
  check('calendar: the debit and the direct debit are the expenses, the purchases a total apart', /Expenses \S*269[.,]99.*Deferred expenses \S*53[.,]60/.test(totals), totals)
  check('calendar: each day of purchases in yellow', (await p.eval(`document.querySelectorAll('.cal-deferred').length`)) === 2 && yellow(await colour('.cal-deferred')), await colour('.cal-deferred'))
  await p.mouseClick(`div[data-date="${day(-1, 12)}"]`)
  await sleep(700)
  const listed = await p.eval(`[...document.querySelectorAll('[data-day-operation]')].map((r) => (r.closest('[data-deferred]') ? 'deferred ' : 'counted ') + r.innerText.replace(/\\s+/g, ' '))`)
  check('calendar: the day lists the purchase and the direct debit, only the purchase deferred', listed.length === 2 && listed.filter((l) => l.startsWith('deferred')).length === 1 && listed.some((l) => l.startsWith('deferred') && /31[.,]40/.test(l)), listed.join(' ; '))
  await shot('2-calendar.png')
  await p.click('[aria-label="Next month"]')
  await sleep(900)
  const next = await text('[data-month-totals]')
  check('calendar: the month after, the two debits are its expenses and nothing is deferred', /Expenses \S*53[.,]60/.test(next) && !next.includes('Deferred'), next)
  await shot('3-calendar-next.png')

  await view('Statements')
  await p.click('[data-fold-everything]')
  await sleep(1500)
  await p.eval(`document.querySelectorAll('section')[1].scrollIntoView({ block: 'start' })`)
  await sleep(900)
  await p.eval(`[...document.querySelectorAll('section')[1].querySelectorAll('[data-section=deferred]')].at(-1)?.scrollIntoView({ block: 'center' })`)
  await sleep(700)
  const said = await p.eval(`document.querySelectorAll('section')[1].innerText.replace(/\\s+/g, ' ')`)
  check('statements: the purchases in a table of their own with their total', /Deferred expenses 3 operations \S*53[.,]60/.test(said) && /3 deferred expenses/.test(said), said.slice(-420))
  await shot('4-statements.png')
  const report = await p.engine('periods.report', { from: day(-1, 1), to: day(0, 0), granularity: 'month' })
  check('statements: the totals of the month', report.global.expenses === 269.99 && report.global.deferredExpenses === 53.6 && report.global.earnings === 1800, `${report.global.expenses} ${report.global.deferredExpenses}`)

  // Analytics: the purchases have the charts of the expenses, under these; the debit is alone in the expenses.
  await view('Analytics')
  const charts = async () => p.eval(`(() => { const s = document.querySelectorAll('section')[1]; const pie = (t) => s.querySelector('[data-pie="' + t + '"]')?.innerText.replace(/\\s+/g, ' ') ?? ''
    return { categories: pie('Deferred expenses per category'), brands: pie('Deferred expenses per brand'), expenses: pie('Expenses per category'), lines: !!s.querySelector('[data-category-lines=deferred]'), bars: !!s.querySelector('[data-bars-choice=deferred]') } })()`)
  for (let i = 0; i < 20 && !(await charts()).lines; i++) { await p.eval(`document.querySelectorAll('section')[1].scrollIntoView({ block: 'end' })`); await sleep(400) }
  const drawn = await charts()
  check('analytics: the purchases by category and by brand', /Health 31[.,]40/.test(drawn.categories) && /Pharmacie 31[.,]40/.test(drawn.brands) && /Total 53[.,]60/.test(drawn.brands), JSON.stringify(drawn))
  check('analytics: day by day, in the bars and the lines', drawn.lines && drawn.bars)
  const order = await p.eval(`[...document.querySelectorAll('section')[1].querySelectorAll('[data-pie], [data-bars]')].map((e) => e.dataset.pie ?? 'bars')`)
  check('analytics: their pies right after the other pies, before the bars', order.at(-1) === 'bars' && order.slice(order.indexOf('Deferred expenses per category'), -1).every((t) => t.startsWith('Deferred')) && order.indexOf('Deferred expenses per category') > order.indexOf('Income'), order.join(' > '))
  check('analytics: none of them in the expenses', /Total 269[.,]99/.test(drawn.expenses) && !drawn.expenses.includes('Health'), drawn.expenses)
  await p.eval(`document.querySelectorAll('section')[1].querySelector('[data-bars]').scrollIntoView({ block: 'start' })`)
  await sleep(900)
  await shot('7-analytics-bars.png')
  await p.eval(`document.querySelectorAll('section')[1].querySelector('[data-deferred-charts]').scrollIntoView({ block: 'start' })`)
  await sleep(900)
  await shot('8-analytics-deferred.png')
  await view('Statements')
  await p.click('[aria-label="Dark mode"]')
  await sleep(900)
  await shot('5-statements-dark.png')
  await view('Calendar')
  await p.waitFor(`document.querySelector('[aria-label="Previous month"]') !== null`, 20000, 'the calendar')
  await p.click('[aria-label="Previous month"]')
  await sleep(900)
  check('calendar: yellow in the dark theme too', yellow(await colour('.cal-deferred')), await colour('.cal-deferred'))
  await shot('6-calendar-dark.png')
  check('no error in the page', p.consoleErrors.length === 0, p.consoleErrors.slice(0, 3).join(' | '))
} catch (e) {
  check('the check ran to its end', false, e.message)
  await shot('error.png').catch(() => {})
} finally {
  await p.close()
}
console.log(`\n${checks.filter(Boolean).length}/${checks.length} checks passed`)
process.exit(checks.every(Boolean) ? 0 : 1)
