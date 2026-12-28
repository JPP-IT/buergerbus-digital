import { useEffect, useMemo, useState } from 'react'
import { AlertTriangle, CheckCircle2, Menu, Pencil, Plus, Power, Search, TriangleAlert } from 'lucide-react'
import { AnswerInSight } from '../components/AnswerInSight'
import ProtectedSideMenu from '../components/ProtectedSideMenu'
import { NotificationFormDialog } from '../features/notifications/components/NotificationFormDialog'
import { audiences, priorities } from '../features/notifications/labels'
import { getInitiativen } from '../services/initiativeApi'
import { getAdminNotifications, setAdminNotificationActive, type AdminNotification } from '../services/adminNotificationApi'
import type { Initiative } from '../types/Initiative'
import { formatMoment } from '../utils/berlinTime'

function status(item: AdminNotification) { const now = Date.now(); if (!item.isActive) return 'Deaktiviert'; if (new Date(item.validFromUtc).getTime() > now) return 'Geplant'; if (item.validUntilUtc && new Date(item.validUntilUtc).getTime() <= now) return 'Abgelaufen'; return 'Aktiv' }
function statusClass(value: string) { return value === 'Aktiv' ? 'bg-emerald-50 text-emerald-700' : value === 'Geplant' ? 'bg-amber-50 text-amber-700' : 'bg-slate-100 text-slate-600' }

