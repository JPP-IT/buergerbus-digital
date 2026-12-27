import { useCallback, useEffect, useRef, useState } from 'react'
import { AnswerInSight } from '../../../components/AnswerInSight'
import { chooseMails, getMailSettings, type MailChoices } from '../../../services/mailSettingsApi'
import { useRoleVisibility } from '../../../hooks/useRoleVisibility'
import { FiveMinuteTimeField } from '../../dashboard/components/FiveMinuteTimeField'

type Mail = keyof MailChoices
type Choice = boolean | string

const texts: Record<Mail, { label: string; hint: string }> = {
  NeueFahrten: { label: 'Neue Fahrten', hint: 'Du wurdest als Fahrer eingetragen.' },
  EigeneAnmeldungen: { label: 'Eigene Anmeldungen', hint: 'Bestätigung, wenn du dich selbst für eine Fahrt einträgst.' },
  Aenderungen: { label: 'Änderungen', hint: 'Datum, Uhrzeit, Ziel oder Fahrzeug deiner Fahrt, soweit nicht kurzfristig.' },
  KurzfristigeAenderungen: { label: 'Kurzfristige Änderungen', hint: 'Jemand ändert deine Fahrt oder deren Fahrgäste, weniger als 48 Stunden vor der Abfahrt.' },
  Absagen: { label: 'Absagen', hint: 'Deine Fahrt fällt aus, oder du bist nicht mehr eingetragen, auch kurzfristig.' },
  FahrerGesucht: { label: 'Fahrer gesucht', hint: 'Eine geplante Fahrt hat keinen Fahrer mehr.' },
  UebernommeneFahrten: { label: 'Übernommene Fahrten', hint: 'Ein Fahrer hat sich selbst für eine offene Fahrt eingetragen.' },
  Mietanfragen: { label: 'Neue Mietanfragen', hint: 'Jemand möchte ein Fahrzeug mieten.' },
  Tagesuebersicht: {
    label: 'Tagesübersicht',
    hint: 'Einmal am Tag, was ansteht: vor 12 Uhr für denselben Tag, ab 12 Uhr für den nächsten. Steht nichts an, kommt keine E-Mail.',
  },
}

// The administration only stands in for a missing disposition.
const forAdmins: Mail[] = ['FahrerGesucht', 'UebernommeneFahrten', 'Mietanfragen']

const firstTime = '07:00'

const errorText = (error: unknown, fallback: string) => (error instanceof Error ? error.message : fallback)

