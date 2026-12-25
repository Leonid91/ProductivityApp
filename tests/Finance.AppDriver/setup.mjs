// The installation steps the app shows on a new data folder, done as a person does them.
import { sleep } from './cdp.mjs'

/** One of the values of a step's list, by what it shows. */
export async function chooseIn(p, field, label) {
  await p.mouseClick(`.MuiInputBase-root:has([data-setup="${field}"]) [role=combobox]`)
  await p.clickText(label, { selector: '[role=option]' })
  await p.waitFor(`document.querySelector('[role=listbox]') === null`, 5000, 'list closed')
}

export const step = (p, name) => p.waitFor(`document.querySelector('[data-setup-step="${name}"]') !== null`, 20000, 'the step ' + name)

/** Waits for the app: its steps on a new data folder, else its menu. True when the steps are shown. */
export async function opened(p) {
  await p.waitFor(`document.querySelector('nav, [data-setup-step]') !== null`)
  return p.eval(`document.querySelector('[data-setup-step]') !== null`)
}

/** Goes through the steps if they are shown, keeping what the region proposes; dates: the date format to choose instead, as the list shows it. */
export async function setUp(p, { region = 'CA', dates } = {}) {
  if (!(await opened(p))) return
  await p.click(`[data-region-choice="${region}"]`)
  await p.click('[data-setup-next]')
  await step(p, 'Money')
  await p.click('[data-setup-next]')
  await step(p, 'Display')
  if (dates) await chooseIn(p, 'dateFormat', dates)
  await p.click('[data-setup-finish]')
  await p.waitFor(`document.querySelector('nav') !== null`, 20000, 'the menu')
  await sleep(200)
}
