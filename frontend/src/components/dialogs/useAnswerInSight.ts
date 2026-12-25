import { useEffect, type RefObject } from 'react'

/**
 * On a very low screen a dialog scrolls as a whole (see DialogFrame), and the answer to a button may appear out of
 * sight. There it is scrolled into sight. A hint that appears while somebody fills in the form moves nothing.
 */
export function useAnswerInSight(dialogRef: RefObject<HTMLElement | null>) {
  useEffect(() => {
    const dialog = dialogRef.current
    if (!dialog) return

    const messages = () => Array.from(dialog.querySelectorAll('[role="alert"], [role="status"]'))
    // The texts at the time of the click; null while nobody waits for an answer.
    let before: Set<string | null> | null = null

    // Enter in a field also clicks the button that sends the form.
    function handleClick(event: MouseEvent) {
      if (event.target instanceof Element && event.target.closest('button')) before = new Set(messages().map((message) => message.textContent))
    }
    function handleInput() {
      before = null
    }
    const observer = new MutationObserver(() => {
      const answer = before && messages().find((message) => !before?.has(message.textContent))
      if (!answer) return
      before = null
      if (!window.matchMedia('(max-height: 20rem)').matches) return
      // After Enter, Safari scrolls back to the field when it draws the next frame. The answer comes after that.
      requestAnimationFrame(() => requestAnimationFrame(() => answer.scrollIntoView({ block: 'nearest' })))
    })

    dialog.addEventListener('click', handleClick, true)
    dialog.addEventListener('input', handleInput)
    observer.observe(dialog, { childList: true, characterData: true, subtree: true })
    return () => {
      dialog.removeEventListener('click', handleClick, true)
      dialog.removeEventListener('input', handleInput)
      observer.disconnect()
    }
  }, [dialogRef])
}
