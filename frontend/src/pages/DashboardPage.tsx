import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import type { Device, LatestReading, ModeInfo } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { ErrorBox } from '../components/Field'
import { Icon } from '../components/Icon'
import { OnlineBadge } from '../components/Status'
import { useLive } from '../live/LiveTelemetry'
import { formatAgo, formatValue, isOnline, modeLabel } from '../lib/format'
import { useStoredState } from '../lib/hooks'
import { useAlerts, useDevices, useModes } from '../lib/queries'

/** Latest values: the API's snapshot, overridden by newer live messages. */
function useLatest(device: Device): { readings: LatestReading[]; lastSeen: string | null } {
  const { latest } = useLive()
  const live = latest[device.id]
  if (!live || (device.lastSeen && new Date(live.timestamp) <= new Date(device.lastSeen))) {
    return { readings: device.latest, lastSeen: device.lastSeen }
  }
  const readings = Object.entries(live.readings).map(([sensor, value]) => ({
    deviceId: device.id,
    mode: device.mode,
    sensor,
    value,
    time: live.timestamp,
  }))
  return { readings, lastSeen: live.timestamp }
}

function DeviceCard({ device, modes }: { device: Device; modes: ModeInfo[] | undefined }) {
  const { readings, lastSeen } = useLatest(device)
  const sensors = modes?.find((m) => m.key === device.mode)?.sensors ?? []

  return (
    <Link
      to={`/devices/${encodeURIComponent(device.id)}`}
      className={`card device-card ${device.activeAlerts > 0 ? 'has-alerts' : ''}`}
    >
      <header className="device-card-head">
        <div>
          <h3>{device.name}</h3>
          <p className="muted small">
            {modeLabel(modes, device.mode)} · {device.location ?? device.id}
          </p>
        </div>
        <OnlineBadge online={isOnline(lastSeen)} />
      </header>
      <div className="tiles">
        {sensors.map((s) => {
          const r = readings.find((x) => x.sensor === s.key)
          // Where the value sits in the sensor's physical range: a quiet meter, not a status.
          const share = r ? Math.min(Math.max((r.value - s.min) / (s.max - s.min || 1), 0), 1) : 0
          return (
            <div className="tile" key={s.key}>
              <span className="tile-label">{s.label}</span>
              <span className="tile-value">{r ? formatValue(r.value, s.unit) : '—'}</span>
              <span className="meter" aria-hidden>
                <span style={{ width: `${share * 100}%` }} />
              </span>
            </div>
          )
        })}
      </div>
      <footer className="device-card-foot muted">
        <span>
          <Icon name="clock" /> {formatAgo(lastSeen)}
        </span>
        {device.activeAlerts > 0 && (
          <span className="badge badge-critical">
            <span aria-hidden>▲</span> {device.activeAlerts} {device.activeAlerts === 1 ? 'alert' : 'alerty'}
          </span>
        )}
      </footer>
    </Link>
  )
}

function DeviceRow({ device, modes }: { device: Device; modes: ModeInfo[] | undefined }) {
  const navigate = useNavigate()
  const { readings, lastSeen } = useLatest(device)
  const sensors = modes?.find((m) => m.key === device.mode)?.sensors ?? []
  const href = `/devices/${encodeURIComponent(device.id)}`
  return (
    <tr className="clickable" onClick={() => navigate(href)}>
      <td>
        <Link to={href} onClick={(e) => e.stopPropagation()}>
          <strong>{device.name}</strong>
        </Link>
        <div className="muted small">{device.location ?? device.id}</div>
      </td>
      <td>{modeLabel(modes, device.mode)}</td>
      <td>
        <OnlineBadge online={isOnline(lastSeen)} />
      </td>
      <td className="small">
        {sensors.map((s) => {
          const r = readings.find((x) => x.sensor === s.key)
          return (
            <span key={s.key} className="reading">
              <span className="muted">{s.label}</span> {r ? formatValue(r.value, s.unit) : '—'}
            </span>
          )
        })}
      </td>
      <td className="nowrap">{formatAgo(lastSeen)}</td>
      <td className="num">
        {device.activeAlerts > 0 ? (
          <span className="badge badge-critical">
            <span aria-hidden>▲</span> {device.activeAlerts}
          </span>
        ) : (
          <span className="muted">—</span>
        )}
      </td>
    </tr>
  )
}