// Which mails the own account gets (F12). Every click is saved at once, like the display settings above.
export function MailSelection() {
  const { roles } = useRoleVisibility()
  const isOnlyAdmin = roles.includes('admin') && !roles.includes('disponent')
  const [choices, setChoices] = useState<MailChoices | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  // The answer stands at the mail it is about: on a phone the end of the list can be out of sight. A failure stays until
  // the same mail is chosen again, also if the next one could be saved.
  const [saved, setSaved] = useState<Mail | null>(null)
  const [errors, setErrors] = useState<Partial<Record<Mail, string>>>({})
  // Whoever switches the overview off and on again gets the time back.
  const [lastTime, setLastTime] = useState(firstTime)
  // What the server has said last, and the last click at each mail.
  const stored = useRef<Partial<Record<Mail, Choice>>>({})
  const newest = useRef<Partial<Record<Mail, symbol>>>({})
  const list = useRef<HTMLUListElement>(null)

  const load = useCallback(async () => {
    setLoadError(null)
    try {
      const loaded = await getMailSettings()
      // In development everything loads twice. The second answer must not undo a click made in between.
      setChoices((current) => current ?? loaded)
    } catch (error) {
      setLoadError(errorText(error, 'Deine E-Mail-Auswahl konnte nicht geladen werden.'))
    }
  }, [])

  useEffect(() => {
    void load()
  }, [load])

  const show = (mail: Mail, choice: Choice) => setChoices((current) => current && { ...current, [mail]: choice })

  async function choose(mail: Mail, before: Choice, choice: Choice) {
    // An error message goes away with the click. At the end of the page everything would move down, and a second tap would
    // hit the mail above.
    if (errors[mail] && list.current) list.current.style.minHeight = `${list.current.offsetHeight}px`
    const click = Symbol(mail)
    // At the first click the box still shows what the server has.
    stored.current[mail] ??= before
    newest.current[mail] = click
    show(mail, choice)
    if (typeof before === 'string') setLastTime(before)
    setSaved(null)
    setErrors((current) => ({ ...current, [mail]: undefined }))
    try {
      const isSaved = await chooseMails({ [mail]: choice }, () => newest.current[mail] !== click)
      if (isSaved) stored.current[mail] = choice
      if (newest.current[mail] === click) setSaved(mail)
    } catch (error) {
      // Perhaps only the answer was lost. The box has to show what the server has.
      const now = await getMailSettings().catch(() => null)
      stored.current[mail] = now?.[mail] ?? stored.current[mail]
      // A newer click on the same mail is still to come and decides.
      if (newest.current[mail] !== click) return
      show(mail, stored.current[mail] ?? before)
      // What was wanted is there. "Try again" would lead to the opposite.
      if (now?.[mail] === choice) return setSaved(mail)
      setErrors((current) => ({ ...current, [mail]: errorText(error, 'Die Auswahl konnte nicht gespeichert werden.') }))
    }
  }

  return (
    <section className="mt-8 border-t border-slate-200 pt-6" aria-labelledby="mail-selection-title">
      <h2 id="mail-selection-title" className="text-lg font-bold text-slate-800">E-Mails</h2>
      <p className="mt-1 text-sm text-slate-500">
        Wähle, welche E-Mails du bekommst. Jede Auswahl wird sofort gespeichert. Einladungen, Links für ein neues Passwort und
        Rundmails kommen immer. Nicht dringende Meldungen zu Fahrten und Mietanfragen kommen gesammelt, höchstens einmal je Stunde.
      </p>

      {choices ? (
        <ul ref={list} className="mt-3">
          {(Object.entries(choices) as [Mail, Choice][]).map(([mail, choice]) => (
            <li key={mail}>
              <label className="flex min-h-11 cursor-pointer items-start gap-3 py-2">
                <input
                  id={`mail-${mail}-choice`}
                  type="checkbox"
                  checked={choice !== false}
                  onChange={(event) => void choose(mail, choice, event.target.checked && mail === 'Tagesuebersicht' ? lastTime : event.target.checked)}
                  aria-labelledby={`mail-${mail}`}
                  aria-describedby={errors[mail] ? `mail-${mail}-hint mail-${mail}-error` : `mail-${mail}-hint`}
                  className="mt-0.5 h-5 w-5 shrink-0 accent-[#0053a0]"
                />
                <span className="min-w-0 flex-1 text-sm">
                  <span className="flex flex-wrap justify-between gap-x-2 font-semibold">
                    <span id={`mail-${mail}`} className="text-slate-700">{texts[mail].label}</span>
                    {/* On a narrow phone "Gespeichert" has a line of its own. Its place is always kept: if the mails moved when it
                        comes or goes, a second tap would hit another one. */}
                    <span role="status" className="relative text-emerald-700 before:invisible before:content-['Gespeichert']">
                      <span className="absolute inset-0">{saved === mail ? 'Gespeichert' : ''}</span>
                    </span>
                  </span>
                  <span id={`mail-${mail}-hint`} className="block text-slate-500">
                    {texts[mail].hint}
                    {isOnlyAdmin && forAdmins.includes(mail) ? ' Als Admin bekommst du diese E-Mail nur von Initiativen ohne aktive Disposition.' : ''}
                  </span>
                </span>
              </label>
              {errors[mail] ? (
                <AnswerInSight to={`mail-${mail}-choice`} id={`mail-${mail}-error`} role="alert" className="mb-2 rounded-xl border border-rose-200 bg-rose-50 px-4 py-2 text-sm text-rose-700">
                  <span className="sr-only">{texts[mail].label}: </span>
                  {errors[mail]}
                </AnswerInSight>
              ) : null}
              {mail === 'Tagesuebersicht' ? (
                // Always there: if it disappeared, the page would move and a second tap would hit the mail above.
                <fieldset disabled={choice === false} className="mb-2 ml-8 max-w-xs text-sm text-slate-700">
                  <legend>Uhrzeit</legend>
                  <FiveMinuteTimeField
                    label="Uhrzeit der Tagesübersicht"
                    value={typeof choice === 'string' ? choice : lastTime}
                    // There is no overview without a time. Whoever does not want one unticks the box.
                    onChange={(next) => next && void choose(mail, choice, next)}
                    fieldClassName="h-12.5 w-full rounded-xl border border-slate-300 bg-white px-4 py-3 text-slate-700 outline-none disabled:bg-slate-100 disabled:text-slate-500"
                  />
                </fieldset>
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
