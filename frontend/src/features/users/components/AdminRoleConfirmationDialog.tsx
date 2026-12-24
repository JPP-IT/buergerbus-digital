import { useId } from 'react'
import { AlertTriangle } from 'lucide-react'
import { useDialogAccessibility } from '../../../components/dialogs/useDialogAccessibility'
import type { PendingAdminConfirmation } from '../types'

type AdminRoleConfirmationDialogProps = {
  isCreating: boolean
  onCancel: () => void
  onConfirm: () => void
  pendingAdminConfirmation: PendingAdminConfirmation
  savingUserId: number | null
}

function AdminRoleConfirmationDialog({
  isCreating,
  onCancel,
  onConfirm,
  pendingAdminConfirmation,
  savingUserId,
}: AdminRoleConfirmationDialogProps) {
  const id = useId()
  const { dialogRef, handleKeyDown } = useDialogAccessibility<HTMLElement>(onCancel)
  const isExistingUserUpdatePending =
    pendingAdminConfirmation.kind === 'existing-user'
    && savingUserId === pendingAdminConfirmation.userId

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/55 p-2 backdrop-blur-sm sm:p-4"
      onClick={onCancel}
    >
      <section
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={`${id}-title`}
        aria-describedby={`${id}-question ${id}-warning`}
        tabIndex={-1}
        onKeyDown={handleKeyDown}
        className="max-h-[calc(100dvh-1rem)] w-full max-w-lg overflow-y-auto rounded-2xl bg-white p-4 pb-[calc(env(safe-area-inset-bottom)+12px)] shadow-xl sm:max-h-[calc(100dvh-2rem)] sm:p-6"
        onClick={(event) => event.stopPropagation()}
      >
        <div className="flex flex-col gap-4 sm:flex-row sm:items-start">
          <div className="inline-flex h-12 w-12 shrink-0 items-center justify-center rounded-2xl bg-amber-100 text-amber-700">
            <AlertTriangle className="h-6 w-6" aria-hidden="true" />
          </div>
          <div className="min-w-0 flex-1">
            <h2 id={`${id}-title`} className="text-lg font-bold text-slate-800 sm:text-xl">Admin-Rolle bestätigen</h2>
            <p id={`${id}-question`} className="mt-2 break-words text-sm leading-6 text-slate-600">
              {pendingAdminConfirmation.kind === 'existing-user'
                ? `Sind Sie sicher, dass Sie ${pendingAdminConfirmation.userName} die Rolle Admin zuweisen möchten?`
                : `Sind Sie sicher, dass Sie den neuen Benutzer ${pendingAdminConfirmation.userName} mit der Rolle Admin anlegen möchten?`}
            </p>
            <p id={`${id}-warning`} className="mt-3 rounded-xl border border-amber-200 bg-amber-50 px-4 py-3 text-sm leading-6 text-amber-800">
              Die Rolle Admin vergibt weitreichende Berechtigungen. Bitte bestätigen Sie diese Zuweisung ausdrücklich.
            </p>
          </div>
        </div>

        <div className="mt-6 flex flex-col-reverse gap-3 sm:flex-row sm:justify-end">
          <button
            type="button"
            onClick={onCancel}
            className="min-h-11 rounded-xl border border-slate-300 bg-white px-5 py-2.5 text-sm font-semibold text-slate-700 transition hover:bg-slate-50 disabled:opacity-60"
            disabled={isCreating || isExistingUserUpdatePending}
          >
            Abbrechen
          </button>
          <button
            type="button"
            onClick={onConfirm}
            className="min-h-11 rounded-xl bg-amber-700 px-5 py-2.5 text-sm font-semibold text-white transition hover:bg-amber-800 disabled:opacity-60"
            disabled={isCreating || isExistingUserUpdatePending}
          >
            Bestätigen
          </button>
        </div>
      </section>
    </div>
  )
}

export default AdminRoleConfirmationDialog
