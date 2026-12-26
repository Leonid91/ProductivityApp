// End-to-end check of the lines a file shares with the account it goes to, off-screen: they are shown in a table beside
// the operation they are like, and the person decides which are duplicates and which are operations of their own. Then
// the brand and the category of an expense, an income and a transfer entered by hand.
//
//   node tests/Finance.EndToEndTests/duplicates.mjs <ProductivityApp.exe> <output folder>
import { mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { launch, sleep } from '../Finance.AppDriver/cdp.mjs'
import { setUp } from '../Finance.AppDriver/setup.mjs'

const [exe, out] = process.argv.slice(2).map((path) => resolve(path))
if (!exe || !out) { console.error('usage: duplicates.mjs <exe> <out>'); process.exit(2) }
rmSync(out, { recursive: true, force: true })
mkdirSync(out, { recursive: true })
const checks = []
const check = (name, ok, detail = '') => { checks.push(!!ok); console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  — ' + detail : ''}`) }
const write = (name, lines) => { writeFileSync(join(out, name), 'Date,Description,Amount\n' + lines.join('\n') + '\n'); return name }

const first = write('october.csv', ['2026-10-05,GROCERY STORE,-52.10', '2026-10-06,COFFEE CORNER,-4.75', '2026-10-07,RENT PAYMENT,-900.00', '2026-10-15,PAYROLL DEPOSIT EXAMPLE CORP,2100.00'])
const second = write('october-november.csv', ['2026-10-05,GROCERY STORE,-52.10', '2026-10-06,COFFEE CORNER,-4.75', '2026-10-07,WIRE TO LANDLORD,-900.00',
  '2026-10-15,PAYROLL DEPOSIT EXAMPLE CORP,2100.00', '2026-10-22,BOOKSHOP,-20.00', '2026-11-03,PHARMACY,-11.30'])
const third = write('november.csv', ['2026-11-03,PHARMACY,-11.30', '2026-11-09,CINEMA,-14.00'])

const p = await launch(exe, ['--offscreen', '--data-dir', join(out, 'data'), '--size', '1400x1000'], 9343)
const shot = (name) => p.shot(join(out, name))
const card = (name) => `[data-draft="${name}"]`
/** Drops files on the window, as from the desktop. */
const drop = async (...names) => {
  const files = names.map((n) => [n, Buffer.from(readFileSync(join(out, n))).toString('base64')])
  await p.eval(`(() => {
    const data = new DataTransfer()
    for (const [name, text] of ${JSON.stringify(files)}) data.items.add(new File([Uint8Array.from(atob(text), (c) => c.charCodeAt(0))], name, { type: 'text/csv' }))
    // The page's own drop area: the deepest place, so that every one around it hears of it.
    const zone = [...document.querySelectorAll('button')].find((b) => b.textContent.includes('Browse') || b.textContent.includes('Choose')) ?? document.querySelector('main')
    for (const type of ['dragenter', 'dragover', 'drop']) zone.dispatchEvent(new DragEvent(type, { bubbles: true, cancelable: true, dataTransfer: data }))
  })()`)
  for (const n of names) await p.waitFor(`document.querySelector('${card(n)}') !== null`, 15000, n)
  await sleep(500)
}
const chooseAccount = async (name, account) => {
  await p.mouseClick(`${card(name)} [role=combobox]`, 0)
  await p.clickText(account, { selector: '[role=option]', partial: true })
  await p.waitFor(`document.querySelector('[role=listbox]') === null && document.querySelector('${card(name)} [data-draft-lines]') !== null`, 8000, 'account chosen')
  await sleep(600)
}
/** Each line of the table: its cells and the decision shown. */
const table = (name) => p.eval(`[...document.querySelectorAll('${card(name)} [data-duplicate]')].map((r) => [...[...r.cells].slice(1, 4).map((c) => c.textContent), r.querySelector('[aria-pressed=true]')?.textContent].join(' | '))`)
const decide = async (name, label, decision) => {
  await p.eval(`[...[...document.querySelectorAll('${card(name)} [data-duplicate]')].find((r) => r.cells[1].textContent === '${label}').querySelectorAll('button')].find((b) => b.textContent === '${decision}').click()`)
  await sleep(250)
}
const importButton = (name) => p.eval(`[...document.querySelectorAll('${card(name)} button')].find((b) => b.textContent.startsWith('Import')).textContent`)
const save = async (name) => {
  await p.eval(`[...document.querySelectorAll('${card(name)} button')].find((b) => b.textContent.startsWith('Import')).click()`)
  await p.waitFor(`document.querySelector('${card(name)}') === null`, 15000, 'imported')
  await sleep(700)
}
const amounts = async () => {
  const r = await p.engine('periods.report', { from: '2026-10-01', to: '2026-11-30', granularity: 'month' })
  return r.banks.flatMap((b) => b.summary.transactions).map((t) => t.amount)
}
const times = async (amount) => (await amounts()).filter((a) => a === amount).length

try {
  await setUp(p, { region: 'CA' })
  const draft = await p.engine('import.parseFile', { path: join(out, first) })
  await p.engine('import.choose', { draftId: draft.id, accountId: null, kind: 'bank', bankId: null })
  await p.engine('import.commit', { draftId: draft.id, accountId: null, newAccountName: 'Everyday', currency: 'CAD', kind: 'bank', edits: [], bankId: null, newBankName: 'Northwind Bank' })
  await p.eval(`window.__old = true; setTimeout(() => location.reload(), 0)`)
  await p.waitFor(`!window.__old && document.querySelector('nav') !== null`)
  await sleep(1200)
  await p.clickText('Import', { selector: 'nav button' })
  await sleep(800)

  // Two files dropped together, both of the account.
  await drop(second, third)
  check('no table before the account is chosen', (await table(second)).length === 0)
  await chooseAccount(second, 'Everyday')
  await chooseAccount(third, 'Everyday')
  const lines = await table(second)
  check('the lines the account already has are in a table, the unsure one first', lines.length === 4 && lines[0].startsWith('WIRE TO LANDLORD') && lines[0].includes('RENT PAYMENT'), lines.join(' ; '))
  check('each says the file it is already in', lines.every((l) => l.includes('october.csv')))
  check('sure: a duplicate; unsure: kept', lines[0].endsWith('Keep both') && lines.slice(1).every((l) => l.endsWith('Duplicate')))
  check('a file with nothing in common has no table', (await table(third)).length === 0)
  check('only what is new is imported', (await importButton(second)) === 'Import 3 operations', await importButton(second))
  await p.eval(`document.querySelector('${card(second)}').scrollIntoView({ block: 'start' })`)
  await sleep(400)
  await shot('1-duplicates.png')

  await decide(second, 'WIRE TO LANDLORD', 'Duplicate')
  await decide(second, 'COFFEE CORNER', 'Keep both')
  check('decided by hand: the rent a duplicate, the coffee an operation of its own', (await importButton(second)) === 'Import 3 operations'
    && (await table(second)).join() !== lines.join(), (await table(second)).join(' ; '))
  await shot('2-decided.png')
  const all = async (d) => { await p.eval(`[...document.querySelectorAll('${card(second)} [data-all-duplicates] button')].find((b) => b.textContent === '${d}').click()`); await sleep(300) }
  await all('Keep both')
  check('all kept in one click', (await importButton(second)) === 'Import 6 operations', await importButton(second))
  await all('Duplicate')
  check('all duplicates in one click', (await importButton(second)) === 'Import 2 operations', await importButton(second))
  await decide(second, 'COFFEE CORNER', 'Keep both')
  await save(second)
  check('imported as decided', (await times(-4.75)) === 2 && (await times(-900)) === 1 && (await times(-52.1)) === 1 && (await times(-20)) === 1, (await amounts()).join())

  // The file still open now shares a line with the one just imported.
  const after = await table(third)
  check('the other open file is compared with what was just imported', after.length === 1 && after[0].startsWith('PHARMACY') && after[0].includes(second) && after[0].endsWith('Duplicate'), after.join())
  await shot('3-other-file.png')
  await save(third)
  check('its shared line is stored once', (await times(-11.3)) === 1 && (await times(-14)) === 1)

  // By hand: the brand and the category, whatever the operation is.
  await p.clickText('Statements', { selector: 'nav button' })
  await sleep(900)
  for (const [mode, brand, category, amount] of [['Expense', 'My Own Shop', 'Restaurants', -7.01], ['Income', 'My Own Client', 'Salary', 7.02], ['Transfer', 'My Own Transfer', 'investments', -7.03]]) {
    await p.clickText('Add operation')
    await sleep(500)
    await p.clickText(mode, { selector: '[role=dialog] button' })
    await sleep(300)
    if (mode === 'Transfer') for (const [side, at] of [['From', 'Northwind Bank'], ['To', 'Outside the app']]) {
      await p.mouseClick(`[data-transfer-end="${side}"] [role=combobox]`, 0)
      await p.clickText(at, { selector: '[role=option]' })
      await p.waitFor(`document.querySelector('[role=listbox]') === null`)
    }
    await p.eval(`document.querySelector('[role=dialog] input[inputmode=decimal]').focus()`)
    await p.send('Input.insertText', { text: String(Math.abs(amount)) })
    await p.eval(`(() => { const i = document.querySelector('[role=dialog] .MuiAutocomplete-root input'); i.focus(); i.select() })()`)
    await p.send('Input.insertText', { text: brand })
    await sleep(200)
    await p.eval(`document.activeElement.blur()`)
    // The category's box is the one after the brand's (which is a list to type in as well).
    const at = await p.eval(`(() => { const all = [...document.querySelectorAll('[role=dialog] [role=combobox]')]; return all.findIndex((c) => c.tagName === 'INPUT') + 1 })()`)
    await p.mouseClick('[role=dialog] [role=combobox]', at)
    await sleep(300)
    const picked = await p.eval(`(() => { const o = [...document.querySelectorAll('[role=option]')].find((x) => x.textContent.toLowerCase().includes('${category.toLowerCase()}')); o?.click(); return o?.textContent })()`)
    await sleep(500)
    await shot(`4-${mode.toLowerCase()}.png`)
    await p.clickText('Add', { selector: '[role=dialog] button' })
    await p.waitFor(`document.querySelector('[role=dialog]') === null`)
    await sleep(700)
    const today = new Date().toLocaleDateString('en-CA')
    const month = await p.engine('periods.report', { from: today, to: today, granularity: 'month' })
    const saved = month.banks.flatMap((b) => b.summary.transactions).find((t) => t.amount === amount)
    const name = (await p.engine('app.init')).categories.find((c) => c.id === saved?.categoryId)?.name
    check(`${mode}: saved with the brand and the category chosen by hand`, saved?.brand === brand && picked === name, `${saved?.brand} / ${name}`)
  }
  check('no error in the page', p.consoleErrors.length === 0, p.consoleErrors.slice(0, 3).join(' | '))
} catch (e) {
  check('the check ran to its end', false, e.message)
  await shot('error.png').catch(() => {})
} finally {
  await p.close()
}
console.log(`\n${checks.filter(Boolean).length}/${checks.length} checks passed`)
process.exit(checks.every(Boolean) ? 0 : 1)
