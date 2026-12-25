// The questions of the Debian package, on any computer with a shell: its scripts run with a stand-in for debconf (what the
// person answers is given), then the app opens with their answers and asks nothing.
//
//   dotnet run --project tools/Package -- questions <questions folder>
//   node tests/Finance.EndToEndTests/package.mjs <ProductivityApp.exe> <questions folder> <output folder>
import { execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { launch } from '../Finance.AppDriver/cdp.mjs'
import { opened } from '../Finance.AppDriver/setup.mjs'

const [exe, questions, out] = process.argv.slice(2).map((path) => resolve(path))
if (!exe || !questions || !out) { console.error('usage: package.mjs <exe> <questions folder> <out>'); process.exit(2) }
rmSync(out, { recursive: true, force: true })
mkdirSync(out, { recursive: true })
const checks = []
const check = (name, ok, detail = '') => { checks.push(!!ok); console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  — ' + detail : ''}`) }

// debconf's shell commands, over a folder: values/ (answers so far), given/ (what the person answers), asked (in order).
const confmodule = `
db_file() { echo "$DB/$1/$(echo "$2" | tr / _)"; }
db_get() { RET=$(cat "$(db_file values "$1")" 2>/dev/null || true); }
db_set() { printf %s "$2" > "$(db_file values "$1")"; }
db_subst() { [ -n "$3" ]; }
db_input() { [ -z "$SILENT" ] || return 30; echo "$2" >> "$DB/asked"; if [ -e "$(db_file given "$2")" ]; then cp "$(db_file given "$2")" "$(db_file values "$2")"; fi; }
db_go() { :; }
db_stop() { :; }
db_purge() { :; }
`
const templates = readFileSync(join(questions, 'templates'), 'utf8').trim().split('\n\n').map((t) => Object.fromEntries(t.split('\n').filter((l) => /^[A-Z]/.test(l)).map((l) => [l.slice(0, l.indexOf(':')), l.slice(l.indexOf(':') + 2)])))
check('every question has its type and its text, and as many values as choices', templates.length === 10 && templates.every((t) => t.Template && t.Type && t.Description
  && (!t['Choices-C'] || t['Choices-C'].split(/(?<!\\), /).length === t.Choices.split(/(?<!\\), /).length)))

/** The package installed: the answers given, the version there before (none for a first installation). Gives its folder, what was asked and the file for the app. */
function install(name, given, { before = '', silent = false } = {}) {
  const folder = join(out, name)
  for (const d of ['values', 'given', 'etc']) mkdirSync(join(folder, d), { recursive: true })
  const slashed = folder.replaceAll('\\', '/')
  writeFileSync(join(folder, 'confmodule'), confmodule)
  for (const t of templates) if (t.Default) writeFileSync(join(folder, 'values', t.Template.replace('/', '_')), t.Default)
  for (const [q, a] of Object.entries(given)) writeFileSync(join(folder, 'given', 'productivityapp_' + q), a)
  for (const script of ['config', 'postinst']) {
    writeFileSync(join(folder, script), readFileSync(join(questions, script), 'utf8').replaceAll('/usr/share/debconf/confmodule', slashed + '/confmodule').replaceAll('/etc/productivityapp', slashed + '/etc'))
    execFileSync('sh', [slashed + '/' + script, 'configure', before], { env: { ...process.env, DB: slashed, SILENT: silent ? '1' : '' }, stdio: 'inherit' })
  }
  const file = join(folder, 'etc', 'setup.conf')
  return { asked: existsSync(join(folder, 'asked')) ? readFileSync(join(folder, 'asked'), 'utf8').trim().split('\n').map((q) => q.split('/')[1]) : [], file, answers: existsSync(file) ? readFileSync(file, 'utf8') : null }
}

let port = 9350
/** The app opened with the answers of an installation: its settings (null when it shows the steps). */
async function openWith(name, file) {
  Object.assign(process.env, { PRODUCTIVITYAPP_SETUP_ANSWERS: file, PRODUCTIVITYAPP_FIRST_LAUNCH_LOG: join(out, 'first-launch.txt') })
  const p = await launch(exe, ['--offscreen', '--data-dir', join(out, name, 'data'), '--size', '1280x860'], port++)
  try {
    if (await opened(p)) return null
    return { ...(await p.engine('app.init')).settings, holidays: (await p.engine('holidays.calendars')).filter((c) => c.active).map((c) => c.id).join() }
  } finally { await p.close() }
}
const matches = (settings, wanted) => settings !== null && Object.entries(wanted).every(([k, v]) => settings[k] === v)

try {
  const france = install('france', { region: 'France' })
  check('France, kept as proposed: two questions', france.asked.join() === 'region,keep', france.asked.join())
  check('the app opens with it, without the steps', matches(await openWith('france', france.file), { region: 'FR', currency: 'EUR', ratesSource: 'ecb', newBankSystem: 'france', dateFormat: 'DD/MM/YYYY', amountFormat: '1 234,50', calendarFirstDay: '1', hoursPerWeek: '35', holidays: 'fr' }))
  const canada = install('canada', { region: 'Canada', keep: 'false', currency: 'USD', amountFormat: 'comma', holidays: 'ca, us', dateFormat: 'DD month YYYY' })
  check('Canada, changed: each setting is asked', canada.asked.length === 10, canada.asked.join())
  check('the app opens with what was changed and kept', matches(await openWith('canada', canada.file), { region: 'CA', currency: 'USD', ratesSource: 'boc', newBankSystem: 'northAmerica', dateFormat: 'DD month YYYY', amountFormat: '1 234,50', calendarFirstDay: '0', hoursPerWeek: '40', holidays: 'ca,us' }))
  const update = install('update', { region: 'France' }, { before: '0.2.0' })
  check('an update asks nothing and leaves no answers', update.asked.length === 0 && update.answers === null)
  const silent = install('silent', {}, { silent: true })
  check('installed where nothing can be asked: no answers', silent.answers === null)
  check('the app then shows the steps', await openWith('silent', silent.file) === null)
} catch (e) {
  checks.push(false)
  console.error('ERROR', e.message)
}
const bad = checks.filter((ok) => !ok).length
console.log(`\n${checks.length - bad}/${checks.length} checks passed`)
process.exit(bad ? 1 : 0)
