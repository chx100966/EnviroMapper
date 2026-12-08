import { Link } from 'react-router'
import type { Device, LatestReading, ModeInfo } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { ErrorBox } from '../components/Field'
import { OnlineBadge } from '../components/Status'
import { useLive } from '../live/LiveTelemetry'
import { findSensor, formatAgo, formatValue, isOnline } from '../lib/format'
import { useDevices, useModes } from '../lib/queries'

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
    <Link to={`/devices/${encodeURIComponent(device.id)}`} className="card device-card">
      <header className="device-card-head">
        <div>
          <h3>{device.name}</h3>
          <p className="muted">{device.location ?? device.id}</p>
        </div>
        <OnlineBadge online={isOnline(lastSeen)} />
      </header>
      <div className="tiles">
        {sensors.map((s) => {
          const r = readings.find((x) => x.sensor === s.key)
          return (
            <div className="tile" key={s.key}>
              <span className="tile-label">{findSensor(modes, device.mode, s.key)?.label ?? s.key}</span>
              <span className="tile-value">{r ? formatValue(r.value, s.unit) : '—'}</span>
            </div>
          )
        })}
      </div>
      <footer className="device-card-foot muted">
        <span>Ostatni odczyt: {formatAgo(lastSeen)}</span>
        {device.activeAlerts > 0 && (
          <span className="badge badge-critical">
            <span aria-hidden>▲</span> {device.activeAlerts} {device.activeAlerts === 1 ? 'alert' : 'alerty'}
          </span>
        )}
      </footer>
    </Link>
  )
}

export function DashboardPage() {
  const { user } = useAuth()
  const { data: modes } = useModes()
  const { data: devices, error, isLoading } = useDevices()

  return (
    <>
      <div className="page-head">
        <h1>Urządzenia</h1>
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
      {modes?.map((mode) => {
        const list = devices?.filter((d) => d.mode === mode.key) ?? []
        if (list.length === 0) return null
        return (
          <section key={mode.key} className="mode-section">
            <h2>{mode.label}</h2>
            <div className="grid">
              {list.map((d) => (
                <DeviceCard key={d.id} device={d} modes={modes} />
              ))}
            </div>
          </section>
        )
      })}
    </>
  )
}
