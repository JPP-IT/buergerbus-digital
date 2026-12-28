import { useEffect, useRef, useState } from 'react'
import { ArrowLeft, Eye, Menu, Pencil, RotateCcw, Save, Send } from 'lucide-react'
import { Link } from 'react-router-dom'
import { AnswerInSight } from '../components/AnswerInSight'
import { DialogFrame } from '../components/dialogs/DialogFrame'
import ProtectedSideMenu from '../components/ProtectedSideMenu'
import { INPUT_LIMITS } from '../config/inputLimits'
import { ui } from '../design/ui'
import { RentalError } from '../features/rentals/components/RentalDialog'
import { apiFetch } from '../services/httpClient'
import { readErrorMessage } from '../services/errorMessage'
import { formatMoment } from '../utils/berlinTime'

type Template = { id: number; templateType: string; displayName: string; description: string; allowedPlaceholders: string[]; requiredPlaceholders: string[]; subject: string; heading: string; intro: string; body: string; closing: string; signature: string; footer: string; updatedAtUtc: string }
// "change" is saving and resetting.
type Action = 'change' | 'preview' | 'test'
type Preview = { subject: string; html: string; plainText: string }

const contentFields: (keyof Template)[] = ['subject', 'heading', 'intro', 'body', 'closing']
const senderFields: (keyof Template)[] = ['signature', 'footer']
const fieldLabels: Record<keyof Template, string> = { id: 'ID', templateType: 'Vorlagentyp', displayName: 'Anzeigename', description: 'Beschreibung', allowedPlaceholders: 'Erlaubte Platzhalter', requiredPlaceholders: 'Erforderliche Platzhalter', subject: 'Betreff', heading: 'Überschrift', intro: 'Einleitung', body: 'Haupttext', closing: 'Abschluss', signature: 'Signatur', footer: 'Fußzeile', updatedAtUtc: 'Letzte Änderung' }
const fieldClass = 'mt-1 min-h-20 w-full rounded-xl border border-slate-300 bg-white px-3 py-2 text-sm font-normal text-slate-700 outline-none transition focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15'

function formatUpdatedAt(value: string | undefined) {
  if (!value) return 'Standardvorlage'
  const date = new Date(value)
  if (Number.isNaN(date.getTime()) || date.getFullYear() <= 1) return 'Standardvorlage'
  return formatMoment(value, { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })
}

