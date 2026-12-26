import { useEffect, useRef } from 'react'
import type { KeyboardEvent } from 'react'

// :disabled also finds the fields of a fieldset that is locked as a whole.
const focusableSelector = [
  'button:not(:disabled)',
  '[href]',
  'input:not(:disabled)',
  'select:not(:disabled)',
  'textarea:not(:disabled)',
  '[tabindex]:not([tabindex="-1"])',
].join(', ')

// Without what is only hidden, such as the fields of another tab: it cannot take the focus.
const findFocusable = (dialog: HTMLElement) =>
  Array.from(dialog.querySelectorAll<HTMLElement>(focusableSelector)).filter((element) => element.getClientRects().length > 0)

// In the order they were opened. Only the last one, which lies on top, holds the focus.
const openDialogs: HTMLElement[] = []

/**
 * Adds the keyboard behavior shared by every modal dialog in the application. A dialog with a form passes
 * closeOnEscape: false, so that a key pressed by mistake does not throw away what was entered.
 */
export function useDialogAccessibility<T extends HTMLElement = HTMLElement>(
  onClose: () => void,
  isOpen = true,
  { closeOnEscape = true }: { closeOnEscape?: boolean } = {},
) {
  const dialogRef = useRef<T>(null)

  useEffect(() => {
    if (!isOpen) return
    const previouslyFocused = document.activeElement instanceof HTMLElement
      ? document.activeElement
      : null
    const dialog = dialogRef.current
    const firstFocusable = dialog?.querySelector<HTMLElement>(focusableSelector)

    // Before it takes the focus, or the dialog below would take it back.
    if (dialog) openDialogs.push(dialog)
    // The first button of a question stands below its text. A question higher than the screen, as with large letters,
    // would open scrolled down to it.
    ;(firstFocusable ?? dialog)?.focus({ preventScroll: true })

    // Safari passes over buttons with the Tab key. From the last field it goes on to the bar of the browser and then
    // to what is behind the dialog, such as the page or the form that a question lies over.
    function bringBack({ target }: FocusEvent) {
      if (!dialog || openDialogs.at(-1) !== dialog || dialog.contains(target as Node)) return
      ;(findFocusable(dialog)[0] ?? dialog).focus()
    }
    document.addEventListener('focusin', bringBack)

    return () => {
      document.removeEventListener('focusin', bringBack)
      if (dialog) openDialogs.splice(openDialogs.lastIndexOf(dialog), 1)
      previouslyFocused?.focus()
    }
  }, [isOpen])

  function handleKeyDown(event: KeyboardEvent<HTMLElement>) {
    if (event.key === 'Escape' && closeOnEscape) {
      event.preventDefault()
      onClose()
      return
    }

    if (event.key !== 'Tab') return

    const dialog = dialogRef.current
    if (!dialog) return

    const focusable = findFocusable(dialog)
    if (focusable.length === 0) {
      event.preventDefault()
      dialog.focus()
      return
    }

    const first = focusable[0]
    const last = focusable[focusable.length - 1]
    // The dialog itself has the focus when the button that had it is gone.
    if (event.shiftKey && (document.activeElement === first || document.activeElement === dialog)) {
      event.preventDefault()
      last.focus()
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault()
      first.focus()
    }
  }

  return { dialogRef, handleKeyDown }
}
