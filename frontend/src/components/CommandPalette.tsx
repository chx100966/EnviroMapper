import { useEffect, useId, useMemo, useRef, useState } from 'react'
import { useNavigate } from 'react-router'
import { useAuth } from '../auth/AuthContext'
import { modeLabel } from '../lib/format'
import type { Theme } from '../lib/hooks'
import { useDevices, useModes } from '../lib/queries'
import { filterCommands, type Command as SearchCommand } from '../lib/search'
import { Icon, type IconName } from './Icon'

type Command = SearchCommand<IconName>

/**
 * Jump anywhere with the keyboard: Ctrl+K (⌘K) opens it, arrows move, Enter runs, Esc closes.
 * Lists the pages, every device and the theme switch.
 */
export function CommandPalette({ onClose, setTheme }: { onClose: () => void; setTheme: (theme: Theme) => void }) {
  const navigate = useNavigate()
  const { user } = useAuth()
  const { data: devices } = useDevices()
  const { data: modes } = useModes()
  const [query, setQuery] = useState('')
  const [active, setActive] = useState(0)
  const list = useRef<HTMLUListElement>(null)
  const listId = useId()

  const commands = useMemo<Command[]>(() => {
    const go = (to: string) => () => navigate(to)
    const pages: Command[] = [
      { id: 'p-home', label: 'Przegląd', icon: 'grid', keywords: 'dashboard start', run: go('/') },
      { id: 'p-explore', label: 'Eksplorator', icon: 'explore', keywords: 'porownaj wykres', run: go('/explore') },
      { id: 'p-dashboards', label: 'Dashboardy', icon: 'layout', keywords: 'panele widok kql', run: go('/dashboards') },
      { id: 'p-reports', label: 'Raporty', icon: 'report', keywords: 'pdf csv druk zestawienie', run: go('/reports') },
      { id: 'p-alerts', label: 'Alerty', icon: 'bell', keywords: 'alarmy', run: go('/alerts') },
      { id: 'p-account', label: 'Moje konto', icon: 'user', keywords: 'haslo powiadomienia', run: go('/account') },
      ...(user?.role === 'Admin'
        ? ([
            { id: 'p-devices', label: 'Rejestr urządzeń', icon: 'cpu', keywords: 'admin', run: go('/admin/devices') },
            { id: 'p-users', label: 'Użytkownicy', icon: 'users', keywords: 'admin konta', run: go('/admin/users') },
            {
              id: 'p-ai',
              label: 'Ustawienia AI',
              icon: 'sparkle',
              keywords: 'admin llm ml klucz api model claude',
              run: go('/admin/ai'),
            },
          ] satisfies Command[])
        : []),
    ]
    const themes: Command[] = (
      [
        ['light', 'Motyw jasny', 'sun'],
        ['dark', 'Motyw ciemny', 'moon'],
        ['system', 'Motyw systemowy', 'monitor'],
      ] as const
    ).map(([key, label, icon]) => ({ id: `t-${key}`, label, icon, keywords: 'theme', run: () => setTheme(key) }))
    const deviceCommands: Command[] = (devices ?? []).map((d) => ({
      id: `d-${d.id}`,
      label: d.name,
      hint: `${modeLabel(modes, d.mode)}, ${d.location ?? d.id}`,
      icon: 'cpu',
      keywords: `${d.id} urzadzenie`,
      run: go(`/devices/${encodeURIComponent(d.id)}`),
    }))
    return [...pages, ...deviceCommands, ...themes]
  }, [navigate, user?.role, devices, modes, setTheme])

  const shown = filterCommands(commands, query)

  useEffect(() => {
    list.current?.querySelector('[aria-selected="true"]')?.scrollIntoView({ block: 'nearest' })
  }, [active])

  const run = (c: Command | undefined) => {
    if (!c) return
    onClose()
    c.run()
  }

  return (
    <>
      <div className="backdrop backdrop-dim" onClick={onClose} />
      <div className="palette" role="dialog" aria-modal="true" aria-label="Szybkie przejście">
        <label className="palette-input">
          <Icon name="search" />
          <input
            autoFocus
            role="combobox"
            aria-expanded="true"
            aria-controls={listId}
            aria-activedescendant={shown[active] ? `${listId}-${shown[active].id}` : undefined}
            placeholder="Przejdź do strony lub urządzenia…"
            value={query}
            onChange={(e) => {
              setQuery(e.target.value)
              setActive(0)
            }}
            onKeyDown={(e) => {
              if (e.key === 'ArrowDown') {
                e.preventDefault()
                setActive((a) => Math.min(a + 1, shown.length - 1))
              } else if (e.key === 'ArrowUp') {
                e.preventDefault()
                setActive((a) => Math.max(a - 1, 0))
              } else if (e.key === 'Enter') {
                run(shown[active])
              } else if (e.key === 'Escape') {
                onClose()
              }
            }}
          />
          <kbd>Esc</kbd>
        </label>
        <ul className="palette-list" role="listbox" id={listId} ref={list}>
          {shown.length === 0 && <li className="palette-empty">Nic nie pasuje do „{query}”.</li>}
          {shown.slice(0, 50).map((c, i) => (
            <li
              key={c.id}
              id={`${listId}-${c.id}`}
              role="option"
              aria-selected={i === active}
              className="palette-item"
              onMouseMove={() => setActive(i)}
              onClick={() => run(c)}
            >
              <Icon name={c.icon} />
              <span>{c.label}</span>
              {c.hint && <span className="muted small palette-hint">{c.hint}</span>}
            </li>
          ))}
        </ul>
      </div>
    </>
  )
}
