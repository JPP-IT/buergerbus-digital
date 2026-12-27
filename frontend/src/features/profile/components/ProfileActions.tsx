import { AnswerInSight } from '../../../components/AnswerInSight'

type ProfileActionsProps = {
  isSaving: boolean
  saveSuccess: string | null
  saveError: string | null
  onSaveProfile: () => void
}

// The result of saving stands next to the button: on a phone the top of the form is far out of sight (F15).
export function ProfileActions({
  isSaving,
  saveSuccess,
  saveError,
  onSaveProfile,
}: ProfileActionsProps) {
  return (
    <div className="mt-4 flex flex-wrap items-center justify-end gap-2 border-t border-slate-200 pt-4">
      {saveError ? (
        <AnswerInSight key={saveError} role="alert" className="min-w-0 flex-[1_1_15rem] rounded-xl border border-rose-200 bg-rose-50 px-4 py-2 text-sm text-rose-700">
          {saveError}
        </AnswerInSight>
      ) : null}

      <div role="status" className={saveSuccess ? 'min-w-0 flex-[1_1_15rem]' : 'sr-only'}>
        {saveSuccess ? (
          <AnswerInSight className="rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-2 text-sm text-emerald-700">
            {saveSuccess}
          </AnswerInSight>
        ) : null}
      </div>

      <button
        type="button"
        onClick={onSaveProfile}
        disabled={isSaving}
        className={`ml-auto inline-flex min-h-11 items-center gap-2 rounded-lg bg-[#0053a0] px-5 py-2 text-sm font-semibold text-white shadow-md transition hover:brightness-105 ${
          isSaving ? 'opacity-60 cursor-not-allowed' : ''
        }`}
      >
        {isSaving ? 'Speichere...' : 'Speichern'}
      </button>
    </div>
  )
}
