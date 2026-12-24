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

    ;(firstFocusable ?? dialog)?.focus()

    return () => {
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

    // Without what is only hidden, such as the fields of another tab: it cannot take the focus.
    const focusable = Array.from(dialog.querySelectorAll<HTMLElement>(focusableSelector))
      .filter((element) => element.getClientRects().length > 0)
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
