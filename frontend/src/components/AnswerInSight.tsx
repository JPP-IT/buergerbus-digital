import { useEffect, useRef, useState, type ComponentProps } from 'react'
import { pressedButton } from './pressedButton'

type AnswerInSightProps = ComponentProps<'div'> & {
  // Id of the box this is the answer to. Without it, it is the answer to a button.
  to?: string
}

// Whoever has ticked another box meanwhile has gone on.
function findPressed(to?: string) {
  const control = pressedButton()
  return (to ? control?.id === to : control?.matches('button')) ? control : null
}

/**
 * The answer to a button that may be far away on the page. When it appears, the page scrolls just far enough to show
 * it. It moves nothing for somebody who has pressed no button or has gone on meanwhile, and nothing behind a dialog.
 */
export function AnswerInSight({ to, className = '', ...props }: AnswerInSightProps) {
  const answerRef = useRef<HTMLDivElement>(null)
  const [round, setRound] = useState(0)

  // After a dialog has closed and given the focus back to its button, which scrolls too.
  useEffect(() => {
    function show() {
      const answer = answerRef.current
      const isCovered = Array.from(document.querySelectorAll('[role="dialog"]')).some((dialog) => !dialog.contains(answer))
      if (findPressed(to) && !isCovered) answer?.scrollIntoView({ block: 'nearest' })
    }
    show()
    // After Enter, Safari scrolls back to the field when it draws the next frame.
    let frame = 0
    frame = requestAnimationFrame(() => { frame = requestAnimationFrame(show) })
    return () => cancelAnimationFrame(frame)
  }, [to, round])

  // The same mistake once more brings the same message, and nothing on the page changes. Drawn anew, it comes into
  // sight again, and screen readers tell it again.
  useEffect(() => {
    const control = findPressed(to)
    const showAgain = () => requestAnimationFrame(() => requestAnimationFrame(() => setRound((current) => current + 1)))
    control?.addEventListener('click', showAgain)
    return () => control?.removeEventListener('click', showAgain)
  }, [to])

  return <div key={round} ref={answerRef} {...props} className={`scroll-my-3 ${className}`} />
}
