import { expect, type Page } from '@playwright/test'

// Checks of the acceptance of F15: nothing cut off and no horizontal scrolling, controls at least
// 44 x 44 px, text readable. Each returns the elements that fail, described for the test output.

export const MIN_TARGET_PX = 44
export const MIN_TEXT_PX = 12

// Elements that leave the viewport sideways, and containers that scroll sideways. The dashboard hides
// horizontal overflow, so content beyond the edge would be cut off without any scrollbar.
export function findHorizontalOverflow(page: Page, { exceptTables = false } = {}) {
  return page.evaluate(exceptTables => {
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
    const tableBoxes = [...document.querySelectorAll('table')].filter(table => table.checkVisibility()).map(table => table.parentElement!).filter(box => ['auto', 'scroll'].includes(getComputedStyle(box).overflowX))
    for (const element of document.body.querySelectorAll('*')) {
      if (!element.checkVisibility({ visibilityProperty: true })) continue
      // A table with many columns scrolls in its own box.
      if (exceptTables && tableBoxes.some(box => box.contains(element))) continue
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
  }, exceptTables)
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
export function findSqueezedText(page: Page, letters = 4) {
  return page.evaluate(letters => {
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
      if (rect.width < size * letters && rect.height >= lineHeight * 3) {
        problems.add(`"${text.slice(0, 30)}" in ${Math.round(rect.width)} px width`)
      }
    }
    return [...problems]
  }, letters)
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

// A word wider than its box, which then lies over what stands beside it.
export function findTextBeyondItsBox(page: Page) {
  return page.evaluate(() => {
    const problems = new Set<string>()
    for (const element of document.body.querySelectorAll<HTMLElement>('*')) {
      if (!element.checkVisibility({ visibilityProperty: true }) || getComputedStyle(element).overflowX !== 'visible') continue
      const text = [...element.childNodes].filter(node => node.nodeType === Node.TEXT_NODE).map(node => node.textContent).join(' ').trim()
      if (text && element.clientWidth > 1 && element.scrollWidth > element.clientWidth + 1) problems.add(`"${text.slice(0, 30)}" is ${element.scrollWidth} px wide in ${element.clientWidth} px`)
    }
    return [...problems]
  })
}

// A button, field or badge that sticks out of the card or section around it. It is still on the screen then, so
// findHorizontalOverflow does not see it.
export function findOutsideOfCard(page: Page) {
  return page.evaluate(() => {
    const problems = new Set<string>()
    for (const card of document.body.querySelectorAll<HTMLElement>('article, section, fieldset, li, [role=dialog]')) {
      const style = getComputedStyle(card)
      if (!card.checkVisibility({ visibilityProperty: true }) || !parseFloat(style.borderRightWidth) && style.boxShadow === 'none') continue
      const right = card.getBoundingClientRect().right
      for (const element of card.querySelectorAll<HTMLElement>('button, a, input, select, textarea, span, dt, dd, p')) {
        let box = element.parentElement
        while (box && box !== card && !['auto', 'scroll', 'hidden'].includes(getComputedStyle(box).overflowX)) box = box.parentElement
        const rect = element.getBoundingClientRect()
        if (box === card && element.checkVisibility({ visibilityProperty: true }) && rect.width > 1 && rect.right > right + 1) {
          problems.add(`"${(element.textContent ?? '').trim().slice(0, 30)}" sticks out of its card by ${Math.round(rect.right - right)} px`)
        }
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

// The font size that is set in the browser. Unlike a style on the page it also moves the breakpoints, which are in rem.
export async function setBrowserFontSize(page: Page, percent: number) {
  const session = await page.context().newCDPSession(page)
  await session.send('Page.enable')
  await session.send('Page.setFontSizes', { fontSizes: { standard: percent * 0.16, fixed: percent * 0.16 } })
}

// Controls of the page, or of the dialog on top of it, that a finger cannot get to. A box with hidden overflow can be
// scrolled by the browser, but not by a finger, so only boxes that show their scrolling are used here.
export function findOutOfReach(page: Page) {
  return page.evaluate(() => {
    const isVisible = (element: Element) => element.checkVisibility({ visibilityProperty: true })
    const root = [...document.querySelectorAll<HTMLElement>('[role="dialog"]')].filter(isVisible).at(-1) ?? document.body
    const scrolls = (box: Element, direction: 'overflowX' | 'overflowY') => ['auto', 'scroll'].includes(getComputedStyle(box)[direction])
    const isPage = (box: Element) => box === document.scrollingElement
    const boxesOf = (element: Element) => {
      const boxes: Element[] = []
      for (let box = element.parentElement; box; box = box.parentElement) {
        if (scrolls(box, 'overflowY') || scrolls(box, 'overflowX') || (isPage(box) && root === document.body)) boxes.push(box)
      }
      return boxes
    }
    const problems: string[] = []
    const positions = [...document.querySelectorAll('*')].filter(box => box.scrollTop || box.scrollLeft).map(box => [box, box.scrollTop, box.scrollLeft] as const)
    for (const control of root.querySelectorAll<HTMLElement>('button, input:not([type=hidden]), select, textarea, a[href]')) {
      if (!isVisible(control)) continue
      const target = control instanceof HTMLInputElement && ['checkbox', 'radio'].includes(control.type) ? control.closest('label') ?? control : control
      if (target.getBoundingClientRect().width < 5) continue
      const name = (control.getAttribute('aria-label') ?? (target.textContent || (control as HTMLInputElement).labels?.[0]?.textContent) ?? '').trim().replace(/\s+/g, ' ').slice(0, 40)
      let problem = ''
      // In the middle of its box, or further up or down where something floats over the middle.
      for (const part of [0.5, 0.25, 0.75]) {
        // Whatever was scrolled without a finger is put back first.
        for (let box = control.parentElement; box; box = box.parentElement) if (!isPage(box)) box.scrollTop = box.scrollLeft = 0
        for (const box of boxesOf(control)) {
          const [own, around] = [target.getBoundingClientRect(), isPage(box) ? { top: 0, height: innerHeight, left: 0, width: innerWidth } : box.getBoundingClientRect()]
          box.scrollBy({ top: own.top + own.height / 2 - around.top - around.height * part, behavior: 'instant' })
          if (scrolls(box, 'overflowX')) box.scrollBy({ left: own.left + own.width / 2 - around.left - around.width / 2, behavior: 'instant' })
        }
        const { x, y, width, height } = target.getBoundingClientRect()
        const [middleX, middleY] = [x + width / 2, y + height / 2]
        const onTop = document.elementFromPoint(middleX, middleY)
        if (target.contains(onTop)) { problem = ''; break }
        problem ||= onTop
          ? `"${name}" is behind <${onTop.tagName.toLowerCase()}> ${(onTop.textContent ?? '').trim().slice(0, 30)}`
          : `"${name}" is off the screen at ${Math.round(middleX)}, ${Math.round(middleY)}`
      }
      if (problem) problems.push(problem)
    }
    // Hardly more than a field with its name: nobody finds the way through a form there.
    const least = 5 * parseFloat(getComputedStyle(document.documentElement).fontSize)
    for (const box of root.querySelectorAll<HTMLElement>('*')) {
      if (box.tagName !== 'TEXTAREA' && isVisible(box) && scrolls(box, 'overflowY') && box.scrollHeight > box.clientHeight + 4 && box.clientHeight < least) {
        problems.push(`only ${box.clientHeight} px to scroll "${(box.textContent ?? '').trim().slice(0, 30)}"`)
      }
    }
    for (const box of document.querySelectorAll('*')) if (box.scrollTop || box.scrollLeft) box.scrollTop = box.scrollLeft = 0
    for (const [box, top, left] of positions) Object.assign(box, { scrollTop: top, scrollLeft: left })
    return problems
  })
}

// Letters are wider on some systems, and not every browser knows where a German word can be split.
export async function widenLetters(page: Page) {
  await page.addInitScript(() => document.addEventListener('DOMContentLoaded', () => {
    document.head.append(Object.assign(document.createElement('style'), {
      textContent: '* { font-family: Verdana, "DejaVu Sans", sans-serif !important; hyphens: manual !important }',
    }))
  }))
}
