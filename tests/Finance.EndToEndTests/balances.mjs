// End-to-end check of the balance of a period, off-screen: the balance at its start, an arrow with what it changed by, and the
// balance at its end, right after the boxes of the totals, for a Canadian bank and a French one with a deferred debit card.
// One account's file gives no balance: it is counted from 0, and named.
//
//   node tests/Finance.EndToEndTests/balances.mjs <ProductivityApp.exe> <output folder>
import { mkdirSync, rmSync, writeFileSync, readFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { launch, sleep } from '../Finance.AppDriver/cdp.mjs'
import { setUp } from '../Finance.AppDriver/setup.mjs'

const [exe, out] = process.argv.slice(2).map((path) => resolve(path))
if (!exe || !out) { console.error('usage: balances.mjs <exe> <out>'); process.exit(2) }
rmSync(out, { recursive: true, force: true })
mkdirSync(out, { recursive: true })
const checks = []
const check = (name, ok, detail = '') => { checks.push(!!ok); console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  — ' + detail : ''}`) }

const now = new Date()
const day = (months, d) => new Date(Date.UTC(now.getFullYear(), now.getMonth() + months, d)).toISOString().slice(0, 10)
const files = {
  // 1,230.00 before last month, +200.00 in it, 1,430.00 after it, -30.00 this month.
  'chequing.csv': ['Date,Description,Amount,Balance', `${day(-1, 5)},Payroll Example,500.00,1730.00`, `${day(-1, 20)},Bookshop,-300.00,1430.00`, `${day(0, 1)},Bakery,-30.00,1400.00`],
  // The balance of the day the file was made, above the operations; the purchases are paid by the debit of this month.
  'courant.csv': [`Solde au ${day(0, 1)} : 960,00 EUR`, 'Libelle simplifie;Type operation;Categorie;Sous categorie;Debit;Credit;Date operation;Date de valeur',
    `DEBIT DIFFERE N° ...1111;Carte bancaire;Transaction exclue;Transaction exclue;-40.00;;${day(0, 1)};${day(0, 1)}`,
    `CB PHARMACIE DU LAC;Carte bancaire;Sante;Sante;-40.00;;${day(-1, 12)};${day(0, 1)}`,
    `OPERATEUR MOBILE;Prelevement;Logement;Logement;-20.00;;${day(-1, 10)};${day(-1, 10)}`],
  'livret.csv': ['Date;Libelle;Montant', `${day(-1, 15)};VERSEMENT EXEMPLE;75.00`],
}
for (const [name, lines] of Object.entries(files)) writeFileSync(join(out, name), lines.join('\n'))

const p = await launch(exe, ['--offscreen', '--data-dir', join(out, 'data'), '--size', '1500x1000'], 9351)
const shot = (name) => p.shot(join(out, name))
const view = async (name) => { await p.clickText(name, { selector: 'nav button' }); await sleep(1200) }
const reload = async () => {
  await p.eval(`window.__old = true; setTimeout(() => location.reload(), 0)`)
  await p.waitFor(`!window.__old && document.querySelector('nav') !== null`)
  await sleep(1000)
}
const drop = async (name, account) => {
  await p.eval(`(() => {
    const data = new DataTransfer()
    data.items.add(new File([Uint8Array.from(atob('${readFileSync(join(out, name)).toString('base64')}'), (c) => c.charCodeAt(0))], '${name}', { type: 'text/csv' }))
    const zone = [...document.querySelectorAll('button')].find((b) => b.textContent.includes('Browse') || b.textContent.includes('Choose')) ?? document.querySelector('main')
    for (const type of ['dragenter', 'dragover', 'drop']) zone.dispatchEvent(new DragEvent(type, { bubbles: true, cancelable: true, dataTransfer: data }))
  })()`)
  await p.waitFor(`document.querySelector('[data-draft="${name}"]') !== null`, 15000, 'the file read')
  await p.mouseClick(`[data-draft="${name}"] [role=combobox]`)
  await p.clickText(account, { selector: '[role=option]', partial: true })
  await sleep(1000)
  const said = await p.eval(`document.querySelector('[data-draft="${name}"] [data-balance-check]')?.innerText.replace(/\\s+/g, ' ') ?? ''`)
  await p.eval(`[...document.querySelectorAll('[data-draft="${name}"] button')].find((b) => b.textContent.startsWith('Import')).click()`)
  await p.waitFor(`document.querySelector('[data-draft="${name}"]') === null`, 15000, 'imported')
  return said
}
/** The balance shown in a part of a period (the n-th period, "all" or a bank): start, change, end, what is missing, and what is drawn just before it. */
const held = (period, part) => p.eval(`(() => {
  const block = [...document.querySelectorAll('section')[${period}].querySelectorAll('[data-part-block]')].find((b) => b.querySelector('[data-part-name]').textContent === ${JSON.stringify(part)})
  const e = block?.querySelector('[data-held]')
  if (!e) return null
  const amount = (s) => e.querySelector(s).textContent.replace('−', '-').replace(/[^0-9.+-]/g, '')
  return { start: amount('[data-held-side=start]'), change: amount('[data-held-change]'), end: amount('[data-held-side=end]'), unknown: e.querySelector('[data-held-unknown]')?.textContent ?? '',
    after: e.previousElementSibling?.dataset.stat, last: e.nextElementSibling === null, wide: Math.round(e.getBoundingClientRect().width) === Math.round(e.parentElement.getBoundingClientRect().width) }
})()`)
const is = (h, start, change, end) => h && h.start === start && h.change === change && h.end === end

try {
  await setUp(p)
  const canada = (await p.engine('banks.list'))[0]
  await p.engine('banks.save', { bank: { id: 0, name: "Caisse d'Epargne", country: 'France', system: 'france', currency: 'CAD' } })
  const france = (await p.engine('banks.list')).find((b) => b.country === 'France')
  await p.engine('accounts.add', { bankId: canada.id, name: 'Chequing', currency: 'CAD', kind: 'bank' })
  await p.engine('accounts.add', { bankId: france.id, name: 'Current', currency: 'CAD', kind: 'bank' })
  await p.engine('accounts.add', { bankId: france.id, name: 'Livret', currency: 'CAD', kind: 'savings' })
  await reload()
  await view('Import')
  await drop('chequing.csv', 'Chequing')
  const one = await drop('courant.csv', 'Current')
  check('import: the only balance of the file is said', /prints one balance, \S*960[.,]00/.test(one), one)
  const none = await drop('livret.csv', 'Livret')
  check('import: a file without a balance says the account is counted from 0', /no balance.*counted from 0/.test(none), none)
  await reload()

  await view('Statements')
  await p.waitFor(`document.querySelectorAll('section [data-held]').length >= 2`, 20000, 'the balances')
  await p.click('[data-fold-everything]')
  await sleep(1500)
  const month = { all: await held(1, 'All banks'), canada: await held(1, canada.name), france: await held(1, france.name) }
  check('Canadian bank: 1,230.00, +200.00, 1,430.00', is(month.canada, '1230.00', '+200.00', '1430.00') && month.canada.unknown === '', JSON.stringify(month.canada))
  check('French bank: the purchase waits for its debit', is(month.france, '1020.00', '+55.00', '1075.00'), JSON.stringify(month.france))
  check('French bank: the account without a balance is named', /counted from 0: Livret$/.test(month.france?.unknown), month.france?.unknown)
  check('all banks: both together', is(month.all, '2250.00', '+255.00', '2505.00'), JSON.stringify(month.all))
  check('it comes right after the last box, as wide as the boxes', Object.values(month).every((h) => h.after === 'Expenses / earnings' && h.last && h.wide))
  check('a deferred card: after its box too', await p.eval(`document.querySelectorAll('section')[1].querySelector('.p-deferred').compareDocumentPosition(document.querySelectorAll('section')[1].querySelector('[data-held]')) === 4`))
  const next = await held(0, 'All banks')
  check('this month starts from what last month ended with', is(next, '2505.00', '-70.00', '2435.00'), JSON.stringify(next))
  const total = await p.eval(`document.querySelector('[data-money-held-total]').textContent.replace(/[^0-9.-]/g, '')`)
  check('it ends with the total of the window', total === next.end, total)
  await p.eval(`document.querySelectorAll('section')[1].scrollIntoView({ block: 'start' })`)
  await sleep(900)
  await shot('1-month.png')
  await p.eval(`[...document.querySelectorAll('section')[1].querySelectorAll('[data-part-block]')].at(-1).scrollIntoView({ block: 'start' })`)
  await sleep(900)
  await shot('2-bank.png')
  await p.click('[aria-label="Dark mode"]')
  await sleep(900)
  await shot('3-dark.png')
  await view('Analytics')
  await sleep(1500)
  check('analytics: with the totals of each part, like the other boxes', await p.eval(`document.querySelectorAll('[data-totals]').length === document.querySelectorAll('[data-totals] [data-held]').length`))
  await view('Statements')
  await p.clickText('Year', { selector: 'button', partial: false })
  await p.waitFor(`document.querySelector('section [data-held]') !== null`, 20000, 'the year')
  await sleep(1500)
  const years = await p.eval(`[...document.querySelectorAll('section')].map((s) => s.querySelector('[data-held-side=end]')?.textContent.replace(/[^0-9.-]/g, ''))`)
  check('the year ends with the same balance', years[0] === '2435.00', years.join(' '))
  await shot('4-year.png')
  check('no error in the page', p.consoleErrors.length === 0, p.consoleErrors.slice(0, 3).join(' | '))
} catch (e) {
  check('the check ran to its end', false, e.message)
  await shot('error.png').catch(() => {})
} finally {
  await p.close()
}
console.log(`\n${checks.filter(Boolean).length}/${checks.length} checks passed`)
process.exit(checks.every(Boolean) ? 0 : 1)