interface Prefs {
  view: 'grid' | 'table'
  mode: string
  status: 'all' | 'online' | 'offline' | 'alerts'
  sort: 'name' | 'alerts' | 'lastSeen'
  group: boolean
}

const sorters: Record<Prefs['sort'], (a: Device, b: Device) => number> = {
  name: (a, b) => a.name.localeCompare(b.name, 'pl'),
  alerts: (a, b) => b.activeAlerts - a.activeAlerts || a.name.localeCompare(b.name, 'pl'),
  lastSeen: (a, b) => (b.lastSeen ?? '').localeCompare(a.lastSeen ?? ''),
}

export function DashboardPage() {
  const { user } = useAuth()
  const { status: liveStatus } = useLive()
  const { data: modes } = useModes()
  const { data: devices, error, isLoading } = useDevices()
  const { data: activeAlerts } = useAlerts('active')
  const [search, setSearch] = useState('')
  const [prefs, setPrefs] = useStoredState<Prefs>('enviromapper.dashboard', {
    view: 'grid',
    mode: '',
    status: 'all',
    sort: 'name',
    group: true,
  })
  const set = <K extends keyof Prefs>(key: K, value: Prefs[K]) => setPrefs({ ...prefs, [key]: value })

  const all = devices ?? []
  const online = all.filter((d) => isOnline(d.lastSeen)).length
  const needle = search.trim().toLowerCase()
  const shown = all
    .filter((d) => !prefs.mode || d.mode === prefs.mode)
    .filter(
      (d) =>
        prefs.status === 'all' ||
        (prefs.status === 'online' && isOnline(d.lastSeen)) ||
        (prefs.status === 'offline' && !isOnline(d.lastSeen)) ||
        (prefs.status === 'alerts' && d.activeAlerts > 0),
    )
    .filter((d) => !needle || [d.name, d.id, d.location ?? ''].some((v) => v.toLowerCase().includes(needle)))
    .sort(sorters[prefs.sort])
  const groups =
    prefs.group && !prefs.mode
      ? (modes ?? []).map((m) => ({ key: m.key, label: m.label, list: shown.filter((d) => d.mode === m.key) }))
      : [{ key: 'all', label: '', list: shown }]

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Przegląd</h1>
          <p className="muted">Stan wszystkich urządzeń pomiarowych na żywo.</p>
        </div>
      </div>

      <section className="fleet" aria-label="Stan stacji">
        <div className="fleet-summary">
          <p>
            {devices ? (
              <>
                <button className="link-button" onClick={() => set('status', 'online')}>
                  <strong>
                    {online} z {all.length}
                  </strong>{' '}
                  stacji nadaje
                </button>
                {all.length - online > 0 && (
                  <>
                    ,{' '}
                    <button className="link-button" onClick={() => set('status', 'offline')}>
                      {all.length - online} milczy
                    </button>
                  </>
                )}
                .{' '}
                {activeAlerts?.length ? (
                  <Link to="/alerts" className="fleet-alerts">
                    <span aria-hidden>▲</span> {activeAlerts.length}{' '}
                    {activeAlerts.length === 1 ? 'aktywny alert' : 'aktywne alerty'}
                  </Link>
                ) : (
                  activeAlerts && <span className="muted">Brak aktywnych alertów.</span>
                )}
              </>
            ) : (
              'Wczytywanie stanu stacji…'
            )}
          </p>
          <span className={`live live-${liveStatus} fleet-live`}>
            <span className="dot" aria-hidden />
            {liveStatus === 'live' ? 'Na żywo' : liveStatus === 'connecting' ? 'Łączenie…' : 'Bez podglądu na żywo'}
          </span>
        </div>
        {all.length > 0 && (
          <div className="strip">
            {(modes ?? []).map((m) => {
              const list = all.filter((d) => d.mode === m.key).sort(sorters.name)
              if (list.length === 0) return null
              return (
                <div className="strip-group" key={m.key}>
                  <span className="strip-label">{m.label}</span>
                  <div className="strip-segments">
                    {list.map((d) => {
                      const state = d.activeAlerts > 0 ? 'alert' : isOnline(d.lastSeen) ? 'online' : 'offline'
                      const word = state === 'alert' ? 'alert' : state === 'online' ? 'online' : 'offline'
                      return (
                        <Link
                          key={d.id}
                          to={`/devices/${encodeURIComponent(d.id)}`}
                          className={`seg seg-${state}`}
                          title={`${d.name}: ${word}`}
                          aria-label={`${d.name}: ${word}`}
                        />
                      )
                    })}
                  </div>
                </div>
              )
            })}
          </div>
        )}
      </section>

      <div className="toolbar toolbar-wrap">
        <label className="search">
          <Icon name="search" />
          <input
            type="search"
            placeholder="Szukaj: nazwa, ID, lokalizacja…"
            aria-label="Szukaj urządzeń"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
        </label>
        <select aria-label="Tryb" value={prefs.mode} onChange={(e) => set('mode', e.target.value)}>
          <option value="">Wszystkie tryby</option>
          {modes?.map((m) => (
            <option key={m.key} value={m.key}>
              {m.label}
            </option>
          ))}
        </select>
        <div className="segmented" role="group" aria-label="Status">
          {(
            [
              ['all', 'Wszystkie'],
              ['online', 'Online'],
              ['offline', 'Offline'],
              ['alerts', 'Z alertami'],
            ] as const
          ).map(([k, label]) => (
            <button key={k} className={prefs.status === k ? 'active' : ''} onClick={() => set('status', k)}>
              {label}
            </button>
          ))}
        </div>
        <select
          aria-label="Sortowanie"
          value={prefs.sort}
          onChange={(e) => set('sort', e.target.value as Prefs['sort'])}
        >
          <option value="name">Sortuj: nazwa</option>
          <option value="alerts">Sortuj: alerty</option>
          <option value="lastSeen">Sortuj: ostatni odczyt</option>
        </select>
        <label className="check">
          <input type="checkbox" checked={prefs.group} onChange={(e) => set('group', e.target.checked)} />
          Grupuj wg trybu
        </label>
        <div className="segmented toolbar-end" role="group" aria-label="Widok">
          <button
            className={prefs.view === 'grid' ? 'active' : ''}
            onClick={() => set('view', 'grid')}
            aria-label="Kafelki"
            title="Kafelki"
          >
            <Icon name="grid" />
          </button>
          <button
            className={prefs.view === 'table' ? 'active' : ''}
            onClick={() => set('view', 'table')}
            aria-label="Tabela"
            title="Tabela"
          >
            <Icon name="list" />
          </button>
        </div>
      </div>

      <ErrorBox error={error} />
      {isLoading && <p className="muted">Wczytywanie…</p>}
      {devices && devices.length === 0 && (
        <div className="card empty">
          <p>Nie ma jeszcze zarejestrowanych urządzeń.</p>
          {user?.role === 'Admin' ? (
            <p>
              Dodaj je w <Link to="/admin/devices">rejestrze urządzeń</Link> - urządzenia, które już wysyłają dane, są
              tam na liście.
            </p>
          ) : (
            <p>Poproś administratora o ich dodanie.</p>
          )}
        </div>
      )}
      {devices && devices.length > 0 && shown.length === 0 && (
        <div className="card empty">
          <p>Żadne urządzenie nie pasuje do filtrów.</p>
          <button
            className="btn btn-ghost"
            onClick={() => {
              setSearch('')
              setPrefs({ ...prefs, mode: '', status: 'all' })
            }}
          >
            Wyczyść filtry
          </button>
        </div>
      )}

      {groups.map((g) =>
        g.list.length === 0 ? null : (
          <section key={g.key} className="mode-section">
            {g.label && (
              <h2>
                {g.label} <span className="muted">({g.list.length})</span>
              </h2>
            )}
            {prefs.view === 'grid' ? (
              <div className="grid">
                {g.list.map((d) => (
                  <DeviceCard key={d.id} device={d} modes={modes} />
                ))}
              </div>
            ) : (
              <div className="card table-scroll flush">
                <table className="table">
                  <thead>
                    <tr>
                      <th>Urządzenie</th>
                      <th>Tryb</th>
                      <th>Status</th>
                      <th>Ostatnie odczyty</th>
                      <th>Ostatni odczyt</th>
                      <th className="num">Alerty</th>
                    </tr>
                  </thead>
                  <tbody>
                    {g.list.map((d) => (
                      <DeviceRow key={d.id} device={d} modes={modes} />
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        ),
      )}
    </>
  )
}