function AdminNotificationsPage() {
  const [menu, setMenu] = useState(false)
  const [items, setItems] = useState<AdminNotification[]>([])
  const [initiatives, setInitiatives] = useState<Initiative[]>([])
  // null as the notification adds a new one.
  const [dialog, setDialog] = useState<{ notification: AdminNotification | null } | null>(null)
  const [query, setQuery] = useState('')
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const sorted = useMemo(() => [...items].sort((a, b) => new Date(b.updatedAtUtc ?? b.createdAtUtc).getTime() - new Date(a.updatedAtUtc ?? a.createdAtUtc).getTime()), [items])
  const filtered = useMemo(() => sorted.filter((item) => `${item.title} ${item.message} ${audiences[item.audience]} ${item.initiativeName ?? ''}`.toLowerCase().includes(query.trim().toLowerCase())), [query, sorted])

  async function load() { setLoading(true); try { const [notifications, loadedInitiatives] = await Promise.all([getAdminNotifications(), getInitiativen()]); setItems(notifications); setInitiatives(loadedInitiatives) } catch (err) { setError(err instanceof Error ? err.message : 'Daten konnten nicht geladen werden.') } finally { setLoading(false) } }
  useEffect(() => { void load() }, [])
  function openDialog(notification: AdminNotification | null) { setError(''); setNotice(''); setDialog({ notification }) }
  // In this order the list never offers what it was before, and the button that opened the dialog gets the focus back.
  async function handleSaved() { await load(); setNotice('Mitteilung gespeichert.'); setDialog(null) }
  async function toggle(item: AdminNotification) {
    setError('')
    setNotice('')
    try {
      await setAdminNotificationActive(item.id, !item.isActive)
      // The row can be used before the list is there again, and editing it would bring back the old state.
      setItems((current) => current.map((entry) => entry.id === item.id ? { ...entry, isActive: !item.isActive } : entry))
      setNotice(item.isActive ? 'Mitteilung deaktiviert.' : 'Mitteilung aktiviert.')
      await load()
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Status konnte nicht geändert werden.')
    }
  }

  return <main className="min-h-screen bg-slate-100 text-slate-900"><header className="border-b border-slate-200 bg-white/95 px-4 py-3 shadow-sm backdrop-blur sm:px-6"><button type="button" onClick={() => setMenu(true)} className="inline-flex h-11 w-11 items-center justify-center rounded-xl border border-slate-200 text-slate-600 transition hover:bg-slate-50" aria-label="Navigation öffnen"><Menu className="h-5 w-5" /></button></header><div className="p-3 sm:p-4 lg:p-6"><section className="overflow-hidden rounded-2xl border border-slate-200 bg-white shadow-sm sm:rounded-3xl"><div className="border-b border-slate-200 p-4 sm:p-6"><div className="flex flex-wrap items-start justify-between gap-4"><div className="min-w-0"><p className="text-sm font-semibold uppercase tracking-[.2em] text-[#0053a0] narrow:tracking-normal">Administration</p><h1 className="mt-1 text-3xl font-bold tracking-tight text-slate-800 sm:text-4xl">Benachrichtigungen</h1><p className="mt-2 text-sm text-slate-500">Mitteilungen für Nutzer und Dashboard verwalten.</p></div><button type="button" onClick={() => openDialog(null)} className="inline-flex min-h-11 items-center gap-2 rounded-xl bg-[#0053a0] px-4 py-2 text-sm font-semibold text-white transition hover:brightness-110"><Plus className="h-4 w-4" />Neue Mitteilung</button></div><div className="relative mt-5"><Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" /><input value={query} onChange={(event) => setQuery(event.target.value)} aria-label="Mitteilungen suchen" placeholder="Suche nach Titel, Zielgruppe oder Inhalt ..." className="min-h-11 w-full rounded-xl border border-slate-300 py-2 pl-9 pr-3 text-sm text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15" /></div></div>{error ? <AnswerInSight role="alert" className="border-b border-rose-200 bg-rose-50 px-5 py-3 text-sm text-rose-800 sm:px-6">{error}</AnswerInSight> : null}<div role="status">{notice ? <AnswerInSight className="border-b border-emerald-200 bg-emerald-50 px-5 py-3 text-sm text-emerald-800 sm:px-6">{notice}</AnswerInSight> : null}</div><div className="p-4 sm:p-6">{loading && items.length === 0 ? <div className="rounded-2xl border border-slate-200 bg-slate-50 p-4 text-sm text-slate-700">Lade Mitteilungen ...</div> : filtered.length === 0 ? <div className="rounded-2xl border border-slate-200 bg-slate-50 p-4 text-sm text-slate-700">{query.trim() ? 'Keine passenden Mitteilungen gefunden.' : 'Noch keine Mitteilungen vorhanden.'}</div> : <div className="overflow-x-auto rounded-2xl border border-slate-200"><table className="w-full min-w-[900px] border-collapse text-sm"><thead><tr className="border-b border-slate-200 bg-slate-50"><th className="px-4 py-3 text-left font-semibold text-slate-700">Titel</th><th className="px-4 py-3 text-left font-semibold text-slate-700">Zielgruppe</th><th className="px-4 py-3 text-left font-semibold text-slate-700">Initiative</th><th className="px-4 py-3 text-left font-semibold text-slate-700">Priorität</th><th className="px-4 py-3 text-left font-semibold text-slate-700">Gültigkeit</th><th className="px-4 py-3 text-left font-semibold text-slate-700">Status</th><th className="px-4 py-3 text-right font-semibold text-slate-700">Aktionen</th></tr></thead><tbody>{filtered.map((item) => <tr key={item.id} className="border-b border-slate-100 transition hover:bg-slate-50"><td className="max-w-[240px] px-4 py-3 font-medium text-slate-800"><span className="block truncate" data-may-truncate>{item.title}</span></td><td className="px-4 py-3 text-slate-700">{audiences[item.audience]}</td><td className="px-4 py-3 text-slate-700">{item.initiativeName ?? initiatives.find((initiative) => initiative.id === item.initiativeId)?.name ?? 'Global'}</td><td className="px-4 py-3 text-slate-700"><span className="inline-flex items-center gap-1.5">{item.priority === 'Critical' ? <TriangleAlert className="h-4 w-4 text-rose-600" /> : item.priority === 'Warning' ? <AlertTriangle className="h-4 w-4 text-amber-600" /> : <CheckCircle2 className="h-4 w-4 text-[#0053a0]" />}{priorities[item.priority]}</span></td><td className="px-4 py-3 text-slate-700 whitespace-nowrap">{formatMoment(item.validFromUtc)}<br /><span className="text-slate-500">bis {item.validUntilUtc ? formatMoment(item.validUntilUtc) : 'unbegrenzt'}</span></td><td className="px-4 py-3"><span className={`inline-flex rounded-full px-2 py-0.5 text-xs font-semibold ${statusClass(status(item))}`}>{status(item)}</span></td><td className="px-4 py-3 text-right"><button type="button" onClick={() => openDialog(item)} className="inline-flex h-11 w-11 items-center justify-center rounded-xl text-slate-600 transition hover:bg-slate-100" aria-label="Bearbeiten"><Pencil className="h-4 w-4" /></button><button type="button" onClick={() => void toggle(item)} className="ml-1 inline-flex h-11 w-11 items-center justify-center rounded-xl text-slate-600 transition hover:bg-slate-100" aria-label={item.isActive ? 'Deaktivieren' : 'Aktivieren'}><Power className="h-4 w-4" /></button></td></tr>)}</tbody></table></div>}</div></section></div>{dialog ? <NotificationFormDialog notification={dialog.notification} initiatives={initiatives} onClose={() => setDialog(null)} onSaved={handleSaved} /> : null}<ProtectedSideMenu isOpen={menu} onClose={() => setMenu(false)} /></main>
}

export default AdminNotificationsPage