export default function EmailTemplatesPage() {
  const [menu, setMenu] = useState(false)
  const [items, setItems] = useState<Template[]>([])
  const [edit, setEdit] = useState<Template | null>(null)
  const [preview, setPreview] = useState<Preview | null>(null)
  const [test, setTest] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [loading, setLoading] = useState(true)
  const [isSaving, setIsSaving] = useState(false)
  const running = useRef(new Set<Action>())
  const previewRequest = useRef<AbortController | null>(null)

  const load = async () => {
    setLoading(true)
    try {
      const response = await apiFetch('/api/v1/admin/email/templates')
      if (!response.ok) throw new Error('Vorlagen konnten nicht geladen werden.')
      setItems(await response.json())
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : 'Vorlagen konnten nicht geladen werden.')
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => { void load() }, [])

  const openTemplate = (template: Template) => {
    setError('')
    setNotice('')
    setEdit(template)
  }

  const closeTemplate = () => {
    if (isSaving) return
    previewRequest.current?.abort()
    // The answer to a test mail has been read in the window.
    setError('')
    setNotice('')
    setEdit(null)
  }

  // A second click while the first one is on its way would send it again. A change closes the window, so nothing else
  // starts during it; a test mail on its way does not keep anybody from saving.
  const run = async (name: Action, action: () => Promise<void>) => {
    if (running.current.has(name) || running.current.has('change')) return
    running.current.add(name)
    setError('')
    setNotice('')
    try {
      await action()
    } catch (exception) {
      if (exception instanceof DOMException && exception.name === 'AbortError') return
      setError(exception instanceof Error ? exception.message : 'Das hat nicht geklappt. Bitte versuche es noch einmal.')
    } finally {
      running.current.delete(name)
      if (name === 'change') setIsSaving(false)
    }
  }

  // Without a preview still on its way: it would lie over the list later on.
  const startChange = () => {
    previewRequest.current?.abort()
    setIsSaving(true)
  }

  // In this order the list never offers what it was before, and the button that opened the window gets the focus back.
  const finishChange = async (message: string) => {
    await load()
    setNotice(message)
    setEdit(null)
  }

  const save = async () => {
    if (!edit) return
    startChange()
    const response = await apiFetch(`/api/v1/admin/email/templates/${edit.templateType}`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(edit) })
    if (!response.ok) { setError(await readErrorMessage(response, 'Die Vorlage konnte nicht gespeichert werden.')); return }
    await finishChange('Vorlage gespeichert.')
  }

  const reset = async (type: string) => {
    if (!confirm('Vorlage auf den Standard zurücksetzen?')) return
    startChange()
    const response = await apiFetch(`/api/v1/admin/email/templates/${type}/reset`, { method: 'POST' })
    if (!response.ok) { setError(await readErrorMessage(response, 'Die Vorlage konnte nicht zurückgesetzt werden.')); return }
    await finishChange('Standardvorlage aktiviert.')
  }

  // The preview and the test mail take what is in the form, so a change can be checked before it is saved.
  const showPreview = async () => {
    if (!edit) return
    const { signal } = previewRequest.current = new AbortController()
    const response = await apiFetch(`/api/v1/admin/email/templates/${edit.templateType}/preview`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(edit), signal })
    if (!response.ok) { setError(await readErrorMessage(response, 'Die Vorschau konnte nicht geladen werden.')); return }
    setPreview(await response.json())
  }

  const sendTest = async () => {
    if (!edit || !test) return
    const response = await apiFetch(`/api/v1/admin/email/templates/${edit.templateType}/test-send`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ email: test, template: edit }) })
    if (!response.ok) { setError(await readErrorMessage(response, 'Die Testmail konnte nicht verschickt werden.')); return }
    setNotice('Die Testmail wurde zur Versandwarteschlange hinzugefügt.')
    setTest('')
  }

  return <main className="min-h-screen bg-slate-100 text-slate-900">
    <header className="border-b border-slate-200 bg-white/95 px-4 py-3 shadow-sm backdrop-blur sm:px-6">
      <button type="button" onClick={() => setMenu(true)} className="inline-flex h-11 w-11 items-center justify-center rounded-xl border border-slate-200 text-slate-600 transition hover:bg-slate-50" aria-label="Navigation öffnen"><Menu className="h-5 w-5" /></button>
    </header>
    <div className="p-3 sm:p-4 lg:p-6">
      <header className="mb-6 px-1 sm:px-2">
        <Link to="/admin/email" className="inline-flex min-h-11 items-center gap-2 text-sm font-semibold text-[#0053a0] transition hover:underline"><ArrowLeft className="h-4 w-4" />Zurück zu E-Mail</Link>
        <p className="mt-4 text-sm font-semibold uppercase tracking-[.2em] text-[#0053a0] narrow:tracking-normal">Administration / E-Mail / Vorlagen</p>
        <h1 className="mt-1 text-3xl font-bold tracking-tight text-slate-800 sm:text-4xl">E-Mail-Vorlagen</h1>
        <p className="mt-2 text-sm text-slate-600">Automatische E-Mails bearbeiten, prüfen und als Test versenden.</p>
      </header>

      {error && !edit ? <AnswerInSight role="alert" className="mb-6 flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-800"><span>{error}</span><button type="button" onClick={() => { setError(''); void load() }} className="min-h-11 rounded-xl border border-rose-200 px-3 py-2 text-sm font-semibold">Erneut laden</button></AnswerInSight> : null}
      <div role="status">{notice && !edit ? <AnswerInSight className="mb-6 rounded-2xl border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-800">{notice}</AnswerInSight> : null}</div>

      <section className="overflow-hidden rounded-2xl border border-slate-200 bg-white shadow-sm sm:rounded-3xl">
        <div className="flex flex-wrap items-start justify-between gap-3 border-b border-slate-200 p-4 sm:p-6">
          <div><h2 className="text-xl font-bold text-slate-800">Automatische Vorlagen</h2><p className="mt-1 text-sm text-slate-500">Diese Vorlagen werden für systemseitig versendete E-Mails verwendet.</p></div>
          <span className="rounded-full bg-slate-100 px-3 py-1 text-sm font-semibold text-slate-700">{items.length} Vorlagen</span>
        </div>
        <div className="p-4 sm:p-6">
          {loading && items.length === 0 ? <div className="space-y-3">{[1, 2, 3].map((row) => <div key={row} className="h-20 animate-pulse rounded-xl bg-slate-100" />)}</div> : null}
          {!loading && items.length === 0 ? <div className="rounded-2xl border border-dashed border-slate-300 bg-slate-50 px-4 py-10 text-center"><p className="font-semibold text-slate-800">Keine Vorlagen gefunden</p><p className="mt-1 text-sm text-slate-500">Die Übersicht wird angezeigt, sobald Vorlagen verfügbar sind.</p></div> : null}
          {items.length > 0 ? <>
            <div className="hidden overflow-x-auto md:block"><table className="w-full min-w-[760px] border-collapse text-sm"><thead><tr className="border-b border-slate-200 bg-slate-50 text-left text-slate-600"><th className="px-4 py-3 font-semibold">Vorlage</th><th className="px-4 py-3 font-semibold">Betreff</th><th className="px-4 py-3 font-semibold">Status</th><th className="px-4 py-3 font-semibold">Letzte Änderung</th><th className="px-4 py-3 text-right font-semibold">Aktionen</th></tr></thead><tbody>{items.map((item) => <tr key={item.templateType} className="border-b border-slate-100 transition hover:bg-slate-50"><td className="px-4 py-4"><span className="block font-semibold text-slate-800">{item.displayName}</span><span className="mt-1 block text-xs text-slate-500">{item.description}</span></td><td className="max-w-xl px-4 py-4 text-slate-700"><span className="block truncate">{item.subject || 'Standardvorlage'}</span></td><td className="px-4 py-4"><span className="rounded-full bg-slate-100 px-2.5 py-1 text-xs font-semibold text-slate-700">{item.id > 0 ? 'Angepasst' : 'Standard'}</span></td><td className="whitespace-nowrap px-4 py-4 text-slate-600">{formatUpdatedAt(item.updatedAtUtc)}</td><td className="px-4 py-4 text-right"><button type="button" onClick={() => openTemplate(item)} className="inline-flex min-h-11 items-center gap-2 rounded-xl border border-slate-300 px-3 py-2 text-sm font-semibold text-slate-700 transition hover:bg-slate-50"><Pencil className="h-4 w-4" />Bearbeiten</button></td></tr>)}</tbody></table></div>
            <div className="space-y-3 md:hidden">{items.map((item) => <article key={item.templateType} className="rounded-2xl border border-slate-200 p-4"><div className="flex items-start justify-between gap-3 narrow:flex-wrap"><div className="min-w-0"><h3 className="font-semibold text-slate-800">{item.displayName}</h3><p className="mt-1 text-xs text-slate-500">{item.description}</p></div><span className="shrink-0 rounded-full bg-slate-100 px-2.5 py-1 text-xs font-semibold text-slate-700">{item.id > 0 ? 'Angepasst' : 'Standard'}</span></div><p className="mt-4 text-sm text-slate-700">{item.subject || 'Standardvorlage'}</p><p className="mt-2 text-xs text-slate-500">{formatUpdatedAt(item.updatedAtUtc)}</p><button type="button" onClick={() => openTemplate(item)} className="mt-4 inline-flex min-h-11 items-center gap-2 rounded-xl border border-slate-300 px-3 py-2 text-sm font-semibold text-slate-700"><Pencil className="h-4 w-4" />Bearbeiten</button></article>)}</div>
          </> : null}
        </div>
      </section>
    </div>

    {edit ? <DialogFrame title={`${edit.displayName} bearbeiten`} width="max-w-6xl" onClose={closeTemplate}>
      <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4 sm:px-6">
        <p className="text-sm text-slate-500">Inhalte, Betreff und Platzhalter dieser automatischen E-Mail anpassen.</p>
        {/* The answer belongs to what was sent, so nothing changes until it is there. */}
        <fieldset disabled={isSaving} className="mt-4 grid min-w-0 grid-cols-1 gap-6 lg:grid-cols-[minmax(0,1fr)_260px]">
          <div className="space-y-6"><FieldGroup title="Inhalt" fields={contentFields} edit={edit} onChange={setEdit} /><FieldGroup title="Absender" fields={senderFields} edit={edit} onChange={setEdit} />
            <section className="rounded-2xl border border-slate-200 p-4"><h3 className="font-semibold text-slate-800">Testmail senden</h3><p className="mt-1 text-sm text-slate-500">Sendet die Vorlage an die angegebene E-Mail-Adresse.</p><div className="mt-3 flex flex-wrap gap-3"><input type="email" value={test} maxLength={INPUT_LIMITS.email} onChange={(event) => setTest(event.target.value)} aria-label="Empfänger der Testmail" placeholder="name@beispiel.de" className="min-h-11 min-w-0 flex-1 rounded-xl border border-slate-300 px-3 text-sm outline-none focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15" /><button type="button" disabled={!test} onClick={() => void run('test', sendTest)} className="inline-flex min-h-11 items-center gap-2 rounded-xl border border-slate-300 px-4 py-2 text-sm font-semibold text-slate-700 disabled:opacity-50"><Send className="h-4 w-4" />Testmail senden</button></div></section></div>
          <aside className="rounded-2xl border border-slate-200 bg-slate-50 p-4"><h3 className="font-semibold text-slate-800">Platzhalter</h3><p className="mt-1 text-sm text-slate-500">Ein Klick fügt den Platzhalter am Ende des Haupttexts ein.</p><div className="mt-4 flex flex-wrap gap-2">{edit.allowedPlaceholders.map((placeholder) => <button key={placeholder} type="button" onClick={() => setEdit({ ...edit, body: `${edit.body}${edit.body ? ' ' : ''}{{${placeholder}}}` })} className="min-h-11 max-w-full break-all rounded-lg border border-slate-300 bg-white px-2.5 py-1.5 text-xs font-semibold text-slate-700 hover:bg-slate-100">{`{{${placeholder}}}`}</button>)}</div>{edit.requiredPlaceholders.length > 0 ? <p className="mt-4 text-xs text-slate-500">Erforderlich: {edit.requiredPlaceholders.map((placeholder) => `{{${placeholder}}}`).join(', ')}</p> : null}</aside>
        </fieldset>
      </div>
      <div className="max-h-[60dvh] low-screen:max-h-none shrink-0 overflow-y-auto border-t border-slate-200 px-4 py-3 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:px-6">
        {error ? <RentalError>{error}</RentalError> : null}
        <div role="status">{notice ? <p className={`mb-3 rounded-xl border px-4 py-3 text-sm ${ui.success}`}>{notice}</p> : null}</div>
        <div className="flex flex-wrap items-center justify-between gap-3">
          <button type="button" onClick={() => void run('change', () => reset(edit.templateType))} aria-disabled={isSaving || undefined} className="inline-flex aria-disabled:opacity-60 min-h-11 items-center gap-2 rounded-xl border border-rose-200 px-4 py-2 narrow:px-2 text-sm font-semibold text-rose-700 hover:bg-rose-50"><RotateCcw className="h-4 w-4" />Standard wiederherstellen</button>
          <div className="flex flex-wrap justify-end gap-3">
            <button type="button" onClick={() => void run('preview', showPreview)} aria-disabled={isSaving || undefined} className={`inline-flex items-center gap-2 aria-disabled:opacity-60 ${ui.secondaryButton}`}><Eye className="h-4 w-4" />Vorschau</button>
            <button type="button" onClick={() => void run('change', save)} aria-disabled={isSaving || undefined} className={`inline-flex items-center gap-2 aria-disabled:opacity-60 ${ui.primaryButton}`}><Save className="h-4 w-4" />Speichern</button>
          </div>
        </div>
      </div>
    </DialogFrame> : null}
    {preview ? <DialogFrame title={`Vorschau: ${preview.subject}`} width="max-w-4xl" onClose={() => setPreview(null)}>
      <div className="min-h-0 flex-1 space-y-4 overflow-y-auto px-4 py-4 sm:px-6"><iframe title="Mail-Vorschau" sandbox="" srcDoc={preview.html} className="h-80 w-full rounded-xl border border-slate-200" /><pre className="whitespace-pre-wrap rounded-xl bg-slate-50 p-4 text-sm text-slate-700">{preview.plainText}</pre></div>
      <div className="flex shrink-0 flex-col border-t border-slate-200 px-4 py-3 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:flex-row sm:justify-end sm:px-6">
        <button type="button" onClick={() => setPreview(null)} className={ui.secondaryButton}>Schließen</button>
      </div>
    </DialogFrame> : null}
    <ProtectedSideMenu isOpen={menu} onClose={() => setMenu(false)} />
  </main>
}

function FieldGroup({ title, fields, edit, onChange }: { title: string; fields: (keyof Template)[]; edit: Template; onChange: (template: Template) => void }) {
  return <section><h3 className="text-base font-bold text-slate-800">{title}</h3><div className="mt-3 grid gap-4">{fields.map((field) => <label key={field} className="text-xs font-semibold uppercase tracking-wide text-slate-600">{fieldLabels[field]}<textarea value={edit[field] as string} maxLength={field === 'subject' ? INPUT_LIMITS.subject : INPUT_LIMITS.message} onChange={(event) => onChange({ ...edit, [field]: event.target.value })} className={fieldClass} /></label>)}</div></section>
}
