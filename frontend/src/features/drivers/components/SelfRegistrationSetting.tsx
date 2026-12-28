import { useEffect, useId, useRef, useState } from 'react'
import { AnswerInSight } from '../../../components/AnswerInSight'
import { ui } from '../../../design/ui'
import { getInitiativeSettings, saveInitiativeSettings } from '../../../services/initiativeApi'

// Whether the drivers of an initiative take open rides themselves (F18). Saved with the click. For another initiative
// the page renders it anew.
export function SelfRegistrationSetting({ initiativeId }: { initiativeId: number }) {
  const boxId = useId()
  const hintId = useId()
  const [isAllowed, setIsAllowed] = useState<boolean | null>(null)
  const [message, setMessage] = useState<{ text: string; isError: boolean } | null>(null)
  // The box stays usable while it is being saved, so that it keeps the focus. The ref ignores a second click meanwhile.
  const saves = useRef(false)

  useEffect(() => {
    let isMounted = true
    getInitiativeSettings(initiativeId)
      .then((settings) => {
        if (isMounted) setIsAllowed(settings.fahrerDuerfenUebernehmen)
      })
      .catch((caught) => {
        if (isMounted) setMessage({ text: caught instanceof Error ? caught.message : 'Die Einstellung konnte nicht geladen werden.', isError: true })
      })
    return () => { isMounted = false }
  }, [initiativeId])

  function showSaved(saved: boolean) {
    setIsAllowed(saved)
    setMessage({
      text: saved
        ? 'Gespeichert. Fahrer können offene Fahrten jetzt selbst übernehmen.'
        : 'Gespeichert. Fahrten teilt jetzt nur noch die Disposition ein.',
      isError: false,
    })
  }

  async function save(next: boolean) {
    if (saves.current) return
    saves.current = true
    setIsAllowed(next)
    setMessage(null)
    try {
      showSaved((await saveInitiativeSettings(initiativeId, { fahrerDuerfenUebernehmen: next })).fahrerDuerfenUebernehmen)
    } catch (caught) {
      // Perhaps only the answer was lost. The box has to show what the server has.
      const stored = await getInitiativeSettings(initiativeId).catch(() => null)
      // What was wanted is there. "Try again" would lead to the opposite.
      if (stored?.fahrerDuerfenUebernehmen === next) {
        showSaved(next)
        return
      }

      setIsAllowed(stored?.fahrerDuerfenUebernehmen ?? !next)
      setMessage({ text: caught instanceof Error ? caught.message : 'Die Einstellung konnte nicht gespeichert werden.', isError: true })
    } finally {
      saves.current = false
    }
  }

  return (
    <div className="mt-4 border-t border-slate-200 pt-3">
      <label className="flex min-h-11 cursor-pointer items-center gap-3 text-sm font-semibold text-slate-700">
        <input
          id={boxId}
          type="checkbox"
          checked={isAllowed ?? false}
          disabled={isAllowed === null}
          onChange={(event) => void save(event.target.checked)}
          aria-describedby={hintId}
          className="h-5 w-5 shrink-0 accent-[#0053a0]"
        />
        Fahrer dürfen offene Fahrten selbst übernehmen und wieder abgeben
      </label>
      <p id={hintId} className="text-sm text-slate-600">
        Gilt für alle Fahrer dieser Initiative. Die Disposition erfährt es per E-Mail. Das lässt sich im Profil abwählen.
      </p>
      <div role="status">
        {message && !message.isError ? <AnswerInSight to={boxId} className={`mt-2 rounded-xl border px-4 py-3 text-sm ${ui.success}`}>{message.text}</AnswerInSight> : null}
      </div>
      {message?.isError ? <AnswerInSight to={boxId} role="alert" className={`mt-2 rounded-xl border px-4 py-3 text-sm ${ui.danger}`}>{message.text}</AnswerInSight> : null}
    </div>
  )
}
