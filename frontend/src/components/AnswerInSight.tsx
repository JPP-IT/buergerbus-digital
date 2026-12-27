import { useEffect, useRef, type ComponentProps } from 'react'
import { pressedButton } from './pressedButton'

type AnswerInSightProps = ComponentProps<'div'> & {
  // Id of the only control this is an answer to, where several can be on their way at once.
  to?: string
}

/**
 * The answer to a button that may be far away on the page. When it appears, the page scrolls just far enough to show
 * it. It moves nothing for somebody who has pressed no button or has gone on meanwhile, and nothing behind a dialog.
 */
export function AnswerInSight({ to, className = '', ...props }: AnswerInSightProps) {
  const answerRef = useRef<HTMLDivElement>(null)

  // After a dialog has closed and given the focus back to its button, which scrolls too.
  useEffect(() => {
    const answer = answerRef.current
    const button = pressedButton()
    if (!answer || (to && button?.id !== to)) return

    function show() {
      const isCovered = Array.from(document.querySelectorAll('[role="dialog"]')).some((dialog) => !dialog.contains(answer))
      if (pressedButton() && !isCovered) answer?.scrollIntoView({ block: 'nearest' })
    }
    show()

    // The same mistake once more brings the same message, and nothing on the page changes.
    const showAgain = () => requestAnimationFrame(() => requestAnimationFrame(show))
    button?.addEventListener('click', showAgain)
    return () => button?.removeEventListener('click', showAgain)
  }, [to])

  return <div ref={answerRef} {...props} className={`scroll-my-3 ${className}`} />
}
