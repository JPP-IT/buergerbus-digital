import { expect, type Page } from '@playwright/test'

// Checks of the acceptance of F15: nothing cut off and no horizontal scrolling, controls at least
// 44 x 44 px, text readable. Each returns the elements that fail, described for the test output.

export const MIN_TARGET_PX = 44
export const MIN_TEXT_PX = 12

// Elements that leave the viewport sideways, and containers that scroll sideways. The dashboard hides
// horizontal overflow, so content beyond the edge would be cut off without any scrollbar.
export function findHorizontalOverflow(page: Page) {
  return page.evaluate(() => {
    const describe = (element: Element) => {
      const text = (element.textContent ?? '').trim().replace(/\s+/g, ' ').slice(0, 40)
      const label = element.getAttribute('aria-label')
      return `<${element.tagName.toLowerCase()}> ${label ?? text}`.trim()
    }
    const width = document.documentElement.clientWidth
    const problems: string[] = []
    if (document.documentElement.scrollWidth > width) {
      problems.push(`page is ${document.documentElement.scrollWidth} px wide, viewport ${width} px`)
    }
    for (const element of document.body.querySelectorAll('*')) {
      if (!element.checkVisibility({ visibilityProperty: true })) continue
      const rect = element.getBoundingClientRect()
      if (rect.width === 0 || rect.height === 0) continue
      const style = getComputedStyle(element)
      if (rect.left < -1 || rect.right > width + 1) {
        problems.push(`${describe(element)} reaches from ${Math.round(rect.left)} to ${Math.round(rect.right)} px`)
      } else if (['auto', 'scroll'].includes(style.overflowX) && element.scrollWidth > element.clientWidth + 1) {
        problems.push(`${describe(element)} scrolls sideways (${element.scrollWidth} > ${element.clientWidth} px)`)
      }
    }
    return problems
  })
}

// Controls smaller than 44 x 44 px. A checkbox or radio button counts with its label, which takes the tap.
// Locked controls count only withDisabled, for those that are locked until something is chosen.
export function findSmallTargets(page: Page, { minimum = MIN_TARGET_PX, withDisabled = false } = {}) {
  return page.evaluate(({ minimum, withDisabled }) => {
    const selector = 'a[href], button, input:not([type=hidden]), select, textarea, summary, [role=button], [role=tab], [role=switch]'
    const problems: string[] = []
    // Safari on a Mac makes a select with a border 23 px high, whatever its min-height and padding are. Only height counts.
    const ownHeightOf = (select: HTMLSelectElement) => {
      const { minHeight, paddingBlock } = select.style
      Object.assign(select.style, { minHeight: '0', paddingBlock: '0' })
      const { height } = select.getBoundingClientRect()
      Object.assign(select.style, { minHeight, paddingBlock })
      return height
    }
    for (const element of document.body.querySelectorAll<HTMLElement>(selector)) {
      if (!element.checkVisibility({ visibilityProperty: true })) continue
      if (!withDisabled && (element as HTMLButtonElement).disabled) continue
      const isToggle = element instanceof HTMLInputElement && ['checkbox', 'radio'].includes(element.type)
      const target = (isToggle ? element.closest('label') : null) ?? element
      const rect = target.getBoundingClientRect()
      if (rect.width === 0 || rect.height === 0) continue
      const height = element instanceof HTMLSelectElement ? ownHeightOf(element) : rect.height
      if (rect.width < minimum - 0.5 || height < minimum - 0.5) {
        // Some fields have their label only beside them.
        const label = (element as HTMLInputElement).labels?.[0] ?? (element.previousElementSibling instanceof HTMLLabelElement ? element.previousElementSibling : target)
        const name = element.getAttribute('aria-label') ?? ((label.textContent ?? '').trim().replace(/\s+/g, ' ').slice(0, 40) || (element.getAttribute('placeholder') ?? element.getAttribute('type')))
        problems.push(`<${element.tagName.toLowerCase()}> ${name}: ${Math.round(rect.width)} x ${Math.round(height)} px`)
      }
    }
    return problems
  }, { minimum, withDisabled })
}

