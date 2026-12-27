import { useEffect, useState } from 'react'
import { FileText, Link2, Menu, Save } from 'lucide-react'
import { Link } from 'react-router-dom'
import { AnswerInSight } from '../components/AnswerInSight'
import ProtectedSideMenu from '../components/ProtectedSideMenu'
import { ConfirmationDialog } from '../components/dialogs/ConfirmationDialog'
import { describeShorterPeriods, inactivePassengerField, retentionFields } from '../features/settings/retention'
import { getSettings, getVersion, saveSettings, type Settings } from '../services/settingsApi'
import { parseWholeNumber } from '../utils/wholeNumber'

const fieldClass = 'mt-1 min-h-11 w-full rounded-xl border border-slate-300 px-3 py-2 text-sm text-slate-700 outline-none transition focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15'
const rideDuration = { key: 'defaultRideDurationMinutes', label: 'Standardfahrtdauer (Minuten)', min: 15, max: 1440 } as const
const outside = (value: number, min: number, max: number) => !Number.isInteger(value) || value < min || value > max
const fieldId = (key: string) => `einstellung-${key}`
const hintId = (key: string) => `${fieldId(key)}-hinweis`
type NumberField = (typeof retentionFields)[number] | typeof rideDuration | typeof inactivePassengerField
function AdminSettingsPage() {
  const [isSideMenuOpen, setIsSideMenuOpen] = useState(false)
  const [settings, setSettings] = useState<Settings | null>(null)
  const [saved, setSaved] = useState<Settings | null>(null)
  // What was typed into the number fields since the last time they were saved.
  const [typed, setTyped] = useState<Partial<Record<NumberField['key'], string>>>({})
  // The id makes each message a new element, so screen readers announce the same text again.
  const [notice, setNotice] = useState<{ id: number; kind: 'success' | 'error'; text: string } | null>(null)
  const [invalidKey, setInvalidKey] = useState<string | null>(null)
  // Exactly what the question names is saved after the confirmation.
  const [question, setQuestion] = useState<{ shorter: string[]; next: Settings } | null>(null)
  const [isSaving, setIsSaving] = useState(false)
  const [version, setVersion] = useState<string | null>(null)
  const show = (kind: 'success' | 'error', text: string) => setNotice((previous) => ({ id: (previous?.id ?? 0) + 1, kind, text }))
  useEffect(() => {
    void getSettings()
      .then((loaded) => { setSettings(loaded); setSaved(loaded) })
      .catch(() => setNotice({ id: 1, kind: 'error', text: 'Einstellungen konnten nicht geladen werden.' }))
    void getVersion().then(setVersion).catch(() => undefined)
  }, [])
  // A shorter period deletes older data for good at the next daily run, so it is confirmed first. The comparison
  // uses the values on the server: they may have changed in another tab since this page was opened.
  async function requestSave() {
    if (!settings || isSaving) return
    const invalid = [...retentionFields, rideDuration, inactivePassengerField].find((field) => outside(settings[field.key], field.min, field.max))
    setInvalidKey(invalid?.key ?? null)
    if (invalid) {
      show('error', `${invalid.label}: bitte eine ganze Zahl von ${invalid.min} bis ${invalid.max} eingeben.`)
      document.getElementById(fieldId(invalid.key))?.focus()
      return
    }
    setNotice(null)
    // The fields are locked from here on. The button stays focusable, so the keyboard focus returns to it.
    setIsSaving(true)
    const current = await getSettings().catch(() => saved)
    const shorter = current ? describeShorterPeriods(current, settings) : []
    if (shorter.length) { setQuestion({ shorter, next: settings }); setIsSaving(false); return }
    await save(settings)
  }
  async function save(next: Settings) {
    setQuestion(null)
    setIsSaving(true)
    try {
      const result = await saveSettings(next)
      setSettings(result)
      setSaved(result)
      setTyped({})
      show('success', 'Einstellungen gespeichert.')
    } catch {
      show('error', 'Einstellungen konnten nicht gespeichert werden.')
    } finally {
      setIsSaving(false)
    }
  }
  // The page goes to the field that needs another number. What is wrong stands there too, because the message is out of sight.
  const ErrorNotice = invalidKey ? 'p' : AnswerInSight
  useEffect(() => {
    if (notice && invalidKey) document.getElementById(hintId(invalidKey))?.scrollIntoView({ block: 'nearest' })
  }, [notice, invalidKey])
  // A text that is no number counts as outside of every limit, see requestSave.
  function numberInput({ key, min, max }: NumberField, current: Settings) {
    const isInvalid = invalidKey === key && outside(current[key], min, max)
    return <>
      <input id={fieldId(key)} type="text" inputMode="numeric" aria-invalid={isInvalid} aria-describedby={isInvalid ? hintId(key) : undefined} value={typed[key] ?? String(current[key])} onChange={(event) => { setTyped({ ...typed, [key]: event.target.value }); setSettings({ ...current, [key]: parseWholeNumber(event.target.value) ?? NaN }) }} className={fieldClass} />
      {/* Hidden, or screen readers would read it as part of the name of the field. As its description they still read it. */}
      {isInvalid ? <span id={hintId(key)} aria-hidden="true" className="mt-1 block text-sm font-normal normal-case tracking-normal text-rose-700">Bitte eine ganze Zahl von {min} bis {max} eingeben.</span> : null}
    </>
  }
  return <main className="min-h-screen bg-slate-100 text-slate-900"><header className="border-b border-slate-200 bg-white/95 px-4 py-3 shadow-sm backdrop-blur sm:px-6"><button type="button" onClick={() => setIsSideMenuOpen(true)} className="inline-flex h-11 w-11 items-center justify-center rounded-xl border border-slate-200 text-slate-600 transition hover:bg-slate-50" aria-label="Navigation öffnen"><Menu className="h-5 w-5" /></button></header><div className="p-3 sm:p-4 lg:p-6"><section className="overflow-hidden rounded-2xl border border-slate-200 bg-white shadow-sm sm:rounded-3xl"><div className="border-b border-slate-200 p-4 sm:p-6"><p className="text-sm font-semibold uppercase tracking-[.2em] text-[#0053a0] narrow:tracking-normal">Administration</p><h1 className="mt-1 text-3xl font-bold tracking-tight text-slate-800 sm:text-4xl">Einstellungen</h1><p className="mt-2 text-sm text-slate-500">Systemverhalten und öffentliche Inhalte zentral verwalten.</p></div><div role="status">{notice?.kind === 'success' ? <AnswerInSight key={notice.id} className="border-b border-emerald-200 bg-emerald-50 px-5 py-3 text-sm text-emerald-800 sm:px-6">{notice.text}</AnswerInSight> : null}</div><div role="alert">{notice?.kind === 'error' ? <ErrorNotice key={notice.id} className="border-b border-rose-200 bg-rose-50 px-5 py-3 text-sm text-rose-800 sm:px-6">{notice.text}</ErrorNotice> : null}</div><div className="grid grid-cols-1 gap-8 break-words p-4 narrow:hyphens-auto sm:p-6 lg:grid-cols-[minmax(0,1.4fr)_minmax(280px,.6fr)]"><section><div className="flex items-baseline justify-between gap-3"><div className="min-w-0"><h2 className="text-xl font-bold text-slate-800">Systemeinstellungen</h2><p className="mt-1 text-sm text-slate-500">Vorgaben für Datenaufbewahrung, Fahrten und Mitteilungen.</p></div></div>{settings ? <div className="mt-5 grid grid-cols-1 gap-5 sm:grid-cols-2"><fieldset disabled={isSaving} className="contents"><label className="text-xs font-semibold uppercase tracking-wide text-slate-600">{rideDuration.label}{numberInput(rideDuration, settings)}</label><label className="text-xs font-semibold uppercase tracking-wide text-slate-600">{inactivePassengerField.label}{numberInput(inactivePassengerField, settings)}<span id="stammgaeste-inaktiv-hinweis" className="mt-1 block text-sm font-normal normal-case tracking-normal text-slate-500">Ohne Fahrt in dieser Zeit werden Stammgäste inaktiv. Gelöscht wird nichts, in den Fahrgastinfos lassen sie sich wieder aktiv setzen.</span></label><fieldset id="loeschfristen" className="min-w-0 space-y-3 sm:col-span-2"><legend className="text-xs font-semibold uppercase tracking-wide text-slate-600">Löschfristen</legend><p className="text-sm text-slate-500">Ältere Daten löscht die Anwendung einmal am Tag. Einmalige Fahrgäste anonymisiert sie, sobald die Tage seit einer abgeschlossenen Fahrt um sind. Anmeldesitzungen und Links löscht sie einen Monat nach ihrem Ablauf.</p><div className="grid grid-cols-1 gap-5 sm:grid-cols-2">{retentionFields.map((field) => <label key={field.key} className="flex flex-col justify-between text-xs font-semibold uppercase tracking-wide text-slate-600">{field.label}{numberInput(field, settings)}</label>)}</div>{settings.enableEmailHistoryCleanup ? null : <p className="text-sm text-amber-800">Der Mailverlauf wird zurzeit nicht automatisch gelöscht.</p>}</fieldset><div className="space-y-3 sm:col-span-2"><p className="text-xs font-semibold uppercase tracking-wide text-slate-600">Benachrichtigungen</p><label className="flex items-center gap-3 rounded-xl border border-slate-200 px-4 py-3 text-sm text-slate-700 transition hover:bg-slate-50"><input type="checkbox" checked={settings.showDashboardNotifications} onChange={(event) => setSettings({ ...settings, showDashboardNotifications: event.target.checked })} />Administrative Mitteilungen im Dashboard anzeigen</label><label className="flex items-center gap-3 rounded-xl border border-slate-200 px-4 py-3 text-sm text-slate-700 transition hover:bg-slate-50"><input type="checkbox" checked={settings.enableDriverAssignmentEmails} onChange={(event) => setSettings({ ...settings, enableDriverAssignmentEmails: event.target.checked })} />E-Mail bei Fahrerzuweisung senden</label><label className="flex items-center gap-3 rounded-xl border border-slate-200 px-4 py-3 text-sm text-slate-700 transition hover:bg-slate-50"><input type="checkbox" checked={settings.enableSelfRegistrationEmails} onChange={(event) => setSettings({ ...settings, enableSelfRegistrationEmails: event.target.checked })} />E-Mail an den Fahrer bei Selbstanmeldung senden</label></div></fieldset><div className="sm:col-span-2"><button type="button" onClick={() => void requestSave()} aria-disabled={isSaving} className="inline-flex min-h-11 items-center gap-2 rounded-xl bg-[#0053a0] px-4 py-2 text-sm font-semibold text-white transition hover:brightness-110 aria-disabled:opacity-50"><Save className="h-4 w-4" />Speichern</button></div></div> : <div className="mt-5 rounded-2xl border border-slate-200 bg-slate-50 p-4 text-sm text-slate-700">Lade Einstellungen ...</div>}</section><section className="border-t border-slate-200 pt-6 lg:border-l lg:border-t-0 lg:pl-8 lg:pt-0"><h2 className="text-xl font-bold text-slate-800">Öffentliche Inhalte</h2><p className="mt-1 text-sm text-slate-500">Inhalte auf der Website und im Login-Footer pflegen.</p><div className="mt-5 space-y-3"><Link to="/admin/seiten" className="group flex items-center gap-4 rounded-xl border border-slate-200 p-4 transition hover:border-[#0053a0]/30 hover:bg-[#0053a0]/5"><span className="inline-flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-[#0053a0]/10 text-[#0053a0]"><FileText className="h-5 w-5" /></span><span><span className="block font-semibold text-slate-800">Seiten</span><span className="mt-1 block text-sm text-slate-500">Impressum, Datenschutz und Kontakt.</span></span></Link><Link to="/admin/footer-links" className="group flex items-center gap-4 rounded-xl border border-slate-200 p-4 transition hover:border-[#0053a0]/30 hover:bg-[#0053a0]/5"><span className="inline-flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-[#0053a0]/10 text-[#0053a0]"><Link2 className="h-5 w-5" /></span><span><span className="block font-semibold text-slate-800">Footer</span><span className="mt-1 block text-sm text-slate-500">Links für die Login-Seite verwalten.</span></span></Link></div></section></div><p className="border-t border-slate-200 px-4 py-3 text-sm text-slate-600 sm:px-6">Version {version ?? 'unbekannt'}</p></section></div><ConfirmationDialog isOpen={question !== null} title="Löschfrist verkürzen?" description={`${question?.shorter.join('; ')}. Ältere Daten löscht die Anwendung beim nächsten täglichen Lauf endgültig.`} confirmLabel="Verkürzen und speichern" onCancel={() => setQuestion(null)} onConfirm={() => { if (question) void save(question.next) }} /><ProtectedSideMenu isOpen={isSideMenuOpen} onClose={() => setIsSideMenuOpen(false)} /></main>
}
export default AdminSettingsPage
