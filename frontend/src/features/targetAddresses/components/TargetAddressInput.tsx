import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import type { Zieladresse } from '../../../types/Zieladresse'
import { NO_AUTOFILL } from '../../../utils/autofill'
import { suggestTargetAddresses } from '../utils'

// Longer than the time between the two clicks of a double click. If the form scrolled at once, the second one
// would hit a suggestion.
const SCROLL_DELAY_MS = 400

type TargetAddressInputProps = {
  label?: string
  labelClassName?: string
  value: string
  onChange: (value: string) => void
  targetAddresses: Zieladresse[]
  placeholder: string
  className: string
}

/** A text field that offers the saved target addresses. Any other address can be typed as well (F03). */
export function TargetAddressInput({ label, labelClassName, value, onChange, targetAddresses, placeholder, className }: TargetAddressInputProps) {
  const listId = useId()
  const inputRef = useRef<HTMLInputElement>(null)
  const listRef = useRef<HTMLUListElement>(null)
  const [isOpen, setIsOpen] = useState(false)
  // Only the arrow keys highlight an entry, so Enter never replaces what was typed by surprise.
  const [activeIndex, setActiveIndex] = useState(-1)
  const suggestions = isOpen ? suggestTargetAddresses(targetAddresses, value) : []
  const active = suggestions[activeIndex]
  const optionId = (item: Zieladresse) => `${listId}-${item.id}`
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

  useEffect(() => {
    if (activeId) document.getElementById(activeId)?.scrollIntoView({ block: 'nearest' })
  }, [activeId])

  function toggle(open: boolean) {
    setIsOpen(open)
    setActiveIndex(-1)
  }

  function choose(item: Zieladresse) {
    onChange(item.adresse)
    toggle(false)
  }

  function handleKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      setIsOpen(true)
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
      onFocus={() => toggle(true)}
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
          aria-label="Gespeicherte Zieladressen"
          // A list that scrolls would be a stop for the Tab key, and closing it would take the focus away.
          tabIndex={-1}
          onMouseDown={(event) => event.preventDefault()}
          className="absolute inset-x-0 top-full z-20 mt-1 max-h-56 overflow-y-auto rounded-xl border border-slate-300 bg-white shadow-xl"
        >
          {suggestions.map((item, index) => (
            <li
              key={item.id}
              id={optionId(item)}
              role="option"
              aria-selected={index === activeIndex}
              onClick={() => choose(item)}
              className={`cursor-pointer border-b border-slate-100 px-3 py-2 text-left text-sm font-normal last:border-b-0 hover:bg-slate-100 [overflow-wrap:anywhere] ${index === activeIndex ? 'bg-slate-200' : ''}`}
            >
              <span className="block font-semibold text-slate-800">{item.bezeichnung}</span>
              <span className="block text-slate-600">{item.adresse}</span>
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  )
}
