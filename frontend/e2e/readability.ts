import { readFileSync } from 'node:fs'
import { createRequire } from 'node:module'

import AxeBuilder from '@axe-core/playwright'
import { expect, type Locator, type Page } from '@playwright/test'

// Checks of the acceptance of F20: text contrast of at least 4.5:1 and a base text of at least 16 px,
// plus the rules of WCAG 2.1 level A and AA that a browser can check by itself.

export const MIN_CONTRAST = 4.5
export const BASE_TEXT_PX = 16
// Secondary details such as badges and short labels may be smaller, but not below this.
export const MIN_DETAIL_TEXT_PX = 14

// WCAG allows 3:1 for large text; F20 asks 4.5:1 for every text. Short texts such as the number of a
// day are checked as well instead of being left as "needs review".
const axeSource = readFileSync(createRequire(import.meta.url).resolve('axe-core/axe.min.js'), 'utf8') + `
;axe.configure({ checks: [{ id: 'color-contrast', options: {
  ignoreUnicode: true, ignoreLength: true, ignorePseudo: false, boldValue: 700, boldTextPt: 14, largeTextPt: 18,
  contrastRatio: { normal: { expected: ${MIN_CONTRAST} }, large: { expected: ${MIN_CONTRAST} } },
  pseudoSizeThreshold: 0.25, shadowOutlineEmMax: 0.2, textStrokeEmMin: 0.03,
} }] });`

const WCAG_21_AA = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']

// A button that fades back in has less contrast until it is done. Animations without an end, such as the
// spinning circle while something loads, are not waited for.
function waitForTransitions(page: Page) {
  return page.evaluate(async () => {
    const running = document.getAnimations()
      .filter(animation => animation.playState === 'running' && Number.isFinite(animation.effect?.getComputedTiming().endTime))
    // Also done when an element disappears before its transition ends.
    await Promise.allSettled(running.map(animation => animation.finished))
  })
}

// Text of several lines in a dialog lies over different parts of the page behind it, and axe takes that for text that
// is covered. So while a dialog is open, everything behind the top one is hidden: it is checked before that one opens.
const ONLY_THE_DIALOG = `
  body:has([data-top-dialog]) * { visibility: hidden !important; transition: none !important }
  body [data-top-dialog], body [data-top-dialog] * { visibility: visible !important }`

function markTopDialog(page: Page, on: boolean) {
  return page.evaluate(marked => [...document.querySelectorAll('[aria-modal="true"]')].at(-1)?.toggleAttribute('data-top-dialog', marked), on)
}

// Whether something else lies over a part of the field right now.
function isPartlyCovered(field: Locator) {
  return field.evaluate(element => {
    const { left, right, top, bottom } = element.getBoundingClientRect()
    return [left + 1, (left + right) / 2, right - 1].some(x => [top + 1, (top + bottom) / 2, bottom - 1].some(y => {
      const upper = document.elementFromPoint(x, y)
      return upper !== null && !upper.contains(element)
    }))
  })
}

// Every violation as one line with the element and what axe found, so that the test output says what to fix.
export async function findAccessibilityProblems(page: Page) {
  await waitForTransitions(page)
  await markTopDialog(page, true)
  const style = await page.addStyleTag({ content: ONLY_THE_DIALOG })
  const results = await new AxeBuilder({ page, axeSource }).withTags(WCAG_21_AA).analyze()
  await style.evaluate(element => (element as HTMLElement).remove())
  await markTopDialog(page, false)
  const problems: string[] = []
  for (const violation of results.violations) {
    for (const node of violation.nodes) {
      const detail = [...node.any, ...node.all, ...node.none].map(check => check.message).join(' ')
      problems.push(`${violation.id}: ${node.target.join(' ')}: ${detail}`)
    }
  }
  // Contrast that axe cannot decide, e.g. text on a gradient, is a problem too: nobody would check it.
  // Only text that lies under another element right now, such as a list scrolled under the bar of a
  // dialog, is left out: it is checked where it is not covered.
  const covered = ['bgOverlap', 'elmPartiallyObscured', 'elmPartiallyObscuring']
  for (const item of results.incomplete.filter(entry => entry.id === 'color-contrast')) {
    for (const node of item.nodes) {
      const found = node.any.map(check => check.data as { messageKey?: string; bgColor?: string } | null)
      if (found.some(data => covered.includes(data?.messageKey ?? ''))) continue
      // For an empty field axe only says that it is empty. With a known background its contrast is too low.
      if (found.some(data => data?.messageKey === 'emptyValue' && !data.bgColor) && await isPartlyCovered(page.locator(String(node.target[0])))) continue
      problems.push(`color-contrast (not decidable): ${node.target.join(' ')}: ${node.any.map(check => check.message).join(' ')}`)
    }
  }
  return problems
}