// Fields that a screen reader cannot name. A placeholder does not count: it is gone as soon as something is typed.
export function findFieldsWithoutName(page: Page) {
  return page.evaluate(() => {
    const problems: string[] = []
    for (const field of document.body.querySelectorAll<HTMLInputElement>('input:not([type=hidden]), select, textarea')) {
      if (!field.checkVisibility({ visibilityProperty: true })) continue
      const labelIds = (field.getAttribute('aria-labelledby') ?? '').split(' ').filter(Boolean)
      const texts = [...(field.labels ?? []), ...labelIds.map(id => document.getElementById(id))].map(label => label?.textContent)
      if ([...texts, field.getAttribute('aria-label'), field.title].some(text => text?.trim())) continue
      const beside = field.previousElementSibling?.textContent || field.placeholder || field.closest('td, dd')?.previousElementSibling?.textContent
      problems.push(`<${field.tagName.toLowerCase()}> ${(beside ?? '').trim().slice(0, 40)}`)
    }
    return problems
  })
}

// Visible text below 12 px; the calendar still marks rides with coloured dots, which carry no text.
export function findSmallText(page: Page, minimum = MIN_TEXT_PX) {
  return page.evaluate((minimum) => {
    const problems = new Set<string>()
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const text = (node.textContent ?? '').trim()
      const element = node.parentElement
      if (!text || !element || !element.checkVisibility({ visibilityProperty: true })) continue
      const rect = element.getBoundingClientRect()
      // Screen reader texts are clipped to one pixel.
      if (rect.width <= 1 || rect.height <= 1) continue
      const size = parseFloat(getComputedStyle(element).fontSize)
      if (size < minimum - 0.01) problems.add(`"${text.slice(0, 30)}" in ${size} px`)
    }
    return [...problems]
  }, minimum)
}

// Text squeezed into a column of a few letters, which breaks it letter by letter. Nothing overflows
// then, so findHorizontalOverflow does not see it.
export function findSqueezedText(page: Page) {
  return page.evaluate(() => {
    const problems = new Set<string>()
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const text = (node.textContent ?? '').trim()
      const element = node.parentElement
      if (text.length < 6 || !element || !element.checkVisibility({ visibilityProperty: true })) continue
      const rect = element.getBoundingClientRect()
      // Screen reader texts are clipped to one pixel.
      if (rect.height <= 1) continue
      const style = getComputedStyle(element)
      const size = parseFloat(style.fontSize)
      const lineHeight = parseFloat(style.lineHeight) || size * 1.2
      // A short word in large type is narrow too, but stays on one line.
      if (rect.width < size * 4 && rect.height >= lineHeight * 3) {
        problems.add(`"${text.slice(0, 30)}" in ${Math.round(rect.width)} px width`)
      }
    }
    return [...problems]
  })
}

// Text that its box cuts off: the box hides what does not fit, or shortens it with "…". Nothing leaves the
// viewport then, so findHorizontalOverflow does not see it. Long titles may be shortened on purpose; their
// element carries data-may-truncate.
export function findClippedText(page: Page) {
  return page.evaluate(() => {
    const problems = new Set<string>()
    for (const element of document.body.querySelectorAll<HTMLElement>('*')) {
      if (!element.checkVisibility({ visibilityProperty: true })) continue
      if (element.hasAttribute('data-may-truncate') || ['INPUT', 'SELECT', 'TEXTAREA'].includes(element.tagName)) continue
      const text = (element.textContent ?? '').trim().replace(/\s+/g, ' ')
      if (!text) continue
      const rect = element.getBoundingClientRect()
      // Screen reader texts are clipped to one pixel.
      if (rect.width <= 1 || rect.height <= 1) continue
      const style = getComputedStyle(element)
      const clipsX = ['hidden', 'clip'].includes(style.overflowX)
      const clipsY = ['hidden', 'clip'].includes(style.overflowY)
      if ((clipsX && element.scrollWidth > element.clientWidth + 1) || (clipsY && element.scrollHeight > element.clientHeight + 1)) {
        problems.add(`<${element.tagName.toLowerCase()}> "${text.slice(0, 30)}" is cut off: ${element.scrollWidth} x ${element.scrollHeight} px in ${element.clientWidth} x ${element.clientHeight} px`)
      }
    }
    return [...problems]
  })
}

// Soft, so that one run lists every problem of the view.
export async function expectMobileLayout(page: Page) {
  expect.soft(await findHorizontalOverflow(page), 'nothing cut off, no horizontal scrolling').toEqual([])
  expect.soft(await findClippedText(page), 'no text cut off by its box').toEqual([])
  expect.soft(await findSqueezedText(page), 'no text squeezed into a narrow column').toEqual([])
  expect.soft(await findSmallTargets(page), 'controls at least 44 x 44 px').toEqual([])
  expect.soft(await findSmallText(page), 'text at least 12 px').toEqual([])
}
