import { useEffect, type RefObject } from 'react'

// See low-screen in index.css. Otherwise only the form scrolls, between a header and buttons that stay.
export const scrollsAsWhole = (dialog: Element) => getComputedStyle(dialog).overflowY !== 'hidden'

/**
 * On a very low screen a dialog scrolls as a whole (see DialogFrame), and the answer to a button may appear out of
 * sight. There it is scrolled into sight. A hint that appears while somebody fills in the form moves nothing.
 * When the phone is turned, the field being filled in comes back into sight too.
 */
export function useAnswerInSight(dialogRef: RefObject<HTMLElement | null>) {
  useEffect(() => {
    const dialog = dialogRef.current
    if (!dialog) return

    // Without the regions that wait for a message.
    const messages = () => Array.from(dialog.querySelectorAll('[role="alert"], [role="status"]')).filter((message) => message.textContent)
    // The texts at the time of the click; null while nobody waits for an answer.
    let before: Set<string | null> | null = null

    // After Enter, Safari scrolls back to the field when it draws the next frame. The answer comes after that.
    const afterNextFrame = (show: () => void) => requestAnimationFrame(() => requestAnimationFrame(show))
    function showAnswer(answer: Element | null | undefined) {
      if (dialog && scrollsAsWhole(dialog)) answer?.scrollIntoView({ block: 'nearest' })
    }

    // Enter in a field also clicks the button that sends the form. A tab only brings back what was there.
    function handleClick(event: MouseEvent) {
      const button = event.target instanceof Element ? event.target.closest('button') : null
      if (!button) return
      before = 'tab' in button.dataset ? null : new Set(messages().map((message) => message.textContent))
      if (button.type !== 'submit') return
      // The same mistake once more brings the same message, and nothing in the dialog changes.
      afterNextFrame(() => {
        if (before) showAnswer(button.form?.querySelector('[role="alert"]') ?? button.parentElement?.querySelector('[role="alert"]'))
      })
    }
    function handleInput() {
      before = null
    }
    const observer = new MutationObserver(() => {
      if (!before) return
      const shown = messages()
      const answer = shown.find((message) => !before?.has(message.textContent))
      if (!answer) {
        // What went away can come back, as the answer to another try.
        before = new Set(shown.map((message) => message.textContent))
        return
      }
      before = null
      afterNextFrame(() => showAnswer(answer))
    })

    let width = window.innerWidth
    let wasWhole = scrollsAsWhole(dialog)
    function handleResize() {
      if (!dialog || (window.innerWidth === width && scrollsAsWhole(dialog) === wasWhole)) return
      width = window.innerWidth
      wasWhole = scrollsAsWhole(dialog)
      const field = document.activeElement
      if (field?.matches('input, select, textarea') && dialog.contains(field)) field.scrollIntoView({ block: 'nearest' })
    }

    dialog.addEventListener('click', handleClick, true)
    dialog.addEventListener('input', handleInput)
    window.addEventListener('resize', handleResize)
    observer.observe(dialog, { childList: true, characterData: true, subtree: true })
    return () => {
      dialog.removeEventListener('click', handleClick, true)
      dialog.removeEventListener('input', handleInput)
      window.removeEventListener('resize', handleResize)
      observer.disconnect()
    }
  }, [dialogRef])
}