// Font size of the document and how many visible characters each size carries.
export function measureText(page: Page) {
  return page.evaluate(() => {
    const characters: Record<number, number> = {}
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const text = (node.textContent ?? '').replace(/\s+/g, '')
      const element = node.parentElement
      if (!text || !element || !element.checkVisibility({ visibilityProperty: true })) continue
      const rect = element.getBoundingClientRect()
      // Screen reader texts are clipped to one pixel.
      if (rect.width <= 1 || rect.height <= 1) continue
      const size = parseFloat(getComputedStyle(element).fontSize)
      characters[size] = (characters[size] ?? 0) + text.length
    }
    // What a user types reads in the size of the field.
    for (const field of document.querySelectorAll<HTMLElement>('input:not([type=checkbox]):not([type=radio]):not([type=hidden]), select, textarea')) {
      if (!field.checkVisibility({ visibilityProperty: true })) continue
      const size = parseFloat(getComputedStyle(field).fontSize)
      characters[size] = (characters[size] ?? 0) + 10
    }
    return {
      root: parseFloat(getComputedStyle(document.documentElement).fontSize),
      body: parseFloat(getComputedStyle(document.body).fontSize),
      characters,
    }
  })
}

// Problems with the text sizes: the document and most of the visible text below 16 px, details below 14 px.
export function findTextSizeProblems({ root, body, characters }: Awaited<ReturnType<typeof measureText>>) {
  const problems: string[] = []
  if (root < BASE_TEXT_PX) problems.push(`document font is ${root} px`)
  if (body < BASE_TEXT_PX) problems.push(`body font is ${body} px`)
  const sizes = Object.entries(characters).map(([size, count]) => [Number(size), count] as const)
  const total = sizes.reduce((sum, [, count]) => sum + count, 0)
  const base = sizes.filter(([size]) => size >= BASE_TEXT_PX - 0.01).reduce((sum, [, count]) => sum + count, 0)
  if (total > 0 && base * 2 < total) {
    problems.push(`only ${Math.round((100 * base) / total)} % of the text is at least ${BASE_TEXT_PX} px: ${JSON.stringify(characters)}`)
  }
  for (const [size, count] of sizes) {
    if (size < MIN_DETAIL_TEXT_PX - 0.01) problems.push(`${count} characters in ${size} px`)
  }
  return problems
}

export function scrollAreas(page: Page) {
  return page.locator('[role="dialog"] .overflow-y-auto')
}

// axe leaves out text that is scrolled out of sight inside a dialog, without listing it as undecided. So
// every dialog is checked again at each step from its top to its end.
async function findProblemsWhileScrolling(page: Page, areas: Locator) {
  const found = new Set(await findAccessibilityProblems(page))
  for (const area of await areas.all()) {
    const { height, total } = await area.evaluate(element => ({ height: element.clientHeight, total: element.scrollHeight }))
    for (let top = height * 0.8; top < total - height * 0.2; top += height * 0.8) {
      await area.evaluate((element, y) => { element.scrollTop = y }, top)
      for (const problem of await findAccessibilityProblems(page)) found.add(problem)
    }
    await area.evaluate(element => { element.scrollTop = 0 })
  }
  return [...found]
}

// Soft, so that one run lists every problem of the view.
export async function expectReadable(page: Page, areas = scrollAreas(page)) {
  expect.soft(await findProblemsWhileScrolling(page, areas), `contrast at least ${MIN_CONTRAST}:1 and WCAG 2.1 AA`).toEqual([])
  expect.soft(findTextSizeProblems(await measureText(page)), `base text at least ${BASE_TEXT_PX} px`).toEqual([])
}
