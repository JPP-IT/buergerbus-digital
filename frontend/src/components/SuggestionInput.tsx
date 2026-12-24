import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { NO_AUTOFILL } from '../utils/autofill'

// Longer than the time between the two clicks of a double click. If the form scrolled at once, the second one
// would hit a suggestion.
const SCROLL_DELAY_MS = 400

type SuggestionInputProps<Item extends { key: number }> = {
  /** Around the field, so that a click on it leads there. Without one, name says what the field is for. */
  label?: ReactNode
  labelClassName?: string
  name?: string
  listLabel: string
  value: string
  /** What was typed. A suggestion that is chosen goes to onChoose. */
  onChange: (value: string) => void
  onChoose: (item: Item) => void
  /** Only asked for while the list is open. */
  suggest: (query: string) => Item[]
  renderItem: (item: Item) => ReactNode
  /** For fields that only take a suggestion: the first one is marked at once, and Enter takes it. */
  marksFirst?: boolean
  opensOnFocus?: boolean
  placeholder: string
  className: string
}

/** A text field with a list of suggestions, by mouse, touch and keyboard. */
export function SuggestionInput<Item extends { key: number }>({
  label, labelClassName, name, listLabel, value, onChange, onChoose, suggest, renderItem, marksFirst = false, opensOnFocus = true, placeholder, className,
}: SuggestionInputProps<Item>) {
  const listId = useId()
  const inputRef = useRef<HTMLInputElement>(null)
  const listRef = useRef<HTMLUListElement>(null)
  const [isOpen, setIsOpen] = useState(false)
  // Otherwise only the arrow keys mark an entry, so Enter never replaces what was typed by surprise.
  const firstIndex = marksFirst ? 0 : -1
  const [activeIndex, setActiveIndex] = useState(firstIndex)
  const [isMarkedByKey, setIsMarkedByKey] = useState(false)
  const suggestions = isOpen ? suggest(value) : []
  const active = suggestions[activeIndex]
  const optionId = (item: Item) => `${listId}-${item.key}`
  const activeId = active ? optionId(active) : undefined

  // At the lower edge of the form the list would be hidden. If there is no room for both, the field stays in sight.
  useEffect(() => {
    if (suggestions.length === 0) return
    const timer = window.setTimeout(() => {
      listRef.current?.scrollIntoView({ block: 'nearest' })
      inputRef.current?.scrollIntoView({ block: 'nearest' })
    }, SCROLL_DELAY_MS)
    return () => window.clearTimeout(timer)
  }, [suggestions.length])

  // Not for the one that is marked when the list opens, see SCROLL_DELAY_MS.
  useEffect(() => {
    if (activeId && isMarkedByKey) document.getElementById(activeId)?.scrollIntoView({ block: 'nearest' })
  }, [activeId, isMarkedByKey])

  function toggle(open: boolean) {
    setIsOpen(open)
    setActiveIndex(firstIndex)
    setIsMarkedByKey(false)
  }

  function choose(item: Item) {
    onChoose(item)
    toggle(false)
  }

  function handleKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      setIsMarkedByKey(true)
      if (!isOpen) {
        // The first press shows the list, and marks an entry unless one is marked anyway.
        const count = suggest(value).length
        setIsOpen(true)
        setActiveIndex(event.key === 'ArrowDown' ? 0 : count - 1)
        return
      }
      const last = suggestions.length - 1
      setActiveIndex(event.key === 'ArrowDown'
        ? (activeIndex < last ? activeIndex + 1 : 0)
        : (activeIndex > 0 ? activeIndex - 1 : last))
    } else if (event.key === 'Enter' && active) {
      event.preventDefault()
      choose(active)
    } else if (event.key === 'Escape') {
      toggle(false)
    }
  }

  const input = (
    <input
      ref={inputRef}
      type="text"
      role="combobox"
      aria-label={name}
      autoComplete={NO_AUTOFILL}
      aria-autocomplete="list"
      aria-expanded={suggestions.length > 0}
      aria-controls={suggestions.length > 0 ? listId : undefined}
      aria-activedescendant={activeId}
      value={value}
      placeholder={placeholder}
      className={className}
      onChange={(event) => {
        onChange(event.target.value)
        toggle(true)
      }}
      onFocus={() => toggle(opensOnFocus)}
      onBlur={() => toggle(false)}
      onKeyDown={handleKeyDown}
    />
  )

  return (
    <div className="relative">
      {label ? <label className={labelClassName}>{label}{input}</label> : input}
      {suggestions.length > 0 ? (
        // Above the fields below, so that nothing moves when it closes. The focus stays in the field.
        <ul
          ref={listRef}
          id={listId}
          role="listbox"
          aria-label={listLabel}
          // A list that scrolls would be a stop for the Tab key, and closing it would take the focus away.
          tabIndex={-1}
          onMouseDown={(event) => event.preventDefault()}
          className="absolute inset-x-0 top-full z-20 mt-1 max-h-56 overflow-y-auto rounded-xl border border-slate-300 bg-white shadow-xl"
        >
          {suggestions.map((item, index) => (
            <li
              key={item.key}
              id={optionId(item)}
              role="option"
              aria-selected={index === activeIndex}
              onClick={() => choose(item)}
              className={`min-h-11 cursor-pointer border-b border-slate-100 px-3 py-2 text-left text-sm font-normal last:border-b-0 hover:bg-slate-100 [overflow-wrap:anywhere] ${index === activeIndex ? 'bg-slate-200' : ''}`}
            >
              {renderItem(item)}
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  )
}
