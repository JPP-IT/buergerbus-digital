import { useCallback, useRef, useState } from 'react'
import { NotFoundError, RideChangedError } from '../../services/fahrtApi'
import { mergeEntry, type EntryMerge, type Field } from '../../utils/mergeFields'

/** An entry as a form shows it, with the version the server gave it. */
export type OpenedEntry<T> = { form: T; version: string }

export type EntryChange = Omit<EntryMerge<unknown>, 'form'> & { message: string }

// As long as the second half of a double click may take.
const DOUBLE_CLICK_MS = 400

/**
 * What a form was opened with. Whoever saves names the version, and the server refuses an older one (F13). Then the
 * own changes go into the current state, and saving again is up to the user, who sees what has changed.
 */
export function useOpenedEntry<T>(fields: Field<T>[], initial: OpenedEntry<T> | null = null) {
  const opened = useRef(initial)
  const [change, setChange] = useState<EntryChange | null>(null)

  const open = useCallback((entry: OpenedEntry<T> | null) => {
    opened.current = entry
    setChange(null)
  }, [])
  const version = useCallback(() => opened.current?.version, [])

  /**
   * After saving was refused: loads the current state and says how the form goes on from there. It has to stay locked
   * until then. Throws what there is to say when the reason is another one or nothing could be loaded.
   */
  async function goOnFromCurrent(reason: unknown, form: T, load: () => Promise<OpenedEntry<T>>): Promise<T> {
    const base = opened.current
    if (!(reason instanceof RideChangedError) || !base) throw reason

    const current = await load().catch((problem: unknown) => {
      throw problem instanceof NotFoundError
        ? problem
        : new Error(`${reason.message} Der aktuelle Stand konnte nicht geladen werden. Bitte versuche es noch einmal.`, { cause: problem })
    })
    const { form: merged, ...differences } = mergeEntry(fields, base.form, form, current.form)
    opened.current = current
    setChange({ message: reason.message, ...differences })
    // The second click would save past the hint, before anybody can read it.
    await new Promise((resolve) => setTimeout(resolve, DOUBLE_CLICK_MS))
    return merged
  }

  return { open, version, goOnFromCurrent, change }
}
