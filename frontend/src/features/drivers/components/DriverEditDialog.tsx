import { useEffect, useRef, useState, type FormEvent } from 'react'
import { DialogFrame } from '../../../components/dialogs/DialogFrame'
import { INPUT_LIMITS } from '../../../config/inputLimits'
import { ui } from '../../../design/ui'
import { updateDriver, type DriverInput } from '../../../services/fahrerList'
import { getUserProfileById } from '../../../services/profile'
import type { FahrerListItem } from '../../../types/FahrerListItem'
import { NO_AUTOFILL } from '../../../utils/autofill'
import { Field } from '../../rentals/components/PeriodFields'

type DriverEditDialogProps = {
  driver: FahrerListItem
  onClose: () => void
  onSaved: (driver: FahrerListItem, isOpen: boolean) => void
}

const messageOf = (error: unknown) => error instanceof Error ? error.message : 'Es ist ein Fehler aufgetreten.'

/** The contact data and the remark of a driver, to be changed by the disposition (F04). */
export function DriverEditDialog({ driver, onClose, onSaved }: DriverEditDialogProps) {
  const [form, setForm] = useState<DriverInput | null>(null)
  const [email, setEmail] = useState('')
  const [isSaving, setIsSaving] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const isOpen = useRef(true)

  useEffect(() => {
    isOpen.current = true
    return () => { isOpen.current = false }
  }, [])

  // The list has no address, and the driver may have changed something since it was loaded.
  useEffect(() => {
    let isCurrent = true
    getUserProfileById(driver.benutzerId)
      .then((profile) => {
        if (!isCurrent) return
        setEmail(profile.email)
        setForm({
          telefonnummer: profile.telefonnummer ?? '',
          strasse: profile.strasse ?? '',
          postleitzahl: profile.postleitzahl ?? '',
          ort: profile.ort ?? '',
          // A remark from before the person became a driver is only stored with the account.
          bemerkung: profile.fahrer?.bemerkung ?? profile.bemerkung ?? '',
        })
      })
      .catch((caught) => { if (isCurrent) setError(messageOf(caught)) })
    return () => { isCurrent = false }
  }, [driver.benutzerId])

  function change(changes: Partial<DriverInput>) {
    setForm((current) => current && { ...current, ...changes })
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!form || isSaving) return
    setIsSaving(true)
    setError(null)
    try {
      onSaved(await updateDriver(driver.fahrerId, form), isOpen.current)
    } catch (caught) {
      setError(messageOf(caught))
      setIsSaving(false)
    }
  }

  const errorMessage = error ? <p role="alert" className={`rounded-xl border px-4 py-3 text-sm ${ui.danger}`}>{error}</p> : null

  return (
    <DialogFrame title={`Profil von ${driver.name} bearbeiten`} onClose={onClose}>
      {form ? (
        <form noValidate onSubmit={(event) => void handleSubmit(event)} className="flex min-h-0 flex-1 flex-col">
          <div className="grid min-h-0 flex-1 grid-cols-1 gap-4 overflow-y-auto px-4 py-4 sm:grid-cols-2 sm:px-6">
            <p className="text-sm text-slate-600 sm:col-span-2">
              {driver.name} sieht diese Angaben im eigenen Profil und kann sie ändern. Urlaub, Krankheit und Fortbildung gehören unter „Abwesenheiten“, feste Zeiten in der Woche unter „Dienstzeiten“.
            </p>
            <Field label="Telefonnummer">
              <input type="tel" value={form.telefonnummer} maxLength={INPUT_LIMITS.shortText} autoComplete={NO_AUTOFILL} onChange={(event) => change({ telefonnummer: event.target.value })} className={ui.field} />
            </Field>
            <div className="min-w-0">
              <p className={ui.label}>E-Mail</p>
              <p className="mt-1 break-words py-2 text-sm text-slate-800">{email}</p>
            </div>
            <Field label="Straße und Hausnummer" isWide>
              <input type="text" value={form.strasse} maxLength={INPUT_LIMITS.text} autoComplete={NO_AUTOFILL} onChange={(event) => change({ strasse: event.target.value })} className={ui.field} />
            </Field>
            <Field label="Postleitzahl">
              <input type="text" inputMode="numeric" value={form.postleitzahl} maxLength={INPUT_LIMITS.shortText} autoComplete={NO_AUTOFILL} onChange={(event) => change({ postleitzahl: event.target.value })} className={ui.field} />
            </Field>
            <Field label="Ort">
              <input type="text" value={form.ort} maxLength={INPUT_LIMITS.text} autoComplete={NO_AUTOFILL} onChange={(event) => change({ ort: event.target.value })} className={ui.field} />
            </Field>
            <Field label="Bemerkung" isWide>
              <textarea value={form.bemerkung} rows={3} maxLength={INPUT_LIMITS.remark} placeholder="Zum Beispiel: fährt nicht bei Dunkelheit" onChange={(event) => change({ bemerkung: event.target.value })} className={ui.field} />
            </Field>
          </div>
          {/* Next to the buttons, so that the message is in sight when the button was just pressed. */}
          <div className="max-h-[60dvh] shrink-0 space-y-3 overflow-y-auto border-t border-slate-200 px-4 py-4 pb-[calc(env(safe-area-inset-bottom)+16px)] sm:px-6">
            {errorMessage}
            <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end sm:gap-3">
              <button type="button" onClick={onClose} className={ui.secondaryButton}>Abbrechen</button>
              {/* While saving only marked, so that the focus stays on it. */}
              <button type="submit" aria-disabled={isSaving || undefined} className={`${ui.primaryButton} aria-disabled:opacity-60`}>
                {isSaving ? 'Wird gespeichert …' : 'Speichern'}
              </button>
            </div>
          </div>
        </form>
      ) : (
        <div className="px-4 py-4 sm:px-6">
          {errorMessage ?? <p className="text-sm text-slate-600">Angaben werden geladen …</p>}
        </div>
      )}
    </DialogFrame>
  )
}
