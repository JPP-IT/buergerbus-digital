import { useEffect, useRef, type FormEvent, type ReactNode } from 'react'
import { DialogFrame } from '../../../components/dialogs/DialogFrame'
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

/** The dialogs with a form that scrolls above its buttons, such as those about rental requests. */
export function RentalDialog({ title, notice, submitLabel, sendingLabel = 'Wird gesendet …', isDanger = false, isSending, isSubmitDisabled = false, onClose, onSubmit, children }: RentalDialogProps) {
  const submitRef = useRef<HTMLButtonElement>(null)

  // Sent with Enter from a field, which is locked now and would lose the focus.
  useEffect(() => {
    if (isSending) submitRef.current?.focus()
  }, [isSending])

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!isSending) onSubmit()
  }

  return (
    <DialogFrame title={title} isBusy={isSending} onClose={onClose}>
      {/* The own messages name what is missing. Those of the browser follow its language. */}
      <form noValidate className="flex min-h-0 flex-1 flex-col" onSubmit={handleSubmit}>
        <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4 sm:px-6">
          {/* The answer belongs to what was sent, so nothing changes until it is there. */}
          <fieldset disabled={isSending} className="min-w-0">{children}</fieldset>
        </div>
        <div className="max-h-[60dvh] low-screen:max-h-none shrink-0 overflow-y-auto border-t border-slate-200 px-4 py-3 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:px-6">
          {notice}
          <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end sm:gap-3">
            <button type="button" onClick={onClose} disabled={isSending} className={ui.secondaryButton}>Abbrechen</button>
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
    </DialogFrame>
  )
}

export function RentalError({ children, onRetry }: { children: ReactNode; onRetry?: () => void }) {
  return (
    <div role="alert" className={`mb-3 flex flex-col items-start gap-3 rounded-xl border px-4 py-3 text-sm narrow:px-2 ${ui.danger}`}>
      <p className="max-w-full break-words narrow:hyphens-auto">{children}</p>
      {onRetry ? <button type="button" onClick={onRetry} className={`narrow:px-1 ${ui.secondaryButton}`}>Erneut versuchen</button> : null}
    </div>
  )
}
