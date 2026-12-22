import type { FormEvent, ReactNode } from 'react'
import { DialogFrame } from '../../../components/dialogs/DialogFrame'
import { ui } from '../../../design/ui'

type RentalDialogProps = {
  title: string
  // Next to the buttons, so that it is in sight when the button was just pressed.
  notice?: ReactNode
  submitLabel: string
  isDanger?: boolean
  isSending: boolean
  isSubmitDisabled?: boolean
  onClose: () => void
  onSubmit: () => void
  children: ReactNode
}

/** The dialogs about rental requests: a form that scrolls above its buttons. */
export function RentalDialog({ title, notice, submitLabel, isDanger = false, isSending, isSubmitDisabled = false, onClose, onSubmit, children }: RentalDialogProps) {
  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!isSending) onSubmit()
  }

  return (
    <DialogFrame title={title} onClose={onClose}>
      {/* The own messages name what is missing. Those of the browser follow its language. */}
      <form noValidate className="flex min-h-0 flex-1 flex-col" onSubmit={handleSubmit}>
        <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4 sm:px-6">{children}</div>
        <div className="max-h-[60dvh] shrink-0 overflow-y-auto border-t border-slate-200 px-4 py-3 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:px-6">
          {notice}
          <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end sm:gap-3">
            <button type="button" onClick={onClose} className={ui.secondaryButton}>Abbrechen</button>
            {/* While sending only marked, so that the focus stays on it. */}
            <button
              type="submit"
              disabled={isSubmitDisabled}
              aria-disabled={isSending || undefined}
              className={`${isDanger ? ui.dangerButton : ui.primaryButton} aria-disabled:opacity-60`}
            >
              {isSending ? 'Wird gesendet …' : submitLabel}
            </button>
          </div>
        </div>
      </form>
    </DialogFrame>
  )
}

export function RentalError({ children }: { children: ReactNode }) {
  return <p role="alert" className={`mb-3 rounded-xl border px-4 py-3 text-sm ${ui.danger}`}>{children}</p>
}
