import type { ReactNode } from 'react'
import type { Fahrgast } from '../../../types/Fahrgast'
import { toTelHref } from '../../dashboard/utils/phoneLink'

type PassengerTableProps = {
  filteredGuests: Fahrgast[]
  isLoading: boolean
  loadError: string
  selectedGuestId: number | null
  onSelectedGuestIdChange: (guestId: number | null) => void
}

export function PassengerTable({
  filteredGuests,
  isLoading,
  loadError,
  selectedGuestId,
  onSelectedGuestIdChange,
}: PassengerTableProps) {
  function renderPhoneLink(phoneNumber: string): ReactNode {
    const href = toTelHref(phoneNumber)
    if (!href) {
      return phoneNumber || '-'
    }

    return (
      <a className="inline-block max-w-full py-2.5 font-medium text-[#0053a0] underline-offset-2 hover:underline" href={href}>
        {phoneNumber}
      </a>
    )
  }

  function renderEmailLink(email: string): ReactNode {
    if (!email) {
      return '-'
    }

    return (
      <a className="inline-flex min-h-11 min-w-40 items-center break-all font-medium text-[#0053a0] underline-offset-2 hover:underline" href={`mailto:${email}`}>
        {email}
      </a>
    )
  }

  return (
    <>
      <div className="space-y-3 p-3 md:hidden">
        {isLoading ? (
          <div className="rounded-2xl border border-slate-200 bg-slate-50 px-4 py-6 text-center text-sm text-slate-500">
            {'Fahrg\u00e4ste werden geladen...'}
          </div>
        ) : filteredGuests.length > 0 ? (
          filteredGuests.map((guest) => {
            const isSelected = selectedGuestId === guest.id
            const initiativeName = guest.initiativeName || '-'

            return (
              <article
                key={guest.id}
                className={`rounded-2xl border p-4 shadow-sm transition ${
                  isSelected
                    ? 'border-[#0053a0] bg-[#0053a0]/5'
                    : guest.aktiv
                      ? 'border-slate-200 bg-white'
                      : 'border-red-200 bg-red-50 text-red-700'
                }`}
              >
                <div className="flex items-start justify-between gap-3 narrow:flex-wrap">
                  <div className="min-w-0">
                    <h2 className="break-words text-lg font-semibold text-slate-900">
                      {guest.vorname} {guest.nachname}
                    </h2>
                    <p className="mt-1 break-words text-sm leading-5 text-slate-600">{guest.adresse || '-'}</p>
                  </div>
                  <button
                    type="button"
                    onClick={() => onSelectedGuestIdChange(isSelected ? null : guest.id)}
                    className={`min-h-11 shrink-0 rounded-xl px-3 py-2 text-sm font-semibold transition ${
                      isSelected
                        ? 'bg-[#0053a0] text-white'
                        : 'border border-slate-300 bg-white text-slate-700 hover:bg-slate-50'
                    }`}
                  >
                    {isSelected ? 'Ausgew\u00e4hlt' : 'Details'}
                  </button>
                </div>

                <dl className="mt-4 grid grid-cols-1 gap-3 text-sm">
                  <div>
                    <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Telefon</dt>
                    <dd className="mt-1 break-words text-slate-800">{renderPhoneLink(guest.telefonnummer)}</dd>
                  </div>

                  <div>
                    <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Festnetznummer</dt>
                    <dd className="mt-1 break-words text-slate-800">{renderPhoneLink(guest.festnetznummer)}</dd>
                  </div>

                  <div>
                    <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Handynummer</dt>
                    <dd className="mt-1 break-words text-slate-800">{renderPhoneLink(guest.handynummer)}</dd>
                  </div>

                  {guest.email ? (
                    <div>
                      <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">E-Mail</dt>
                      <dd className="mt-1 text-slate-800">{renderEmailLink(guest.email)}</dd>
                    </div>
                  ) : null}

                  <div>
                    <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Initiative</dt>
                    <dd className="mt-1 break-words text-slate-800">{initiativeName}</dd>
                  </div>

                  {guest.bemerkung ? (
                    <div>
                      <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Bemerkungen</dt>
                      <dd className="mt-1 break-words text-slate-800">{guest.bemerkung}</dd>
                    </div>
                  ) : null}

                  {guest.hinweise ? (
                    <div>
                      <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Hinweise</dt>
                      <dd className="mt-1 break-words text-slate-800">{guest.hinweise}</dd>
                    </div>
                  ) : null}
                </dl>
              </article>
            )
          })
        ) : (
          <div className="rounded-2xl border border-slate-200 bg-slate-50 px-4 py-6 text-center text-sm text-slate-500">
            {loadError || 'Kein Fahrgast vorhanden.'}
          </div>
        )}
      </div>

      <div className="hidden overflow-x-auto md:block">
        <table className="w-full border-collapse text-sm">
          <thead>
            <tr className="border-b border-slate-200 bg-slate-50">
              <th className="px-4 py-3 text-left font-semibold text-slate-700">Auswahl</th>
              <th className="px-4 py-3 text-left font-semibold text-slate-700">Vorname</th>
              <th className="px-4 py-3 text-left font-semibold text-slate-700">Nachname</th>
              <th className="px-4 py-3 text-left font-semibold text-slate-700">Adresse</th>
              <th className="px-4 py-3 text-left font-semibold text-slate-700">Telefonnummer</th>
              <th className="px-4 py-3 text-left font-semibold text-slate-700">Festnetznummer</th>
              <th className="px-4 py-3 text-left font-semibold text-slate-700">Handynummer</th>
              <th className="px-4 py-3 text-left font-semibold text-slate-700">E-Mail</th>
              <th className="px-4 py-3 text-left font-semibold text-slate-700">Initiative</th>
              <th className="px-4 py-3 text-left font-semibold text-slate-700">Hinweise</th>
              <th className="px-4 py-3 text-left font-semibold text-slate-700">Bemerkungen</th>
            </tr>
          </thead>
          <tbody>
            {isLoading ? (
              <tr>
                <td className="px-4 py-6 text-center text-sm text-slate-500" colSpan={11}>
                  {'Fahrg\u00e4ste werden geladen...'}
                </td>
              </tr>
            ) : filteredGuests.length > 0 ? (
              filteredGuests.map((guest) => (
                <tr
                  key={guest.id}
                  className={`border-b border-slate-100 transition ${guest.aktiv ? '' : 'bg-red-50 text-red-700'}`}
                >
                  <td className="px-4 py-1">
                    {/* The label makes the box easy to hit on a tablet. */}
                    <label className="flex h-11 w-11 cursor-pointer items-center justify-center">
                      <input
                        type="checkbox"
                        checked={selectedGuestId === guest.id}
                        onChange={(event) => onSelectedGuestIdChange(event.target.checked ? guest.id : null)}
                        aria-label={`${guest.vorname} ${guest.nachname} auswählen`}
                        className="h-4 w-4"
                      />
                    </label>
                  </td>
                  <td className="px-4 py-3">{guest.vorname}</td>
                  <td className="px-4 py-3">{guest.nachname}</td>
                  <td className="px-4 py-3">{guest.adresse}</td>
                  <td className="px-4 py-1">{renderPhoneLink(guest.telefonnummer)}</td>
                  <td className="px-4 py-1">{renderPhoneLink(guest.festnetznummer)}</td>
                  <td className="px-4 py-1">{renderPhoneLink(guest.handynummer)}</td>
                  <td className="px-4 py-1">{renderEmailLink(guest.email)}</td>
                  <td className="px-4 py-3">{guest.initiativeName || '-'}</td>
                  <td className="px-4 py-3">{guest.hinweise || '-'}</td>
                  <td className="px-4 py-3">{guest.bemerkung || '-'}</td>
                </tr>
              ))
            ) : (
              <tr>
                <td className="px-4 py-6 text-center text-sm text-slate-500" colSpan={11}>
                  {loadError || 'Kein Fahrgast vorhanden.'}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </div>
    </>
  )
}
