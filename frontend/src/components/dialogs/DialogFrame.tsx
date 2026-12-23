import { useEffect, useId, type ReactNode } from 'react'
import { X } from 'lucide-react'
import { useDialogAccessibility } from './useDialogAccessibility'

/**
 * The frame of a dialog with a form: on a phone it fills the screen, and only a part of its content scrolls.
 * Escape does not close it, because all entries would be gone.
 */
export function DialogFrame({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  const titleId = useId()
  const { dialogRef, handleKeyDown } = useDialogAccessibility<HTMLElement>(onClose, true, { closeOnEscape: false })

  // A button that goes away with its message, such as "Erneut versuchen", takes the focus along. It stays in the dialog.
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
        className="flex max-h-[calc(100dvh-1rem)] w-full max-w-2xl flex-col overflow-hidden rounded-2xl bg-white shadow-xl sm:max-h-[calc(100dvh-2rem)]"
      >
        <div className="flex shrink-0 items-center justify-between gap-3 border-b border-slate-200 px-4 py-3 sm:px-6">
          <h2 id={titleId} className="min-w-0 break-words text-xl font-bold text-slate-800">{title}</h2>
          <button
            type="button"
            onClick={onClose}
            className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-xl text-slate-500 transition hover:bg-slate-100"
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
