// End-to-end check of the balance of each account in "Transfers over time", off-screen: after "Net moved", the balance at the
// start of the period and at its end, for a Canadian bank and a French one with a deferred debit card. One account's file gives
// no balance: it is counted from 0, and pointing at its amounts says so. The amounts are typed again in place, asked first or
// not as Settings say.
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
  // 1,230.00 before last month, 1,430.00 after it, 1,400.00 after this month.
  'chequing.csv': ['Date,Description,Amount,Balance', `${day(-1, 5)},Payroll Example,500.00,1730.00`, `${day(-1, 20)},Transfer to savings,-300.00,1430.00`, `${day(0, 1)},Transfer to savings,-30.00,1400.00`],
  'savings.csv': ['Date,Description,Amount', `${day(-1, 20)},Transfer from chequing,300.00`, `${day(0, 1)},Transfer from chequing,30.00`],
  // The balance of the day the file was made, above the operations; the purchases are paid by the debit of this month.
  'courant.csv': [`Solde au ${day(0, 1)} : 960,00 EUR`, 'Libelle simplifie;Type operation;Categorie;Sous categorie;Debit;Credit;Date operation;Date de valeur',
    `DEBIT DIFFERE N° ...1111;Carte bancaire;Transaction exclue;Transaction exclue;-40.00;;${day(0, 1)};${day(0, 1)}`,
    `CB PHARMACIE DU LAC;Carte bancaire;Sante;Sante;-40.00;;${day(-1, 12)};${day(0, 1)}`,
    `VIREMENT INTERNE VERS LIVRET;Virement;Virement interne;Virement interne;-20.00;;${day(-1, 10)};${day(-1, 10)}`],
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
/** The columns of the diagram of the n-th period shown: for each account, what it gained or gave, its balance at the start and at the end. */
const columns = (period) => p.eval(`(() => {
  const c = document.querySelectorAll('section')[${period}].querySelector('[data-transfer-timeline]')
  const names = [...c.querySelectorAll('[data-timeline-lane]')].map((e) => e.dataset.timelineLane).filter((n) => n !== 'outside')
  const texts = (key) => [...c.querySelectorAll('[data-timeline-' + key + ']')].map((e) => e.textContent.replace('−', '-').replace(/[^0-9.+-]/g, ''))
  const [net, start, end] = [texts('net'), texts('start'), texts('end')]
  return Object.fromEntries(names.map((n, i) => [n, [net[i], start[i], end[i]].join(' ')]))
})()`)
/** The heads of the columns from left to right, and whether every amount is inside its box, no box over another. */
const drawn = (period) => p.eval(`(() => {
  const c = document.querySelectorAll('section')[${period}].querySelector('[data-transfer-timeline]')
  const cells = [...c.querySelectorAll('[data-timeline-net], [data-timeline-start], [data-timeline-end]')].map((e) => [e.getBoundingClientRect(), e.previousElementSibling.getBoundingClientRect()])
  const heads = [...c.querySelectorAll('text')].filter((e) => ['Net moved', 'Start cash', 'End cash'].includes(e.textContent)).sort((a, b) => a.getBoundingClientRect().left - b.getBoundingClientRect().left).map((e) => e.textContent)
  const card = c.getBoundingClientRect()
  return { heads: heads.join(', '), inside: cells.every(([t, b]) => t.left >= b.left && t.right <= b.right && b.right <= card.right),
    apart: cells.every(([, a], i) => cells.every(([, b], j) => i === j || a.right <= b.left || b.right <= a.left || a.bottom <= b.top || b.bottom <= a.top)) }
})()`)
/** What is said when the mouse is on an amount of an account. */
const pointAt = async (period, account, key) => {
  const at = await p.eval(`(() => {
    const c = document.querySelectorAll('section')[${period}].querySelector('[data-transfer-timeline]')
    const i = [...c.querySelectorAll('[data-timeline-lane]')].findIndex((e) => e.dataset.timelineLane === '${account}')
    const r = c.querySelectorAll('[data-timeline-${key}]')[i].getBoundingClientRect()
    return { x: r.left + r.width / 2, y: r.top + r.height / 2 }
  })()`)
  await p.send('Input.dispatchMouseEvent', { type: 'mouseMoved', x: 5, y: 5 })
  await sleep(500)
  await p.send('Input.dispatchMouseEvent', { type: 'mouseMoved', ...at })
  await sleep(700)
  return p.eval(`document.querySelector('[role=tooltip]')?.textContent ?? ''`)
}
/** Opens an amount of an account with the mouse, types over it and presses a key. */
const press = async (key, code) => { for (const type of ['keyDown', 'keyUp']) await p.send('Input.dispatchKeyEvent', { type, key, code: key, windowsVirtualKeyCode: code, ...(key === 'Enter' && type === 'keyDown' && { text: '\r' }) }) }
const retype = async (scope, account, key, text, last = ['Enter', 13]) => {
  const at = await p.eval(`(() => {
    const c = ${scope}
    const i = [...c.querySelectorAll('[data-timeline-lane]')].findIndex((e) => e.dataset.timelineLane === '${account}')
    const r = c.querySelectorAll('[data-timeline-${key}]')[i].getBoundingClientRect()
    return { x: r.left + r.width / 2, y: r.top + r.height / 2 }
  })()`)
  for (const type of ['mousePressed', 'mouseReleased']) await p.send('Input.dispatchMouseEvent', { type, ...at, button: 'left', clickCount: 1 })
  await p.waitFor(`document.querySelector('[data-timeline-input="${key}"]') === document.activeElement`, 5000, 'the field')
  const box = await p.eval(`(() => { const r = document.activeElement.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2 } })()`)
  await p.send('Input.insertText', { text })
  if (text === '') await press('Delete', 46)
  if (last) await press(...last)
  await sleep(1200)
  return Math.abs(box.x - at.x) < 3 && Math.abs(box.y - at.y) < 3
}
const card = (period) => `document.querySelectorAll('section')[${period}].querySelector('[data-transfer-timeline]')`
const asked = () => p.eval(`[...document.querySelectorAll('[role=dialog]')].map((d) => d.innerText.replace(/\\s+/g, ' ')).filter((s) => s.includes('Revert')).join()`)
const total = () => p.eval(`document.querySelector('[data-money-held-total]').textContent.replace(/[^0-9.-]/g, '')`)
const show = async (period) => {
  await p.waitFor(`document.querySelectorAll('section')[${period}]?.querySelector('[data-transfer-timeline] svg') != null`, 20000, 'the diagram')
  await p.eval(`document.querySelectorAll('section')[${period}].querySelector('[data-transfer-timeline]').scrollIntoView({ block: 'center' })`)
  await sleep(900)
}

