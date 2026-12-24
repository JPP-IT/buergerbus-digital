import { useCallback, useEffect, useRef, useState } from 'react'
import { chooseMails, getMailSettings, type MailKind, type MailSettings } from '../../../services/mailSettingsApi'

const texts: Record<MailKind, { label: string; hint: string }> = {
  NeueFahrten: { label: 'Neue Fahrten', hint: 'Du wurdest als Fahrer eingetragen.' },
  EigeneAnmeldungen: { label: 'Eigene Anmeldungen', hint: 'Bestätigung, wenn du dich selbst für eine Fahrt einträgst.' },
  Aenderungen: { label: 'Änderungen', hint: 'Datum, Uhrzeit, Ziel oder Fahrzeug deiner Fahrt, soweit nicht kurzfristig.' },
  KurzfristigeAenderungen: { label: 'Kurzfristige Änderungen', hint: 'Jemand ändert deine Fahrt oder deren Fahrgäste, weniger als 48 Stunden vor der Abfahrt.' },
  Absagen: { label: 'Absagen', hint: 'Deine Fahrt fällt aus, oder du bist nicht mehr eingetragen, auch kurzfristig.' },
  FahrerGesucht: { label: 'Fahrer gesucht', hint: 'Eine geplante Fahrt hat keinen Fahrer mehr.' },
  Mietanfragen: { label: 'Neue Mietanfragen', hint: 'Jemand möchte ein Fahrzeug mieten.' },
}

const errorText = (error: unknown, fallback: string) => (error instanceof Error ? error.message : fallback)

// Which mails the own account gets (F12). Every click is saved at once, like the display settings above.
export function MailSelection() {
  const [kinds, setKinds] = useState<MailSettings['arten'] | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  // The answer stands at the mail it is about: on a phone the end of the list can be out of sight. A failure stays until
  // the same mail is chosen again, also if the next one could be saved.
  const [saved, setSaved] = useState<MailKind | null>(null)
  const [errors, setErrors] = useState<Partial<Record<MailKind, string>>>({})
  // What the server has said last, and the last click at each mail.
  const stored = useRef<Partial<Record<MailKind, boolean>>>({})
  const newest = useRef<Partial<Record<MailKind, symbol>>>({})

  const load = useCallback(async () => {
    setLoadError(null)
    try {
      const { arten } = await getMailSettings()
      // In development everything loads twice. The second answer must not undo a click made in between.
      setKinds((current) => current ?? arten)
    } catch (error) {
      setLoadError(errorText(error, 'Deine E-Mail-Auswahl konnte nicht geladen werden.'))
    }
  }, [])

  useEffect(() => {
    void load()
  }, [load])

  const show = (art: MailKind, ausgewaehlt: boolean) =>
    setKinds((current) => current?.map((kind) => (kind.art === art ? { ...kind, ausgewaehlt } : kind)) ?? null)

  async function choose(art: MailKind, isWanted: boolean) {
    const click = Symbol(art)
    // At the first click the box still shows what the server has.
    stored.current[art] ??= !isWanted
    newest.current[art] = click
    show(art, isWanted)
    setSaved(null)
    setErrors((current) => ({ ...current, [art]: undefined }))
    try {
      await chooseMails({ [art]: isWanted })
      stored.current[art] = isWanted
      if (newest.current[art] === click) setSaved(art)
    } catch (error) {
      // Perhaps only the answer was lost. The box has to show what the server has.
      const now = await getMailSettings().catch(() => null)
      stored.current[art] = now?.arten.find((kind) => kind.art === art)?.ausgewaehlt ?? stored.current[art]
      // A newer click on the same mail is still to come and decides.
      if (newest.current[art] !== click) return
      show(art, stored.current[art] ?? !isWanted)
      setErrors((current) => ({ ...current, [art]: errorText(error, 'Die Auswahl konnte nicht gespeichert werden.') }))
    }
  }

  return (
    <section className="mt-8 border-t border-slate-200 pt-6" aria-labelledby="mail-selection-title">
      <h2 id="mail-selection-title" className="text-lg font-bold text-slate-800">E-Mails</h2>
      <p className="mt-1 text-sm text-slate-500">
        Wähle, welche E-Mails du bekommst. Jede Auswahl wird sofort gespeichert. Einladungen, Links für ein neues Passwort und
        Rundmails kommen immer. Von den E-Mails hier kommt gesammelt, was nicht dringend ist, höchstens einmal je Stunde.
      </p>

      {kinds ? (
        <ul className="mt-3">
          {kinds.map(({ art, ausgewaehlt }) => (
            <li key={art}>
              <label className="flex min-h-11 cursor-pointer items-start gap-3 py-2">
                <input
                  type="checkbox"
                  checked={ausgewaehlt}
                  onChange={(event) => void choose(art, event.target.checked)}
                  aria-labelledby={`mail-${art}`}
                  aria-describedby={errors[art] ? `mail-${art}-hint mail-${art}-error` : `mail-${art}-hint`}
                  className="mt-0.5 h-5 w-5 shrink-0 accent-[#0053a0]"
                />
                <span className="min-w-0 flex-1 text-sm">
                  <span className="flex flex-wrap justify-between gap-x-2 font-semibold">
                    <span id={`mail-${art}`} className="text-slate-700">{texts[art].label}</span>
                    <span role="status" className="text-emerald-700">
                      {saved === art ? 'Gespeichert' : ''}
                    </span>
                  </span>
                  <span id={`mail-${art}-hint`} className="block text-slate-500">{texts[art].hint}</span>
                </span>
              </label>
              {errors[art] ? (
                <p id={`mail-${art}-error`} role="alert" className="mb-2 rounded-xl border border-rose-200 bg-rose-50 px-4 py-2 text-sm text-rose-700">
                  <span className="sr-only">{texts[art].label}: </span>
                  {errors[art]}
                </p>
              ) : null}
            </li>
          ))}
        </ul>
      ) : loadError ? (
        <div className="mt-3 flex flex-wrap items-center gap-2 rounded-xl border border-rose-200 bg-rose-50 px-4 py-2 text-sm text-rose-700">
          <p role="alert" className="min-w-0 flex-[1_1_15rem]">{loadError}</p>
          <button type="button" onClick={() => void load()} className="min-h-11 rounded-lg border border-rose-300 px-4 font-semibold">
            Erneut laden
          </button>
        </div>
      ) : (
        <p className="mt-3 text-sm text-slate-500">E-Mail-Auswahl wird geladen...</p>
      )}
    </section>
  )
}
