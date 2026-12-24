import { useRef, useState } from 'react'
import { INPUT_LIMITS } from '../../../config/inputLimits'
import { ui } from '../../../design/ui'
import { createAdminNotification, updateAdminNotification, type AdminNotification, type AdminNotificationInput, type Audience, type Priority } from '../../../services/adminNotificationApi'
import type { Initiative } from '../../../types/Initiative'
import { fromClockInput, toClockInput } from '../../../utils/berlinTime'
import { Field, Required } from '../../rentals/components/PeriodFields'
import { RentalDialog, RentalError } from '../../rentals/components/RentalDialog'
import { audiences, priorities } from '../labels'

// The times as the fields hold them. While a year is being typed, the field has the years 2, 20 and 202, which are no moments yet.
type NotificationForm = Omit<AdminNotificationInput, 'validFromUtc' | 'validUntilUtc'> & { validFrom: string; validUntil: string }

// Typing "28" gives the year 28, and without a limit the year of a field takes up to six digits.
const FIRST_MOMENT = '2000-01-01T00:00'
const LAST_MOMENT = '9999-12-31T23:59'

function createForm(notification: AdminNotification | null, now: string): NotificationForm {
  if (!notification) return { title: '', message: '', audience: 'All', initiativeId: null, priority: 'Info', validFrom: toClockInput(now), validUntil: '', isActive: true }
  const { title, message, audience, initiativeId, priority, validFromUtc, validUntilUtc, isActive } = notification
  return { title, message, audience, initiativeId, priority, validFrom: toClockInput(validFromUtc), validUntil: toClockInput(validUntilUtc ?? ''), isActive }
}

type NotificationFormDialogProps = {
  // null adds a new one.
  notification: AdminNotification | null
  initiatives: Initiative[]
  onClose: () => void
  // Loads the list again and closes the dialog.
  onSaved: () => Promise<void>
}

export function NotificationFormDialog({ notification, initiatives, onClose, onSaved }: NotificationFormDialogProps) {
  const [openedAt] = useState(() => new Date().toISOString())
  const [form, setForm] = useState(() => createForm(notification, openedAt))
  const [error, setError] = useState('')
  const [isSaving, setIsSaving] = useState(false)
  const untilRef = useRef<HTMLInputElement>(null)

  function change(changes: Partial<NotificationForm>) {
    setError('')
    setForm((current) => ({ ...current, ...changes }))
  }

  async function save() {
    const { validFrom, validUntil, ...rest } = form
    const title = form.title.trim()
    const message = form.message.trim()
    const validFromUtc = fromClockInput(validFrom, notification?.validFromUtc ?? openedAt)
    const validUntilUtc = fromClockInput(validUntil, notification?.validUntilUtc)
    // Half filled, such as a date without a time, it has no value either, and the notice would never end.
    const isUntilIncomplete = untilRef.current?.validity.badInput
    const isPeriodWrong = !validFromUtc || validFrom < FIRST_MOMENT || isUntilIncomplete || (validUntil && !validUntilUtc) || (validUntilUtc && new Date(validUntilUtc) <= new Date(validFromUtc))
    if (!title || !message || title.length > INPUT_LIMITS.title || message.length > INPUT_LIMITS.message || isPeriodWrong) {
      setError('Bitte prüfen Sie Titel, Nachricht und Gültigkeitszeitraum.')
      return
    }

    setError('')
    setIsSaving(true)
    try {
      const input = { ...rest, title, message, validFromUtc, validUntilUtc: validUntilUtc || null }
      if (notification) await updateAdminNotification(notification.id, input)
      else await createAdminNotification(input)
      await onSaved()
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'Die Mitteilung konnte nicht gespeichert werden.')
      setIsSaving(false)
    }
  }

  return (
    <RentalDialog
      title={notification ? 'Mitteilung bearbeiten' : 'Neue Mitteilung'}
      submitLabel={notification ? 'Änderungen speichern' : 'Mitteilung erstellen'}
      sendingLabel="Wird gespeichert …"
      isSending={isSaving}
      onClose={() => { if (!isSaving) onClose() }}
      onSubmit={() => void save()}
      notice={error ? <RentalError>{error}</RentalError> : null}
    >
      <p className="text-sm leading-6 text-slate-600">Felder mit <Required /> sind Pflicht.</p>
      <div className="mt-4 grid grid-cols-1 gap-4 sm:grid-cols-2">
        <Field label="Titel" isRequired>
          <input value={form.title} maxLength={INPUT_LIMITS.title} onChange={(event) => change({ title: event.target.value })} required className={ui.field} />
        </Field>
        <Field label="Zielgruppe">
          <select value={form.audience} onChange={(event) => change({ audience: event.target.value as Audience })} className={ui.field}>
            {Object.entries(audiences).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
          </select>
        </Field>
        <Field label="Initiative (optional)">
          <select value={form.initiativeId ?? ''} onChange={(event) => change({ initiativeId: event.target.value ? Number(event.target.value) : null })} className={ui.field}>
            <option value="">Global</option>
            {initiatives.map((initiative) => <option key={initiative.id} value={initiative.id}>{initiative.name}</option>)}
          </select>
        </Field>
        <Field label="Priorität">
          <select value={form.priority} onChange={(event) => change({ priority: event.target.value as Priority })} className={ui.field}>
            {Object.entries(priorities).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
          </select>
        </Field>
        <Field label="Gültig ab" isRequired>
          <input type="datetime-local" min={FIRST_MOMENT} max={LAST_MOMENT} value={form.validFrom} onChange={(event) => change({ validFrom: event.target.value })} required className={ui.field} />
        </Field>
        <Field label="Gültig bis">
          <input ref={untilRef} type="datetime-local" max={LAST_MOMENT} value={form.validUntil} onChange={(event) => change({ validUntil: event.target.value })} className={ui.field} />
        </Field>
        <Field label="Nachricht" isRequired isWide>
          <textarea value={form.message} maxLength={INPUT_LIMITS.message} rows={5} onChange={(event) => change({ message: event.target.value })} required className={ui.field} />
        </Field>
        <label className="flex min-h-11 items-center gap-2 text-sm font-medium text-slate-700 sm:col-span-2">
          <input type="checkbox" checked={form.isActive} onChange={(event) => change({ isActive: event.target.checked })} />
          Sofort aktivieren
        </label>
      </div>
    </RentalDialog>
  )
}
