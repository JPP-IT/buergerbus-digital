import { useEffect, useRef } from 'react'
import { ui } from '../../design/ui'
import type { EntryChange } from './useOpenedEntry'

/**
 * Somebody else has saved the entry while it was open in a form (F13). It stands above the fields, which are checked
 * next, and scrolls with them: next to the buttons it would leave no room for the form on a small phone.
 */
export function ChangedMeanwhileNotice({ change, className }: { change: EntryChange | null; className: string }) {
  const noticeRef = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (!change) return
    // The focus alone would show the middle of a notice that is higher than the screen.
    noticeRef.current?.focus({ preventScroll: true })
    noticeRef.current?.scrollIntoView({ block: 'start' })
  }, [change])

  if (!change) return null
  const { message, hasOwnChanges, takenOver, changedByBoth } = change

  return (
    <div ref={noticeRef} role="alert" tabIndex={-1} className={`rounded-xl border px-4 py-3 text-sm outline-none ${ui.attention} ${className}`}>
      <p className="font-semibold">
        {message}{' '}
        {hasOwnChanges
          ? 'Der aktuelle Stand ist geladen, deine Eingaben sind noch da. Bitte prüfe alles und speichere noch einmal.'
          : 'Der aktuelle Stand ist geladen. Was du hier bisher geändert hast, steht schon darin.'}
      </p>
      {takenOver.length > 0 ? <p className="mt-2">Neu im Formular: {takenOver.join(', ')}</p> : null}
      {changedByBoth.length > 0 ? (
        <>
          <p className="mt-2">Hier hat auch jemand anderes etwas geändert. Im Formular steht deine Eingabe, gespeichert ist zurzeit:</p>
          <ul className="mt-1 list-disc space-y-1 pl-5">
            {changedByBoth.map((change) => <li key={change} className="break-words">{change}</li>)}
          </ul>
        </>
      ) : null}
    </div>
  )
}
