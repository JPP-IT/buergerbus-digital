import { useEffect, useId, type ReactNode } from 'react'
import { X } from 'lucide-react'
import { useDialogAccessibility } from './useDialogAccessibility'
import { useAnswerInSight } from './useAnswerInSight'

type DialogFrameProps = {
  title: string
  // Class of the greatest width.
  width?: string
  // Being saved: a refusal could not be told any more once the dialog is closed. Its own "Abbrechen" waits as well.
  isBusy?: boolean
  onClose: () => void
  children: ReactNode
}

/**
 * The frame of a dialog with a form: on a phone it fills the screen, and only a part of its content scrolls.
 * On a very low screen, such as one that is zoomed in to 300 % or a phone with very large letters, header and buttons
 * would leave no room for that part, so there the dialog scrolls as a whole, and nothing in it by itself: the wheel
 * would stay in that part.
 * Escape does not close it, because all entries would be gone.
 */
export function DialogFrame({ title, width = 'max-w-2xl', isBusy = false, onClose, children }: DialogFrameProps) {
  const titleId = useId()
  const { dialogRef, handleKeyDown } = useDialogAccessibility<HTMLElement>(onClose, true, { closeOnEscape: false })

  useAnswerInSight(dialogRef)

  // A button such as "Erneut versuchen" goes with its message. The focus stays in the dialog.
  useEffect(() => {
    if (document.activeElement === document.body) dialogRef.current?.focus()
  })

  return (
    <div className="fixed inset-0 z-40 flex items-center justify-center bg-slate-900/50 p-2 backdrop-blur-sm sm:p-4">
      <section
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        tabIndex={-1}
        onKeyDown={handleKeyDown}
        className={`flex max-h-[calc(100dvh-1rem)] w-full ${width} flex-col overflow-hidden rounded-2xl bg-white shadow-xl sm:max-h-[calc(100dvh-2rem)] low-screen:block low-screen:overflow-y-auto`}
      >
        <div className="flex shrink-0 items-center justify-between gap-3 border-b border-slate-200 px-4 py-3 sm:px-6">
          <h2 id={titleId} className="min-w-0 break-words text-xl font-bold text-slate-800">{title}</h2>
          <button
            type="button"
            onClick={onClose}
            disabled={isBusy}
            className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-xl text-slate-500 transition hover:bg-slate-100 disabled:opacity-50"
            aria-label="Dialog schließen"
          >
            <X className="h-5 w-5" aria-hidden="true" />
          </button>
        </div>
        {children}
      </section>
    </div>
  )
}
