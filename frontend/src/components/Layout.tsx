import { useEffect, useState } from 'react'
import { NavLink, Outlet } from 'react-router'
import { useAuth } from '../auth/AuthContext'
import { useLive } from '../live/LiveTelemetry'
import { useStoredString, useTheme, type Theme } from '../lib/hooks'
import { useAlerts } from '../lib/queries'
import { AgentPanel } from './AgentPanel'
import { CommandPalette } from './CommandPalette'
import { Icon, type IconName } from './Icon'

const liveLabel = { live: 'Na żywo', connecting: 'Łączenie…', offline: 'Brak połączenia' }
const themes: { key: Theme; icon: IconName; label: string }[] = [
  { key: 'light', icon: 'sun', label: 'Jasny' },
  { key: 'dark', icon: 'moon', label: 'Ciemny' },
  { key: 'system', icon: 'monitor', label: 'Systemowy' },
]

/** Contour lines of a survey map: the brand is mapping the environment. */
function BrandMark() {
  return (
    <svg className="brand-mark" viewBox="0 0 32 32" fill="none" stroke="currentColor" strokeWidth={1.8} aria-hidden>
      <path d="M16 3c7 0 13 4 13 11s-5 15-13 15S3 23 3 15 9 3 16 3z" />
      <path d="M16 8.5c4.5 0 8 2.6 8 6.8S21 24 16 24s-8-3.6-8-8.4 3.5-7.1 8-7.1z" />
      <path d="M16.5 13.5c2 0 3.2 1 3.2 2.6S18.4 19 16.4 19s-3-1.2-3-2.8 1.2-2.7 3.1-2.7z" fill="currentColor" />
    </svg>
  )
}

const isMac = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform)

function NavItem({
  to,
  icon,
  label,
  end,
  badge,
}: {
  to: string
  icon: IconName
  label: string
  end?: boolean
  badge?: number
}) {
  return (
    <NavLink to={to} end={end} className="nav-item" title={label}>
      <Icon name={icon} />
      <span className="nav-label">{label}</span>
      {badge ? <span className="count">{badge}</span> : null}
    </NavLink>
  )
}

export function Layout() {
  const { user, logout } = useAuth()
  const { status } = useLive()
  const { data: active } = useAlerts('active')
  const [theme, setTheme] = useTheme()
  const [collapsed, setCollapsed] = useStoredString<'0' | '1'>('enviromapper.sidebar', '0')
  const [drawer, setDrawer] = useState(false)
  const [palette, setPalette] = useState(false)
  const [agent, setAgent] = useState(false)
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault()
        setPalette((p) => !p)
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])

  return (
    <div className={`shell ${collapsed === '1' ? 'collapsed' : ''} ${drawer ? 'drawer-open' : ''}`}>
      <header className="topbar">
        <button className="btn btn-ghost btn-icon" aria-label="Otwórz menu" onClick={() => setDrawer(true)}>
          <Icon name="menu" />
        </button>
        <NavLink to="/" className="brand">
          <BrandMark />
          EnviroMapper
        </NavLink>
        <button className="btn btn-ghost btn-icon" aria-label="Asystent AI" onClick={() => setAgent(true)}>
          <Icon name="sparkle" />
        </button>
        <button className="btn btn-ghost btn-icon" aria-label="Szukaj" onClick={() => setPalette(true)}>
          <Icon name="search" />
        </button>
      </header>
      {drawer && <div className="backdrop backdrop-dim drawer-backdrop" onClick={() => setDrawer(false)} />}
      {palette && <CommandPalette onClose={() => setPalette(false)} setTheme={setTheme} />}
      {agent && <AgentPanel onClose={() => setAgent(false)} />}
      {/* The phone drawer closes once a link in it is followed. */}
      <aside
        className="sidebar"
        aria-label="Menu główne"
        onClick={(e) => (e.target as HTMLElement).closest('a') && setDrawer(false)}
      >
        <div className="sidebar-top">
          <NavLink to="/" className="brand" title="EnviroMapper">
            <BrandMark />
            <span className="nav-label">EnviroMapper</span>
          </NavLink>
          <button
            className="btn btn-ghost btn-icon sidebar-toggle"
            aria-label={collapsed === '1' ? 'Rozwiń menu' : 'Zwiń menu'}
            title={collapsed === '1' ? 'Rozwiń menu' : 'Zwiń menu'}
            onClick={() => setCollapsed(collapsed === '1' ? '0' : '1')}
          >
            <Icon name={collapsed === '1' ? 'chevron-right' : 'chevron-left'} />
          </button>
        </div>

        <button className="palette-trigger" onClick={() => setPalette(true)} title="Szybkie przejście">
          <Icon name="search" />
          <span className="nav-label">Szukaj…</span>
          <kbd className="nav-label">{isMac ? '⌘K' : 'Ctrl K'}</kbd>
        </button>

        <nav className="nav">
          <NavItem to="/" end icon="grid" label="Przegląd" />
          <NavItem to="/explore" icon="explore" label="Eksplorator" />
          <NavItem to="/dashboards" icon="layout" label="Dashboardy" />
          <NavItem to="/alerts" icon="bell" label="Alerty" badge={active?.length} />
          <NavItem to="/reports" icon="report" label="Raporty" />
          <button className="nav-item" onClick={() => setAgent(true)} title="Asystent AI">
            <Icon name="sparkle" />
            <span className="nav-label">Asystent AI</span>
          </button>
          {user?.role === 'Admin' && (
            <>
              <span className="nav-section nav-label">Administracja</span>
              <NavItem to="/admin/devices" icon="cpu" label="Rejestr urządzeń" />
              <NavItem to="/admin/users" icon="users" label="Użytkownicy" />
              <NavItem to="/admin/ai" icon="sparkle" label="Ustawienia AI" />
            </>
          )}
        </nav>

        <div className="sidebar-bottom">
          <span className={`live live-${status}`} title="Połączenie z podglądem na żywo">
            <span className="dot" aria-hidden />
            <span className="nav-label">{liveLabel[status]}</span>
          </span>
          <div className="segmented theme-switch" role="group" aria-label="Motyw">
            {themes.map((t) => (
              <button
                key={t.key}
                className={theme === t.key ? 'active' : ''}
                onClick={() => setTheme(t.key)}
                aria-label={`Motyw: ${t.label}`}
                aria-pressed={theme === t.key}
                title={`Motyw: ${t.label}`}
              >
                <Icon name={t.icon} />
              </button>
            ))}
          </div>
          <NavItem to="/account" icon="user" label={user?.displayName ?? 'Konto'} />
          <button className="nav-item" onClick={logout} title="Wyloguj">
            <Icon name="logout" />
            <span className="nav-label">Wyloguj</span>
          </button>
        </div>
      </aside>
      <main className="content">
        <Outlet />
      </main>
    </div>
  )
}
