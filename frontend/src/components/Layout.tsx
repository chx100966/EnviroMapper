import { NavLink, Outlet } from 'react-router'
import { useAuth } from '../auth/AuthContext'
import { useLive } from '../live/LiveTelemetry'
import { useStoredString, useTheme, type Theme } from '../lib/hooks'
import { useAlerts } from '../lib/queries'
import { Icon, type IconName } from './Icon'

const liveLabel = { live: 'Na żywo', connecting: 'Łączenie…', offline: 'Brak połączenia' }
const themes: { key: Theme; icon: IconName; label: string }[] = [
  { key: 'light', icon: 'sun', label: 'Jasny' },
  { key: 'dark', icon: 'moon', label: 'Ciemny' },
  { key: 'system', icon: 'monitor', label: 'Systemowy' },
]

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

  return (
    <div className={`shell ${collapsed === '1' ? 'collapsed' : ''}`}>
      <aside className="sidebar">
        <div className="sidebar-top">
          <NavLink to="/" className="brand" title="EnviroMapper">
            <span className="brand-mark" aria-hidden>
              EM
            </span>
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

        <nav className="nav">
          <NavItem to="/" end icon="grid" label="Przegląd" />
          <NavItem to="/explore" icon="explore" label="Eksplorator" />
          <NavItem to="/alerts" icon="bell" label="Alerty" badge={active?.length} />
          {user?.role === 'Admin' && (
            <>
              <span className="nav-section nav-label">Administracja</span>
              <NavItem to="/admin/devices" icon="cpu" label="Rejestr urządzeń" />
              <NavItem to="/admin/users" icon="users" label="Użytkownicy" />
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
