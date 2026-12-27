import { useState } from 'react'
import { ui } from '../../../design/ui'
import type { BroadcastRecipient } from '../../../types/Notifications'

const SHOWN = 100

type RecipientPickerProps = {
  people: BroadcastRecipient[]
  chosen: number[]
  // Admins write to people of all initiatives.
  showInitiative: boolean
  onChange: (chosen: number[]) => void
}

/** Single people by name. Who is chosen stays chosen, also while a search does not show them. */
export function RecipientPicker({ people, chosen, showInitiative, onChange }: RecipientPickerProps) {
  const [search, setSearch] = useState('')

  const describe = (person: BroadcastRecipient) => [person.roles.join(', '), showInitiative ? person.initiativeName : null].filter(Boolean).join(' · ')
  const term = search.trim().toLocaleLowerCase('de')
  const found = people.filter((person) => `${person.name} ${describe(person)}`.toLocaleLowerCase('de').includes(term))
  const toggle = (id: number) => onChange(chosen.includes(id) ? chosen.filter((item) => item !== id) : [...chosen, id])

  return (
    <div>
      <label className={ui.label}>
        Person suchen
        <input type="search" value={search} onChange={(event) => setSearch(event.target.value)} placeholder="Name oder Rolle" className={ui.field} />
      </label>
      <div role="group" aria-label="Personen" className="mt-2 max-h-72 overflow-y-auto rounded-xl border border-slate-200">
        {found.slice(0, SHOWN).map((person) => (
          <label key={person.id} className="flex min-h-11 items-center gap-3 border-b border-slate-100 px-3 py-2 text-sm text-slate-800 last:border-b-0 narrow:gap-2 narrow:px-2">
            <input type="checkbox" checked={chosen.includes(person.id)} onChange={() => toggle(person.id)} className="h-5 w-5 shrink-0 accent-[#0053a0]" />
            <span className="min-w-0 break-words">
              <span className="block font-medium">{person.name}</span>
              <span className="block text-xs text-slate-600">{describe(person)}</span>
            </span>
          </label>
        ))}
        {found.length === 0 ? <p className="px-3 py-3 text-sm text-slate-600">Keine aktive Person gefunden.</p> : null}
      </div>
      {found.length > SHOWN ? <p className="mt-2 text-sm text-slate-600">Hier stehen die ersten {SHOWN} von {found.length} Personen. Suche nach dem Namen, um die anderen zu finden.</p> : null}
    </div>
  )
}