try {
  await setUp(p)
  const canada = (await p.engine('banks.list'))[0]
  await p.engine('banks.save', { bank: { id: 0, name: "Caisse d'Epargne", country: 'France', system: 'france', currency: 'CAD' } })
  const france = (await p.engine('banks.list')).find((b) => b.country === 'France')
  await p.engine('accounts.add', { bankId: canada.id, name: 'Chequing', currency: 'CAD', kind: 'bank' })
  await p.engine('accounts.add', { bankId: canada.id, name: 'Savings', currency: 'CAD', kind: 'savings' })
  await p.engine('accounts.add', { bankId: france.id, name: 'Current', currency: 'CAD', kind: 'bank' })
  await reload()
  await view('Import')
  await drop('chequing.csv', 'Chequing')
  const none = await drop('savings.csv', 'Savings')
  check('import: a file without a balance says the account is counted from 0', /no balance.*counted from 0/.test(none), none)
  const one = await drop('courant.csv', 'Current')
  check('import: the only balance of the file is said', /prints one balance, \S*960[.,]00/.test(one), one)
  await reload()

  await view('Statements')
  check('statements: no balance under the boxes of the totals', await p.eval(`document.querySelector('[data-totals]') !== null && !document.querySelector('main').textContent.includes('counted from 0')`))
  await view('Analytics')
  await p.clickText('Transfers', { selector: '[data-analytics-view] button' })
  await show(1)
  const last = await columns(1)
  check('last month, Canadian bank: -300.00, from 1,230.00 to 1,430.00', last.Chequing === '-300.00 1230.00 1430.00', JSON.stringify(last))
  check('last month, French bank: the purchase waits for its debit', last.Current === '-20.00 1020.00 1000.00', last.Current)
  check('last month, no balance in the file: counted from 0', last.Savings === '+300.00 0.00 300.00', last.Savings)
  const look = await drawn(1)
  check('Start cash then End cash after Net moved, each amount in its box', look.heads === 'Net moved, Start cash, End cash' && look.inside && look.apart, JSON.stringify(look))
  check('nothing written under the diagram', !(await p.eval(`document.querySelectorAll('section')[1].querySelector('[data-transfer-timeline]').textContent`)).includes('counted from 0'))
  const known = await pointAt(1, 'Chequing', 'end'), unknown = [await pointAt(1, 'Savings', 'start'), await pointAt(1, 'Savings', 'end')]
  check('pointed at, an amount no file gives says so in a few words, the others say nothing', known === '' && unknown.every((said) => said === 'Not in files, counted from 0'), JSON.stringify({ known, unknown }))
  await shot('1-month.png')
  await show(0)
  const now_ = await columns(0)
  check('this month starts from what last month ended with', now_.Chequing === '-30.00 1430.00 1400.00' && now_.Savings === '+30.00 300.00 330.00', JSON.stringify(now_))
  await p.click('[aria-label="Dark mode"]')
  await show(1)
  await shot('2-dark.png')
  await p.click('section:nth-of-type(2) [data-timeline-whole], section [data-timeline-whole]')
  await p.waitFor(`document.querySelector('[data-timeline-dialog] [data-timeline-end]') !== null`, 8000, 'the whole screen')
  await sleep(700)
  await p.eval(`document.querySelector('[data-timeline-dialog] [data-timeline-hint]').dispatchEvent(new MouseEvent('mouseover', { bubbles: true }))`)
  await sleep(700)
  check('the same on the whole screen', await p.eval(`document.querySelector('[role=tooltip]')?.textContent`) === 'Not in files, counted from 0')
  await shot('3-whole-screen.png')
  await p.click('[data-timeline-dialog] [aria-label="Close"]')
  await p.waitFor(`document.querySelector('[data-timeline-dialog]') === null`, 8000, 'closed')
  await p.clickText('Year', { selector: 'button' })
  await sleep(1500)
  await show(0)
  const year = await columns(0)
  check('the year ends with the same balances', year.Chequing?.endsWith(' 1400.00') && year.Savings?.endsWith(' 330.00'), JSON.stringify(year))
  await shot('4-year.png')

  // Typed by hand, without being asked (as it is at first).
  await p.click('[aria-label="Light mode"]')
  await p.clickText('Month', { selector: 'button' })
  await sleep(1500)
  await show(1)
  const held = await total()
  const over = await retype(card(1), 'Savings', 'end', '500', null)
  await shot('5-typing.png')
  await press('Enter', 13)
  await sleep(1200)
  const typed = await columns(1), after = await columns(0)
  check('End cash typed: kept without a question, the field over its amount', over && (await asked()) === '' && typed.Savings === '+300.00 200.00 500.00', JSON.stringify({ over, typed }))
  check('the next month starts from it, and so does the Total', after.Savings === '+30.00 500.00 530.00' && Number(await total()) === Number(held) + 200, `${after.Savings}, ${held} then ${await total()}`)
  await show(1)
  check('pointed at, it says it was typed by hand', (await pointAt(1, 'Savings', 'end')) === 'Typed by hand' && (await pointAt(1, 'Savings', 'start')) === '')
  await retype(card(1), 'Savings', 'end', '900', ['Escape', 27])
  check('Escape leaves it as it was', (await columns(1)).Savings === '+300.00 200.00 500.00')
  await retype(card(1), 'Savings', 'end', 'abc')
  check('not an amount: the field stays open, in red', await p.eval(`document.querySelector('[data-timeline-input]')?.getAttribute('aria-invalid') === 'true'`))
  await press('Escape', 27)
  await retype(card(1), 'Savings', 'net', '-50')
  check('Net moved typed: nothing else of the account moves', (await columns(1)).Savings === '-50.00 200.00 500.00', (await columns(1)).Savings)

  // Asked first, once Settings say so.
  await view('Settings')
  const toggle = '[aria-label="Ask before changing Net moved, Start cash or End cash"]'
  check('the setting is there, off at first', await p.eval(`document.querySelector('${toggle}')?.checked === false`))
  await p.eval(`document.querySelector('${toggle}').scrollIntoView({ block: 'center' })`)
  await p.click(toggle)
  await sleep(600)
  await shot('6-setting.png')
  await view('Analytics')
  await p.clickText('Transfers', { selector: '[data-analytics-view] button' })
  await show(1)
  await retype(card(1), 'Chequing', 'start', '1,000.00')
  const question = await asked()
  await shot('7-question.png')
  check('the question names the account, the amount before and after', /Change Start cash of Chequing\? .*1,230\.00 → .*1,000\.00.*Revert Confirm/i.test(question), question)
  await p.clickText('Revert', { selector: '[role=dialog] button' })
  await sleep(800)
  check('Revert leaves it as it was', (await columns(1)).Chequing === '-300.00 1230.00 1430.00', (await columns(1)).Chequing)
  await retype(card(1), 'Chequing', 'start', '1,000.00')
  await p.clickText('Confirm', { selector: '[role=dialog] button' })
  await sleep(1200)
  check('Confirm keeps it', (await columns(1)).Chequing === '-300.00 1000.00 1430.00', (await columns(1)).Chequing)
  await retype(card(1), 'Chequing', 'net', '-310', ['Tab', 9])
  check('leaving the field asks too', /Change Net moved of Chequing/.test(await asked()), await asked())
  await p.clickText('Confirm', { selector: '[role=dialog] button' })
  await sleep(1200)
  await reload()
  await view('Analytics')
  await p.clickText('Transfers', { selector: '[data-analytics-view] button' })
  await show(1)
  const kept = await columns(1)
  check('still there after the app is opened again', kept.Chequing === '-310.00 1000.00 1430.00' && kept.Savings === '-50.00 200.00 500.00', JSON.stringify(kept))
  await p.clickText('Year', { selector: 'button' })
  await sleep(1500)
  await show(0)
  await shot('8-year.png')
  await p.clickText('All time', { selector: 'button' })
  await sleep(1500)
  await show(0)
  const all = await columns(0)
  check('a longer period counts what was typed for the month', all.Chequing?.startsWith('-340.00 ') && all.Savings?.startsWith('-20.00 '), JSON.stringify(all))
  await p.clickText('Month', { selector: 'button' })
  await sleep(1500)
  await show(1)

  // On the whole screen, which stays open; an empty field goes back to the amount of the files.
  await p.eval(`${card(1)}.querySelector('[data-timeline-whole]').click()`)
  await p.waitFor(`document.querySelector('[data-timeline-dialog] [data-timeline-end]') !== null`, 8000, 'the whole screen')
  await sleep(700)
  const whole = `document.querySelector('[data-timeline-dialog]')`
  await retype(whole, 'Chequing', 'net', '')
  const back = await asked()
  await p.clickText('Confirm', { selector: '[role=dialog] button' })
  await sleep(1200)
  check('whole screen: an empty field goes back to the amount of the files, the view staying open', /goes back to the amount from your files/.test(back) && (await columns(1)).Chequing === '-300.00 1000.00 1430.00' && await p.eval(`${whole} !== null`), back)
  await p.click('[data-timeline-dialog] [aria-label="Close"]')
  await sleep(800)
  await p.click('[aria-label="Hide amounts"]').catch(() => {})
  await sleep(600)
  check('hidden amounts cannot be opened', await p.eval(`${card(1)}.querySelector('.p-cash-edit') === null`))
  check('no error in the page', p.consoleErrors.length === 0, p.consoleErrors.slice(0, 3).join(' | '))
} catch (e) {
  check('the check ran to its end', false, e.message)
  await shot('error.png').catch(() => {})
} finally {
  await p.close()
}
console.log(`\n${checks.filter(Boolean).length}/${checks.length} checks passed`)
process.exit(checks.every(Boolean) ? 0 : 1)
