import type { Zieladresse } from '../../../types/Zieladresse'

type TargetAddressTableProps = {
  addresses: Zieladresse[]
  // Shown instead of the entries when there are none.
  emptyText: string
  selectedId: number | null
  onSelect: (id: number | null) => void
}

const columns = ['Auswahl', 'Bezeichnung', 'Adresse', 'Hinweise', 'Initiative']
// Long words and links wrap, and the line breaks of the hints stay.
const text = 'whitespace-pre-line [overflow-wrap:anywhere]'

/** Cards on a phone, a table on wider screens. */
export function TargetAddressTable({ addresses, emptyText, selectedId, onSelect }: TargetAddressTableProps) {
  return (
    <>
      <div className="space-y-3 p-3 md:hidden">
        {addresses.length === 0 ? (
          <p className="rounded-2xl border border-slate-200 bg-slate-50 px-4 py-6 text-center text-sm text-slate-600">{emptyText}</p>
        ) : addresses.map((item) => {
          const isSelected = item.id === selectedId
          return (
            <article
              key={item.id}
              className={`rounded-2xl border p-4 shadow-sm transition ${isSelected ? 'border-[#0053a0] bg-[#0053a0]/5' : 'border-slate-200 bg-white'}`}
            >
              <h2 className={`text-lg font-semibold text-slate-900 ${text}`}>{item.bezeichnung}</h2>
              <p className={`mt-1 text-sm leading-5 text-slate-600 ${text}`}>{item.adresse}</p>
              <dl className="mt-3 grid grid-cols-1 gap-3 text-sm">
                {item.hinweise ? (
                  <div>
                    <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Hinweise</dt>
                    <dd className={`mt-1 text-slate-800 ${text}`}>{item.hinweise}</dd>
                  </div>
                ) : null}
                <div>
                  <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Initiative</dt>
                  <dd className={`mt-1 text-slate-800 ${text}`}>{item.initiativeName || '-'}</dd>
                </div>
              </dl>
              <button
                type="button"
                aria-label={`${item.bezeichnung} ${isSelected ? 'ausgewählt' : 'auswählen'}`}
                onClick={() => onSelect(isSelected ? null : item.id)}
                className={`mt-4 min-h-11 w-full rounded-xl border px-3 py-2 text-sm font-semibold transition ${
                  isSelected ? 'border-[#0053a0] bg-[#0053a0] text-white' : 'border-slate-300 bg-white text-slate-700 hover:bg-slate-50'
                }`}
              >
                {isSelected ? 'Ausgewählt' : 'Auswählen'}
              </button>
            </article>
          )
        })}
      </div>

      <div className="hidden overflow-x-auto md:block">
        <table className="w-full border-collapse text-sm">
          <thead>
            <tr className="border-b border-slate-200 bg-slate-50">
              {columns.map((column) => <th key={column} scope="col" className="px-4 py-3 text-left font-semibold text-slate-700">{column}</th>)}
            </tr>
          </thead>
          <tbody>
            {addresses.length === 0 ? (
              <tr>
                <td className="px-4 py-6 text-center text-sm text-slate-600" colSpan={columns.length}>{emptyText}</td>
              </tr>
            ) : addresses.map((item) => {
              const isSelected = item.id === selectedId
              return (
                <tr key={item.id} className={`border-b border-slate-100 transition ${isSelected ? 'bg-[#0053a0]/5' : ''}`}>
                  <td className="px-4 py-1">
                    {/* The label makes the box easy to hit on a tablet. */}
                    <label className="flex h-11 w-11 cursor-pointer items-center justify-center">
                      <input
                        type="checkbox"
                        checked={isSelected}
                        onChange={() => onSelect(isSelected ? null : item.id)}
                        aria-label={`${item.bezeichnung} auswählen`}
                        className="h-4 w-4"
                      />
                    </label>
                  </td>
                  <td className={`min-w-32 px-4 py-3 font-medium text-slate-900 ${text}`}>{item.bezeichnung}</td>
                  <td className={`min-w-40 px-4 py-3 ${text}`}>{item.adresse}</td>
                  <td className={`min-w-32 px-4 py-3 ${text}`}>{item.hinweise || '-'}</td>
                  <td className={`min-w-32 px-4 py-3 ${text}`}>{item.initiativeName || '-'}</td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
    </>
  )
}
