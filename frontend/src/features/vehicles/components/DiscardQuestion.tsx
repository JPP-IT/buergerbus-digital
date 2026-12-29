import type { MouseEvent } from 'react'
import { flushSync } from 'react-dom'
import { ConfirmationDialog } from '../../../components/dialogs/ConfirmationDialog'

type DiscardQuestionProps = {
  onCancel: () => void
  onDiscard: () => void
}

// The second click of a double click on a row was not meant for the question that lies over it by then.
const ignoreDoubleClick = (event: MouseEvent) => { if (event.detail > 1) event.stopPropagation() }

// Nor are the further clicks on the answer meant for what lies under it then. The next first click ends the watch.
const swallowFurtherClicks = (event: globalThis.MouseEvent) => {
  if (event.detail > 1) {
    event.stopPropagation()
    event.preventDefault()
  } else {
    window.removeEventListener('click', swallowFurtherClicks, true)
  }
}

/** Asked before another entry takes the place of what was begun in the form. */
export function DiscardQuestion({ onCancel, onDiscard }: DiscardQuestionProps) {
  return (
    // A key pressed in the question belongs to it, not to the dialog of the vehicle around it.
    <div onKeyDown={(event) => event.stopPropagation()} onMouseDownCapture={ignoreDoubleClick} onClickCapture={ignoreDoubleClick}>
      <ConfirmationDialog
        isOpen
        title="Eingaben verwerfen"
        description="Im Formular steht etwas, das noch nicht gespeichert ist. Es geht dabei verloren."
        confirmLabel="Eingaben verwerfen"
        onCancel={onCancel}
        onConfirm={() => {
          window.addEventListener('click', swallowFurtherClicks, true)
          // The question holds the focus until it is closed.
          flushSync(onCancel)
          onDiscard()
        }}
      />
    </div>
  )
}
