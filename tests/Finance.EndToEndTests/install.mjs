// End-to-end check of the installation, off-screen and in a folder standing for the person's own: the file downloaded opens
// on the region's steps, installs the app, which opens with what was chosen; installed again over it, then uninstalled.
//
//   node tests/Finance.EndToEndTests/install.mjs <build> <output folder> [file|folder]
// A build made with -p:E2E=true: ProductivityApp.exe (file, as on Windows), or the folder of the portable build (folder: as
// the archive of Linux; the .app of macOS is copied in one piece the same way).
import { execFileSync } from 'node:child_process'
import { copyFileSync, cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { attach, launch, sleep } from '../Finance.AppDriver/cdp.mjs'
import { chooseIn, step } from '../Finance.AppDriver/setup.mjs'

const [build, given, kind = 'file'] = process.argv.slice(2)
if (!build || !given) { console.error('usage: install.mjs <build> <out> [file|folder]'); process.exit(2) }
const out = resolve(given)
const folder = kind === 'folder'
rmSync(out, { recursive: true, force: true })
mkdirSync(join(out, 'Downloads'), { recursive: true })
const checks = []
const check = (name, ok, detail = '') => { checks.push(!!ok); console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  — ' + detail : ''}`) }

const person = join(out, 'person')
const downloaded = folder ? join(out, 'Downloads', 'ProductivityApp', 'ProductivityApp.exe') : join(out, 'Downloads', 'ProductivityApp-1.0.0-windows-x64-setup.exe')
if (folder) { cpSync(build, join(out, 'Downloads', 'ProductivityApp'), { recursive: true }); writeFileSync(join(out, 'Downloads', 'ProductivityApp', 'productivityapp.png'), 'icon') } else {
  copyFileSync(build, downloaded)
  // As a browser marks what it downloads.
  writeFileSync(downloaded + ':Zone.Identifier', '[ZoneTransfer]\r\nZoneId=3\r\n')
}
const installed = folder ? join(person, 'UserProfile', '.local', 'opt', 'ProductivityApp', 'ProductivityApp.exe') : join(person, 'LocalApplicationData', 'Programs', 'ProductivityApp', 'ProductivityApp.exe')
const listed = folder ? join(person, 'LocalApplicationData', 'applications', 'productivityapp.desktop') : join(person, 'Programs', 'ProductivityApp.lnk')
Object.assign(process.env, { PRODUCTIVITYAPP_INSTALL_FOLDER: person, PRODUCTIVITYAPP_FIRST_LAUNCH_LOG: join(out, 'first-launch.txt'), PRODUCTIVITYAPP_UPDATE_AS_FOLDER: folder ? '1' : '' })
const registry = () => { try { return execFileSync('reg', ['query', 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\ProductivityApp.Test'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }) } catch { return null } }

let port = 9360
const setup = () => launch(downloaded, ['--offscreen', '--data-dir', join(out, 'data'), ...(folder ? ['--setup'] : [])], ++port)
const next = async (name) => { await p.click('[data-setup-next]'); await step(p, name) }
/** The installed app, opened by the installation once its window closed. */
const openedAfter = async () => { p = await attach(port, 60, p.target); await p.waitFor(`document.querySelector('nav') !== null`) }
const text = () => p.eval(`document.body.innerText`)
let p = await setup()
try {
  await step(p, 'Region')
  check('the downloaded file opens on the installation, not on the app', (await text()).includes('Install ProductivityApp') && await p.eval(`document.querySelector('nav') === null`))
  check('nothing is installed before the last step', !existsSync(installed) && !existsSync(listed))
  await p.click('[data-region-choice="FR"]')
  await p.shot(join(out, '1-region.png'))
  await next('Money')
  check('no bank is asked', !(await text()).toLowerCase().includes('your bank'))
  await p.shot(join(out, '2-money.png'))
  await next('Display')
  await chooseIn(p, 'hoursPerWeek', '39 hours')
  await p.shot(join(out, '3-display.png'))
  const started = Date.now()
  await p.click('[data-setup-finish]')
  await openedAfter()
  const now = (await p.engine('app.init')).settings
  check('the installed app opens by itself, with what was chosen', now.region === 'FR' && now.currency === 'EUR' && now.hoursPerWeek === '39' && now.setupDue === 'false', `${Math.round((Date.now() - started) / 1000)} s`)
  check('no bank was added: they come with the files imported', (await p.engine('banks.list')).length === 0)
  await p.shot(join(out, '4-app.png'))
  check('the app is in its place, and is the one running', existsSync(installed) && readFileSync(join(out, 'data', 'app.log'), 'utf8').includes(`exe: ${installed.replaceAll('\\', '\\\\')}`))
  const leadsTo = !existsSync(listed) ? 'nothing' : folder ? /^Exec="?([^"\n]+)/m.exec(readFileSync(listed, 'utf8'))[1]
    : execFileSync('powershell', ['-NoProfile', '-Command', `(New-Object -ComObject WScript.Shell).CreateShortcut('${listed}').TargetPath`], { encoding: 'utf8' }).trim()
  check('it is in the list of apps', leadsTo === installed, leadsTo)
  if (!folder) check('Windows can uninstall it, and does not take it for a file of the Internet', registry()?.includes('--uninstall') && !existsSync(installed + ':Zone.Identifier'))
  const place = readdirSync(resolve(installed, '..'))
  check('nothing else is left there', folder ? !place.some((f) => f.includes('.update-')) : place.join() === 'ProductivityApp.exe', folder ? '' : place.join())
  await p.engine('settings.set', { key: 'currency', value: 'CHF' })
  await p.close(); await sleep(1500)

  // The downloaded file opened again, over the installed app and its data; closed, then done.
  p = await setup()
  await step(p, 'Region')
  await p.clickText('Cancel').catch(() => {})
  await sleep(2500)
  check('Cancel closes it and leaves the installed app', p.child.exitCode === 0 && existsSync(installed) && existsSync(listed))
  p = await setup()
  await step(p, 'Region')
  check('opened again: the region in use is chosen', await p.eval(`document.querySelector('[data-region-choice="FR"]').getAttribute('aria-checked') === 'true'`))
  await next('Money'); await next('Display')
  await p.click('[data-setup-finish]')
  await openedAfter()
  check('installed over the one there: the settings are kept', (await p.engine('app.init')).settings.currency === 'CHF')
  check('no error in the page', p.consoleErrors.length === 0, p.consoleErrors.join(' | ').slice(0, 300))
  await p.close(); await sleep(1500)

  // Data from before the regions: what was in use is proposed, not the region's settings.
  const { DatabaseSync } = await import('node:sqlite')
  const db = new DatabaseSync(join(out, 'data', 'finances.db'))
  db.exec("DELETE FROM settings WHERE key = 'region'")
  db.close()
  p = await setup()
  await step(p, 'Region')
  await next('Money'); await next('Display')
  await p.click('[data-setup-finish]')
  await openedAfter()
  const kept = (await p.engine('app.init')).settings
  check('data from before the regions: installed with the settings in use', kept.currency === 'CHF' && kept.hoursPerWeek === '39' && kept.dateFormat === 'DD/MM/YYYY', kept.region)
  await p.close(); await sleep(1500)

  // The installed app opened from the list of apps.
  p = await launch(installed, ['--offscreen', '--data-dir', join(out, 'data')], ++port)
  await p.waitFor(`document.querySelector('nav, [data-setup-step]') !== null`)
  check('opened later: the app, without the steps', await p.eval(`document.querySelector('nav') !== null`))
  await p.close(); await sleep(1500)

  if (!folder) {
    execFileSync(installed, ['--uninstall'])
    for (let i = 0; i < 40 && existsSync(resolve(installed, '..')); i++) await sleep(500)
    check('uninstalled: the program, its shortcut and its entry are gone, the data stays', !existsSync(resolve(installed, '..')) && !existsSync(listed) && registry() === null && existsSync(join(out, 'data', 'finances.db')))
  }
} catch (e) {
  checks.push(false)
  console.error('ERROR', e.message)
  try { await p.shot(join(out, 'error.png')) } catch { /* window gone */ }
} finally {
  await p.close()
}
const bad = checks.filter((ok) => !ok).length
console.log(`\n${checks.length - bad}/${checks.length} checks passed`)
process.exit(bad ? 1 : 0)
