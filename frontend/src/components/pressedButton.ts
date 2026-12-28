// The button or box pressed last, as long as nothing else has been used since. Whoever goes on typing, or opens another
// page, waits for no answer any more.
let pressed: { control: Element; page: string } | null = null

export const pressedButton = () => (pressed?.page === window.location.pathname ? pressed.control : null)

// The answer comes on another page, which the application opens by itself.
export function answerOnPage(page: string) {
  if (pressed) pressed = { ...pressed, page }
}

const isBox = (control: Element) => control.matches('input[type="checkbox"], input[type="radio"]')

document.addEventListener('click', ({ target }) => {
  const control = target instanceof Element ? target.closest('a, button, input, select, textarea') : null
  // A tap on a text, or scrolling with the finger, changes nothing.
  if (!control) return
  // A tab of a dialog only brings back what was there.
  const isPress = isBox(control) || (control.matches('button') && !control.hasAttribute('data-tab'))
  pressed = isPress ? { control, page: window.location.pathname } : null
}, true)
document.addEventListener('input', ({ target }) => {
  if (target instanceof Element && !isBox(target)) pressed = null
}, true)
document.addEventListener('keydown', ({ key }) => {
  if (key === 'Tab') pressed = null
}, true)
