import { useEffect, useId, useRef, type FormEvent, type ReactNode } from 'react'
import { X } from 'lucide-react'
import { useDialogAccessibility } from '../../../components/dialogs/useDialogAccessibility'
import { ui } from '../../../design/ui'

type RentalDialogProps = {
  title: string
  // Next to the buttons, so that it is in sight when the button was just pressed.
  notice?: ReactNode
  submitLabel: string
  sendingLabel?: string
  isDanger?: boolean
  isSending: boolean
  isSubmitDisabled?: boolean
  onClose: () => void
  onSubmit: () => void
  children: ReactNode
}

/** The frame of the dialogs about rental requests: on a phone it fills the screen and only the form scrolls. */
export function RentalDialog({ title, notice, submitLabel, sendingLabel = 'Wird gesendet …', isDanger = false, isSending, isSubmitDisabled = false, onClose, onSubmit, children }: RentalDialogProps) {
  const titleId = useId()
  // Escape does not close it, because all entries would be gone.
  const { dialogRef, handleKeyDown } = useDialogAccessibility<HTMLElement>(onClose, true, { closeOnEscape: false })
  const submitRef = useRef<HTMLButtonElement>(null)

  // Sent with Enter from a field, which is locked now and would lose the focus.
  useEffect(() => {
    if (isSending) submitRef.current?.focus()
  }, [isSending])

  // "Erneut versuchen" goes with its message. The focus stays in the dialog.
  useEffect(() => {
    if (document.activeElement === document.body) dialogRef.current?.focus()
  })

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!isSending) onSubmit()
  }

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

        {/* The own messages name what is missing. Those of the browser follow its language. */}
        <form noValidate className="flex min-h-0 flex-1 flex-col" onSubmit={handleSubmit}>
          <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4 sm:px-6">
            {/* The answer belongs to what was sent, so nothing changes until it is there. */}
            <fieldset disabled={isSending} className="min-w-0">{children}</fieldset>
          </div>
          <div className="max-h-[60dvh] shrink-0 overflow-y-auto border-t border-slate-200 px-4 py-3 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:px-6">
            {notice}
            <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end sm:gap-3">
              <button type="button" onClick={onClose} className={ui.secondaryButton}>Abbrechen</button>
              {/* While sending only marked, so that the focus stays on it. */}
              <button
                ref={submitRef}
                type="submit"
                disabled={isSubmitDisabled}
                aria-disabled={isSending || undefined}
                className={`${isDanger ? ui.dangerButton : ui.primaryButton} aria-disabled:opacity-60`}
              >
                {isSending ? sendingLabel : submitLabel}
              </button>
            </div>
          </div>
        </form>
      </section>
    </div>
  )
}

export function RentalError({ children, onRetry }: { children: ReactNode; onRetry?: () => void }) {
  return (
    <div role="alert" className={`mb-3 flex flex-col items-start gap-3 rounded-xl border px-4 py-3 text-sm ${ui.danger}`}>
      <p>{children}</p>
      {onRetry ? <button type="button" onClick={onRetry} className={ui.secondaryButton}>Erneut versuchen</button> : null}
    </div>
  )
}
