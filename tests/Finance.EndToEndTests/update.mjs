// End-to-end check of a real update, off-screen: a copy of the app downloads a newer build from a stand-in server, is
// replaced by it, and opens again; then a version that cannot start, and one that starts but stops, change nothing.
//
//   node tests/Finance.EndToEndTests/update.mjs <old build> <new build> <output folder> [file|folder]
// Builds made with -p:E2E=true (or Debug) and two versions: ProductivityApp.exe files (file, as on Windows), or folders of
// the portable build (folder: the way the archive of Linux is replaced, and in one piece the .app of macOS).
import { execFileSync } from 'node:child_process'
import { copyFileSync, cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { launch, attach, sleep } from '../Finance.AppDriver/cdp.mjs'
import { setUp } from '../Finance.AppDriver/setup.mjs'
import { updateServer } from '../Finance.AppDriver/updateServer.mjs'

const [oldBuild, newBuild, given, kind = 'file'] = process.argv.slice(2)
if (!oldBuild || !newBuild || !given) { console.error('usage: update.mjs <old build> <new build> <out> [file|folder]'); process.exit(2) }
const out = resolve(given)
const folder = kind === 'folder'
rmSync(out, { recursive: true, force: true })
mkdirSync(join(out, 'app'), { recursive: true })
const checks = []
const check = (name, ok, detail = '') => { checks.push(!!ok); console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  — ' + detail : ''}`) }

// As typed, from the folder this runs in: the app started again must still find it.
const data = join(given, 'data')
const app = join(out, 'app')
const exe = join(app, folder ? 'ProductivityApp.exe' : 'My finances.exe')
if (folder) { cpSync(oldBuild, app, { recursive: true }); writeFileSync(join(app, 'mine.txt'), 'kept by the person') } else copyFileSync(oldBuild, exe)

const updates = await updateServer(join(out, 'key.pem'))
Object.assign(process.env, updates.env, { PRODUCTIVITYAPP_FIRST_LAUNCH_LOG: join(out, 'first-launch.txt'), PRODUCTIVITYAPP_UPDATE_AS_FOLDER: folder ? '1' : '' })
const system = 'windows-x64'
const packed = join(out, folder ? 'new.tar.gz' : 'new.exe')
if (folder) {
  cpSync(newBuild, join(out, 'pack', 'ProductivityApp'), { recursive: true })
  execFileSync('C:/Windows/System32/tar.exe', ['-czf', packed, '-C', join(out, 'pack'), 'ProductivityApp'])
  rmSync(join(out, 'pack'), { recursive: true })
} else copyFileSync(newBuild, packed)

const port = 9341
let p = await launch(exe, ['--offscreen', '--data-dir', data, '--size', '1440x920'], port)
const ready = () => p.waitFor(`document.querySelector('nav') !== null`)
const version = async () => (await p.engine('app.init')).version
const dialog = (step, wait = 60000) => p.waitFor(`document.querySelector('[data-update-dialog="${step}"]')?.innerText`, wait, 'update pop-up: ' + step)
const answer = (label) => p.clickText(label, { selector: '[data-update-dialog] button' })
const ask = () => p.clickText('Update', { selector: 'nav button' })
/** The app opened again after the one driven has closed. */
const reopened = async () => { p = await attach(port, 120, p.target); await ready() }
const left = () => (folder ? readdirSync(app).filter((f) => f.includes('.update-')) : readdirSync(app).filter((f) => f !== 'My finances.exe'))
try {
  await setUp(p)
  await ready()
  const before = await version()
  await p.engine('settings.set', { key: 'currency', value: 'CHF' })

  // A file that is not a program: it never runs, and nothing changes.
  const broken = join(out, folder ? 'broken.tar.gz' : 'broken.exe')
  if (folder) {
    mkdirSync(join(out, 'pack', 'ProductivityApp'), { recursive: true })
    writeFileSync(join(out, 'pack', 'ProductivityApp', 'ProductivityApp.exe'), 'not a program')
    execFileSync('C:/Windows/System32/tar.exe', ['-czf', broken, '-C', join(out, 'pack'), 'ProductivityApp'])
  } else writeFileSync(broken, 'not a program')
  updates.publish('98.0.0', { [system]: broken })
  await ask(); await dialog('available'); await answer('Update')
  const refused = await dialog('failed')
  check('a version that does not run: the app stays open and says so', refused.includes('The new version does not start on this computer') && (await version()) === before, refused.replace(/\s+/g, ' '))
  await answer('OK')

  // One that installs, then stops as it starts: the version before comes back, with its data.
  updates.publish('98.0.0', { [system]: packed })
  process.env.PRODUCTIVITYAPP_UPDATE_BREAKS = '1'
  await p.close(); await sleep(1500)
  p = await launch(exe, ['--offscreen', '--data-dir', data, '--size', '1440x920'], port)
  await ready(); await sleep(1500)
  if (!(await p.eval(`!!document.querySelector('[data-update-dialog]')`))) await ask()
  await dialog('available'); await answer('Update')
  await reopened()
  await p.waitFor(`document.body.innerText.includes('did not start')`, 15000, 'the message of the update that failed')
  check('a version that stops as it starts: the one before is back, with its data', (await version()) === before && (await p.engine('app.init')).settings.currency === 'CHF' && left().length === 0, left().join(', '))
  await p.shot(join(out, 'put-back.png'))
  delete process.env.PRODUCTIVITYAPP_UPDATE_BREAKS
  await p.close(); await sleep(1500)

  // The real update, from the menu to the new version open.
  p = await launch(exe, ['--offscreen', '--data-dir', data, '--size', '1440x920'], port)
  await ready(); await sleep(1500)
  if (!(await p.eval(`!!document.querySelector('[data-update-dialog]')`))) await ask()
  const proposed = await dialog('available')
  check('the pop-up gives the version in use and the new one', proposed.includes(before) && proposed.includes('98.0.0'), proposed.replace(/\s+/g, ' '))
  const started = Date.now()
  await answer('Update')
  await dialog('working', 5000).then(() => p.shot(join(out, 'updating.png'))).catch((e) => console.log('      (the installation was over before its picture: ' + e.message + ')'))
  await reopened()
  const after = await version()
  check('the app opened again in the new version, with its data', after !== before && (await p.engine('app.init')).settings.currency === 'CHF', `${before} to ${after}, ${Math.round((Date.now() - started) / 1000)} s`)
  await p.waitFor(`document.body.innerText.includes('Updated from version ${before} to ${after}')`, 10000, 'the message of the update')
  await p.shot(join(out, 'updated.png'))
  check('the program was replaced under its own name', folder ? readFileSync(join(app, 'mine.txt'), 'utf8') === 'kept by the person' : readFileSync(exe).equals(readFileSync(newBuild)))
  for (let i = 0; i < 60 && (existsSync(join(data, 'updates')) || left().length > 0); i++) await sleep(500)
  check('nothing is left of the update: no version before, no downloaded file', !existsSync(join(data, 'updates')) && left().length === 0, left().join(', '))
  const log = readFileSync(join(data, 'app.log'), 'utf8')
  check('the log tells the update', log.includes('Update.Installed') && log.includes('in place, starting it'))
} catch (e) {
  checks.push(false)
  console.error('ERROR', e.message)
  if (existsSync(join(data, 'updates', 'install.txt'))) console.error(readFileSync(join(data, 'updates', 'install.txt'), 'utf8'))
  try { await p.shot(join(out, 'error.png')) } catch { /* window gone */ }
} finally {
  await p.close()
  updates.close()
}
const bad = checks.filter((ok) => !ok).length
console.log(`\n${checks.length - bad}/${checks.length} checks passed`)
process.exit(bad ? 1 : 0)
