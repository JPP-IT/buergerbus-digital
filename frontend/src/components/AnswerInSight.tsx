import { useEffect, useRef, type ComponentProps } from 'react'

/**
 * The answer to a button that may be far away on the page. When it appears, the page scrolls just far enough to show
 * it. The same text once more needs another key, or the message has to go away in between.
 */
export function AnswerInSight({ className = '', ...props }: ComponentProps<'div'>) {
  const answerRef = useRef<HTMLDivElement>(null)
  // After a dialog has closed and given the focus back to its button, which scrolls too.
  useEffect(() => {
    answerRef.current?.scrollIntoView({ block: 'nearest' })
  }, [])

  return <div ref={answerRef} {...props} className={`scroll-my-3 ${className}`} />
}
