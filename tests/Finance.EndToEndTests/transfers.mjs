// End-to-end check of the accounts a transfer goes from and to, off-screen: a file is imported, an account is added by
// hand at another bank, and money is moved between them from the Add operation window, from a line of the table and from
// the other account's side. Nothing of it may go through "outside the app" unless the person says so.
//
//   node tests/Finance.EndToEndTests/transfers.mjs <ProductivityApp.exe> <output folder>
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { launch, sleep } from '../Finance.AppDriver/cdp.mjs'
import { setUp } from '../Finance.AppDriver/setup.mjs'

const [exe, out] = process.argv.slice(2).map((path) => resolve(path))
if (!exe || !out) { console.error('usage: transfers.mjs <exe> <out>'); process.exit(2) }
rmSync(out, { recursive: true, force: true })
mkdirSync(out, { recursive: true })
const checks = []
const check = (name, ok, detail = '') => { checks.push(!!ok); console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  — ' + detail : ''}`) }

// This month, so that Add operation (dated today) lands beside the file's operations.
const day = (n) => new Date().toLocaleDateString('en-CA').slice(0, 8) + String(n).padStart(2, '0')
const file = join(out, 'current.csv')
writeFileSync(file, `Date,Description,Amount\n${day(1)},GROCERY STORE,-12.40\n${day(1)},TRANSFER BETWEEN ACCOUNTS,-45.00\n${day(1)},PAYROLL DEPOSIT EXAMPLE CORP,900.00\n`)

const p = await launch(exe, ['--offscreen', '--data-dir', join(out, 'data'), '--size', '1400x1000'], 9341)
const shot = (name) => p.shot(join(out, name))
// An operation entered by hand is of today, any day of the month.
const lastDay = new Date(new Date().getFullYear(), new Date().getMonth() + 1, 0).getDate()
const month = async () => (await p.engine('periods.report', { from: day(1), to: day(lastDay), granularity: 'month' })).global
const held = async (id) => (await p.engine('accounts.held')).accounts.find((a) => a.id === id)?.balance ?? 0
const closed = () => p.waitFor(`document.querySelector('[role=listbox], [role=menu]') === null`, 5000, 'list closed')
/** One value of a list of a side of the window. */
const choose = async (side, field, value) => {
  await p.mouseClick(`[data-transfer-end="${side}"] [role=combobox]`, field === 'Bank' ? 0 : 1)
  await p.clickText(value, { selector: '[role=option]' })
  await closed()
}
const end = (side) => p.eval(`[...document.querySelectorAll('[data-transfer-end="${side}"] [role=combobox]')].map((c) => c.innerText.trim()).join(' / ')`)
const button = (name) => p.eval(`[...document.querySelectorAll('[role=dialog] button')].find((b) => b.innerText === '${name}')?.disabled === false`)
const press = async (name) => { await p.clickText(name, { selector: '[role=dialog] button' }); await p.waitFor(`document.querySelector('[role=dialog]') === null`, 8000, 'window closed'); await sleep(900) }
const type = async (selector, value) => { await p.eval(`(() => { const i = document.querySelector('${selector}'); i.focus(); i.select() })()`); await p.send('Input.insertText', { text: value }); await sleep(300) }
/** The line of the transfers table with this amount (its text content: a line off the screen has no visible text). */
const row = (amount) => `[...document.querySelectorAll('[data-movements] tbody tr')].find((r) => r.textContent.includes('${amount}'))`
const places = (amount) => p.eval(`(() => { const r = ${row(amount)}; return r ? [...r.querySelectorAll('[data-place]')].map((x) => [...x.children].map((c) => c.textContent).join(' | ')).join(' -> ') : 'no line' })()`)
const statements = async () => { await p.clickText('Calendar', { selector: 'nav button' }); await sleep(400); await p.clickText('Statements', { selector: 'nav button' }); await sleep(1200)
  if (await p.eval(`[...document.querySelectorAll('button')].some((b) => b.innerText.trim() === 'Unfold everything')`)) await p.clickText('Unfold everything'); await sleep(1200)
  // The transfers have a table of their own in each bank, folded at first.
  await p.eval(`[...document.querySelectorAll('[data-section="movements"]')].filter((s) => !s.querySelector('[data-movements]')).forEach((s) => s.querySelector('button, .MuiAccordionSummary-root').click())`)
  await p.waitFor(`document.querySelector('[data-movements] tbody tr') !== null`, 8000, 'the transfers table'); await sleep(900) }

try {
  await setUp(p, { region: 'CA' })
  const draft = await p.engine('import.parseFile', { path: file })
  await p.engine('import.choose', { draftId: draft.id, accountId: null, kind: 'bank', bankId: null })
  await p.engine('import.commit', { draftId: draft.id, accountId: null, newAccountName: 'Everyday', currency: 'CAD', kind: 'bank', edits: [], bankId: null, newBankName: 'Northwind Bank' })
  const current = (await p.engine('accounts.list')).find((a) => a.name === 'Everyday')
  const bank = (await p.engine('banks.save', { bank: { id: 0, name: 'Contoso Bank', country: 'Canada', system: 'northAmerica', currency: 'CAD', dateFormat: 'yearMonthDay' } })).find((b) => b.name === 'Contoso Bank')
  const savings = await p.engine('accounts.add', { bankId: bank.id, name: 'Holiday savings', currency: 'CAD', kind: 'savings' })
  await p.engine('accounts.add', { bankId: bank.id, name: 'Spare', currency: 'CAD', kind: 'bank' })
  const dollars = await p.engine('accounts.add', { bankId: current.bankId, name: 'Dollars', currency: 'USD', kind: 'bank' })
  await p.engine('accounts.add', { bankId: bank.id, name: 'Pounds', currency: 'GBP', kind: 'bank' })
  await p.eval(`window.__old = true; setTimeout(() => location.reload(), 0)`)
  await p.waitFor(`!window.__old && document.querySelector('nav') !== null`)
  await sleep(1500)

  // Add operation > Transfer: 30 from the imported account to the one added by hand.
  await p.clickText('Add operation')
  await sleep(500)
  await p.clickText('Transfer', { selector: '[role=dialog] button' })
  await sleep(300)
  check('a transfer asks where it goes: nothing is taken for granted', !(await button('Add')) && !(await p.eval(`[...document.querySelectorAll('[role=dialog] label')].some((l) => l.innerText === 'Account' && !l.closest('[data-transfer-end]'))`)))
  await shot('1-add-transfer.png')
  await choose('From', 'Bank', 'Northwind Bank')
  if (!(await end('From')).includes('Everyday')) await choose('From', 'Account', 'Everyday')
  await choose('To', 'Bank', 'Contoso Bank')
  await choose('To', 'Account', 'Holiday savings')
  await type('[role=dialog] input[inputmode=decimal]', '30')
  check('each side shows its bank and its account', (await end('From')) === 'Northwind Bank / Everyday' && (await end('To')) === 'Contoso Bank / Holiday savings', `${await end('From')} -> ${await end('To')}`)
  await shot('2-add-transfer-chosen.png')
  await press('Add')
  const added = (await month()).movements.find((m) => m.amount === 30)
  check('30 goes from the imported account to the one added by hand, nothing outside the app', added && !added.fromOutside && !added.toOutside && added.fromAccount === current.id && added.toAccount === savings.id, `${added?.from} -> ${added?.to}`)
  check('the account added by hand holds the 30', (await held(savings.id)) === 30, String(await held(savings.id)))
  const total = await month()
  check('a transfer is neither spent nor earned', total.expenses === 12.4 && total.earnings === 900, `${total.expenses} / ${total.earnings}`)

  // The imported line, whose other half no file holds: its side is chosen in place in the table.
  await statements()
  check('the imported transfer goes outside until its account is chosen', /not imported/.test(await places('45.00')), await places('45.00'))
  await p.eval(`${row('45.00')}.scrollIntoView({ block: 'center' })`)
  await sleep(400)
  await shot('3-table.png')
  await p.eval(`${row('45.00')}.querySelector('[data-place=to]').click()`)
  await sleep(400)
  await shot('4-table-menu.png')
  await p.clickText('Holiday savings', { selector: '[role=menuitem]' })
  await closed()
  await sleep(1500)
  check('chosen in the table: it goes to that account', (await places('45.00')).endsWith('Holiday savings | Contoso Bank · Savings account'), await places('45.00'))
  check('and the money with it', (await held(savings.id)) === 75, String(await held(savings.id)))
  await p.eval(`${row('45.00')}.scrollIntoView({ block: 'center' })`)
  await sleep(400)
  await shot('5-table-chosen.png')

  // Opened again: its sides are there, and one can be changed for an account in another currency.
  await p.eval(`${row('45.00')}.querySelector('button[aria-label^=Edit]').click()`)
  await p.waitFor(`document.querySelector('[data-transfer-end=To]') !== null`)
  await sleep(700)
  check('opened again, the window shows both sides', (await end('From')) === 'Northwind Bank / Everyday' && (await end('To')) === 'Contoso Bank / Holiday savings', `${await end('From')} -> ${await end('To')}`)
  await shot('6-edit.png')
  await choose('To', 'Bank', 'Northwind Bank')
  await sleep(900)
  const converted = await p.eval(`document.querySelector('[data-received] input')?.value ?? ''`)
  check('another currency: the amount received is proposed at the rate of the day', (await end('To')) === 'Northwind Bank / Dollars' && Number(converted) > 25 && Number(converted) < 45, converted)
  await type('[data-received] input', '32.10')
  await choose('To', 'Bank', 'Contoso Bank')
  await choose('To', 'Account', 'Pounds')
  await sleep(900)
  const pounds = await p.eval(`document.querySelector('[data-received] input')?.value ?? ''`)
  check('an account in a third currency: converted again, not the amount typed for the other', pounds !== '32.10' && Number(pounds) > 15 && Number(pounds) < 32, pounds)
  await choose('To', 'Bank', 'Northwind Bank')
  await sleep(900)
  await type('[data-received] input', '32.10')
  await shot('7-edit-currency.png')
  await press('Save')
  check('the amount typed is what arrived, and nothing stays in the first account', (await held(dollars.id)) === 32.1 && (await held(savings.id)) === 30, `${await held(dollars.id)} / ${await held(savings.id)}`)

  // From the other account's side: the bank added by hand has the same line, edited from there too.
  const bankPart = (await p.engine('periods.report', { from: day(1), to: day(lastDay), granularity: 'month' })).banks.find((b) => b.name === 'Contoso Bank').summary
  const there = bankPart.movements.find((m) => m.amount === 30)
  check('the other bank shows the transfer with an operation to edit', there && bankPart.transactions.some((t) => t.id === there.editId))
  await p.engine('tx.setEnds', { id: there.editId, ends: { from: current.id, to: null } })
  const outside = (await month()).movements.find((m) => m.amount === 30)
  check('said to go outside the app, it does', outside.toOutside && (await held(savings.id)) === 0)
  await p.engine('tx.setEnds', { id: outside.editId, ends: { from: current.id, to: savings.id } })

  await p.clickText('Analytics', { selector: 'nav button' })
  await sleep(1200)
  await p.clickText('Transfers', { selector: 'button' })
  await sleep(2000)
  await shot('8-diagram.png')
  check('the diagram has no box for the outside', !(await month()).diagram.nodes.some((n) => n.outside))
  // The calendar, its transfers shown: both accounts have the operation, and either one opens the same transfer.
  await p.engine('settings.set', { key: 'calendarHideTransfers', value: 'false' })
  await p.clickText('Calendar', { selector: 'nav button' })
  await p.eval(`window.__old = true; setTimeout(() => location.reload(), 0)`)
  await p.waitFor(`!window.__old && document.querySelector('nav') !== null`)
  await sleep(2000)
  if (!(await p.eval(`document.querySelector('.fc') !== null`))) { await p.clickText('Calendar', { selector: 'nav button' }); await sleep(1800) }
  await shot('9-calendar.png')
  const lines = await p.eval(`document.querySelectorAll('[data-day-operation]').length`)
  const opens = []
  for (let i = 0; i < 2; i++) {
    await p.eval(`document.querySelectorAll('[data-day-operation]')[${i}].click()`)
    await p.waitFor(`document.querySelector('[data-transfer-end=To]') !== null`, 5000, 'the transfer opened from the calendar')
    await sleep(700)
    opens.push(`${await end('From')} -> ${await end('To')}`)
    await press('Cancel')
  }
  check('the calendar has both sides, and each opens the same transfer', lines === 2 && opens.every((o) => o === 'Northwind Bank / Everyday -> Contoso Bank / Holiday savings'), opens.join(' ; '))
  await p.engine('report.export', { from: day(1), to: day(lastDay), granularity: 'month', folder: out, fileName: 'report' })
  check('the PDF report is made', existsSync(join(out, 'report.pdf')))
  check('no error in the page', p.consoleErrors.length === 0, p.consoleErrors.slice(0, 3).join(' | '))
} catch (e) {
  check('the check ran to its end', false, e.message)
  await shot('error.png').catch(() => {})
} finally {
  await p.close()
}
console.log(`\n${checks.filter(Boolean).length}/${checks.length} checks passed`)
process.exit(checks.every(Boolean) ? 0 : 1)
