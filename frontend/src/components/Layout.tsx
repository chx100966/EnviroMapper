import { NavLink, Outlet } from 'react-router'
import { useAuth } from '../auth/AuthContext'
import { useLive } from '../live/LiveTelemetry'
import { useAlerts } from '../lib/queries'

const liveLabel = { live: 'Na żywo', connecting: 'Łączenie…', offline: 'Brak połączenia' }

export function Layout() {
  const { user, logout } = useAuth()
  const { status } = useLive()
  const { data: active } = useAlerts('active')

  return (
    <div className="shell">
      <header className="topbar">
        <NavLink to="/" className="brand">
          EnviroMapper
        </NavLink>
        <nav className="nav">
          <NavLink to="/" end>
            Urządzenia
          </NavLink>
          <NavLink to="/alerts">
            Alerty
            {active && active.length > 0 && <span className="count">{active.length}</span>}
          </NavLink>
          {user?.role === 'Admin' && (
            <>
              <NavLink to="/admin/devices">Rejestr urządzeń</NavLink>
              <NavLink to="/admin/users">Użytkownicy</NavLink>
            </>
          )}
        </nav>
        <div className="topbar-right">
          <span className={`live live-${status}`} title="Połączenie z podglądem na żywo">
            <span className="dot" aria-hidden />
            {liveLabel[status]}
          </span>
          <NavLink to="/account" className="user">
            {user?.displayName}
          </NavLink>
          <button className="btn btn-ghost" onClick={logout}>
            Wyloguj
          </button>
        </div>
      </header>
      <main className="content">
        <Outlet />
      </main>
    </div>
  )
}
