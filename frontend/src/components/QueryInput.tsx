import { useId, useRef, useState } from 'react'
import { suggest, type Field, type QueryError, type Suggestion } from '../lib/ql'
import { Icon } from './Icon'

const EXAMPLES = [
  'mode:industry sensor:vibration',
  'sensor:temperature | avg by mode',
  'mode:weather and not location:Łódź',
  'sensor:(vibration or pressure) | top 3 by max',
  'device:sim-* | count',
]

/**
 * One-line query editor: suggestions for fields, values and stages as you type (Tab takes the first,
 * Enter to take one picked with the arrows), otherwise Enter runs the query; errors show their column.
 */
export function QueryInput({
  value,
  onChange,
  onRun,
  error,
  values,
  placeholder = 'np. mode:industry sensor:vibration | avg by mode',
}: {
  value: string
  onChange: (value: string) => void
  /** Called on Enter (and when an example is picked). */
  onRun?: (value: string) => void
  error: QueryError | null
  values: Partial<Record<Field, string[]>>
  placeholder?: string
}) {
  const input = useRef<HTMLInputElement>(null)
  const listId = useId()
  const [caret, setCaret] = useState(value.length)
  const [open, setOpen] = useState(false)
  // -1: nothing picked with the arrows, so Enter runs the query instead of taking a suggestion.
  const [active, setActive] = useState(-1)
  const [help, setHelp] = useState(false)

  const { from, items } = open ? suggest(value, caret, { values }) : { from: 0, items: [] as Suggestion[] }
  const shown = items.slice(0, 8)

  const accept = (s: Suggestion) => {
    const after = value.slice(caret)
    const spacer = s.insert.endsWith(':') || after.startsWith(' ') ? '' : ' '
    const next = value.slice(0, from) + s.insert + spacer + after
    const pos = from + s.insert.length + spacer.length
    onChange(next)
    setCaret(pos)
    setActive(-1)
    requestAnimationFrame(() => input.current?.setSelectionRange(pos, pos))
  }

  return (
    <div className="query-input">
      <div className={`query-field ${error ? 'has-error' : ''}`}>
        <Icon name="search" />
        <input
          ref={input}
          role="combobox"
          aria-label="Zapytanie"
          aria-expanded={shown.length > 0}
          aria-controls={listId}
          aria-activedescendant={shown.length && active >= 0 ? `${listId}-${active}` : undefined}
          aria-invalid={Boolean(error)}
          spellCheck={false}
          autoComplete="off"
          placeholder={placeholder}
          value={value}
          onChange={(e) => {
            onChange(e.target.value)
            setCaret(e.target.selectionStart ?? e.target.value.length)
            setOpen(true)
            setActive(-1)
          }}
          onSelect={(e) => setCaret(e.currentTarget.selectionStart ?? 0)}
          onFocus={() => setOpen(true)}
          onBlur={() => setOpen(false)}
          onKeyDown={(e) => {
            if (shown.length && (e.key === 'ArrowDown' || e.key === 'ArrowUp')) {
              e.preventDefault()
              setActive(
                (a) => (Math.max(a, 0) + (e.key === 'ArrowDown' ? (a < 0 ? 0 : 1) : shown.length - 1)) % shown.length,
              )
            } else if (shown.length && e.key === 'Tab') {
              e.preventDefault()
              accept(shown[Math.max(active, 0)])
            } else if (e.key === 'Enter') {
              e.preventDefault()
              if (shown.length && active >= 0) accept(shown[active])
              else {
                setOpen(false)
                onRun?.(value)
              }
            } else if (e.key === 'Escape') {
              setOpen(false)
            }
          }}
        />
        <button
          type="button"
          className="btn btn-ghost btn-icon btn-small"
          aria-label="Składnia zapytań"
          title="Składnia zapytań"
          aria-expanded={help}
          onClick={() => setHelp(!help)}
        >
          ?
        </button>
      </div>
      {shown.length > 0 && (
        <ul className="dropdown query-suggestions" role="listbox" id={listId}>
          {shown.map((s, i) => (
            <li
              key={s.label}
              id={`${listId}-${i}`}
              role="option"
              aria-selected={i === active}
              onMouseDown={(e) => {
                e.preventDefault()
                accept(s)
              }}
            >
              <code>{s.label}</code>
              {s.hint && <span className="muted small">{s.hint}</span>}
            </li>
          ))}
        </ul>
      )}
      {error && (
        <p className="field-error" role="alert">
          Znak {error.pos + 1}: {error.message}
        </p>
      )}
      {help && (
        <div className="query-help">
          <p>
            <strong>Filtr:</strong> <code>pole:wartość</code> dla pól <code>device</code>, <code>name</code>,{' '}
            <code>mode</code>, <code>sensor</code>, <code>location</code> (albo <code>urządzenie</code>,{' '}
            <code>nazwa</code>, <code>tryb</code>, <code>czujnik</code>, <code>lokalizacja</code>). Łącz warunki przez{' '}
            <code>and</code>, <code>or</code>, <code>not</code> i nawiasy; sąsiednie warunki to „and”. <code>*</code>{' '}
            pasuje do dowolnego tekstu, wartość ze spacją ujmij w cudzysłów. Samo słowo szuka w nazwie, ID i
            lokalizacji.
          </p>
          <p>
            <strong>Etapy po „|”:</strong> <code>avg</code>, <code>min</code>, <code>max</code>, <code>sum</code>,{' '}
            <code>count</code> z opcjonalnym <code>by pole</code> łączą serie (zawsze osobno dla każdego czujnika);{' '}
            <code>top N by last|avg|min|max</code> zostawia N największych; <code>limit N</code> pierwsze N.
          </p>
          <p>Przykłady (kliknij, aby użyć):</p>
          <ul className="query-examples">
            {EXAMPLES.map((x) => (
              <li key={x}>
                <button
                  type="button"
                  className="link-button"
                  onClick={() => {
                    onChange(x)
                    onRun?.(x)
                    setHelp(false)
                  }}
                >
                  <code>{x}</code>
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  )
}
