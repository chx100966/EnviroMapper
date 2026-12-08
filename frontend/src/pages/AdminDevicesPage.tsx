import { useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, ApiError } from '../api/client'
import type { Device, DeviceRequest, Mode, SeenDevice } from '../api/types'
import { ErrorBox, Field } from '../components/Field'
import { formatAgo, modeLabel } from '../lib/format'
import { useDevices, useModes } from '../lib/queries'

const empty: DeviceRequest = {
  id: '',
  name: '',
  mode: 'agriculture',
  location: null,
  latitude: null,
  longitude: null,
  description: null,
}

function DeviceForm({ initial, isNew, onDone }: { initial: DeviceRequest; isNew: boolean; onDone: () => void }) {
  const queryClient = useQueryClient()
  const { data: modes } = useModes()
  const [form, setForm] = useState(initial)
  const save = useMutation({
    mutationFn: (body: DeviceRequest) =>
      isNew
        ? api<Device>('/devices', { method: 'POST', json: body })
        : api(`/devices/${encodeURIComponent(body.id)}`, { method: 'PUT', json: body }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['devices'] })
      queryClient.invalidateQueries({ queryKey: ['discovered'] })
      onDone()
    },
  })
  const fieldError = (name: string) => (save.error instanceof ApiError ? save.error.fieldErrors[name]?.[0] : undefined)
  const num = (v: string) => (v.trim() === '' ? null : Number(v.replace(',', '.')))
  const submit = (e: FormEvent) => {
    e.preventDefault()
    save.mutate(form)
  }

  return (
    <form className="card form" onSubmit={submit}>
      <h2>{isNew ? 'Nowe urządzenie' : `Edycja: ${initial.name}`}</h2>
      {!(save.error instanceof ApiError && Object.keys(save.error.fieldErrors).length) && (
        <ErrorBox error={save.error} />
      )}
      <div className="form-grid">
        <Field
          label="ID urządzenia"
          error={fieldError('id')}
          hint="Takie samo jak deviceId w telemetrii (ID klienta MQTT)."
        >
          <input
            value={form.id}
            disabled={!isNew}
            onChange={(e) => setForm({ ...form, id: e.target.value.trim() })}
            required
          />
        </Field>
        <Field label="Nazwa" error={fieldError('name')}>
          <input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required />
        </Field>
        <Field label="Tryb" error={fieldError('mode')}>
          <select
            value={form.mode}
            disabled={!isNew}
            onChange={(e) => setForm({ ...form, mode: e.target.value as Mode })}
          >
            {modes?.map((m) => (
              <option key={m.key} value={m.key}>
                {m.label}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Lokalizacja" error={fieldError('location')}>
          <input
            value={form.location ?? ''}
            onChange={(e) => setForm({ ...form, location: e.target.value })}
            placeholder="np. Pole A, hala 2"
          />
        </Field>
        <Field label="Szerokość geogr." error={fieldError('latitude')}>
          <input
            inputMode="decimal"
            value={form.latitude ?? ''}
            onChange={(e) => setForm({ ...form, latitude: num(e.target.value) })}
          />
        </Field>
        <Field label="Długość geogr." error={fieldError('longitude')}>
          <input
            inputMode="decimal"
            value={form.longitude ?? ''}
            onChange={(e) => setForm({ ...form, longitude: num(e.target.value) })}
          />
        </Field>
      </div>
      <Field label="Opis">
        <textarea
          rows={2}
          value={form.description ?? ''}
          onChange={(e) => setForm({ ...form, description: e.target.value })}
        />
      </Field>
      <div className="row">
        <button className="btn btn-primary" disabled={save.isPending}>
          Zapisz
        </button>
        <button type="button" className="btn btn-ghost" onClick={onDone}>
          Anuluj
        </button>
      </div>
    </form>
  )
}

export function AdminDevicesPage() {
  const queryClient = useQueryClient()
  const { data: modes } = useModes()
  const { data: devices, error } = useDevices()
  const discovered = useQuery({
    queryKey: ['discovered'],
    queryFn: () => api<SeenDevice[]>('/devices/discovered'),
    refetchInterval: 30_000,
  })
  const [editing, setEditing] = useState<{ initial: DeviceRequest; isNew: boolean } | null>(null)

  const remove = useMutation({
    mutationFn: (id: string) => api(`/devices/${encodeURIComponent(id)}`, { method: 'DELETE' }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['devices'] })
      queryClient.invalidateQueries({ queryKey: ['discovered'] })
    },
  })

  return (
    <>
      <div className="page-head">
        <h1>Rejestr urządzeń</h1>
        {!editing && (
          <button className="btn btn-primary" onClick={() => setEditing({ initial: empty, isNew: true })}>
            Dodaj urządzenie
          </button>
        )}
      </div>
      {editing && <DeviceForm key={editing.initial.id || 'new'} {...editing} onDone={() => setEditing(null)} />}

      {discovered.data && discovered.data.length > 0 && (
        <section className="card">
          <h2>Wysyłają dane, ale nie są zarejestrowane</h2>
          <table className="table">
            <thead>
              <tr>
                <th>ID</th>
                <th>Tryb</th>
                <th>Ostatni odczyt</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {discovered.data.map((s) => (
                <tr key={s.deviceId}>
                  <td>
                    <code>{s.deviceId}</code>
                  </td>
                  <td>{modeLabel(modes, s.mode)}</td>
                  <td>{formatAgo(s.lastSeen)}</td>
                  <td className="num">
                    <button
                      className="btn btn-ghost btn-small"
                      onClick={() =>
                        setEditing({
                          initial: { ...empty, id: s.deviceId, name: s.deviceId, mode: s.mode },
                          isNew: true,
                        })
                      }
                    >
                      Zarejestruj
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}

      <ErrorBox error={error ?? remove.error} />
      <section className="card">
        <h2>Zarejestrowane</h2>
        <table className="table">
          <thead>
            <tr>
              <th>Nazwa</th>
              <th>ID</th>
              <th>Tryb</th>
              <th>Lokalizacja</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {devices?.length === 0 && (
              <tr>
                <td colSpan={5} className="empty">
                  Brak urządzeń.
                </td>
              </tr>
            )}
            {devices?.map((d) => (
              <tr key={d.id}>
                <td>
                  <Link to={`/devices/${encodeURIComponent(d.id)}`}>{d.name}</Link>
                </td>
                <td>
                  <code>{d.id}</code>
                </td>
                <td>{modeLabel(modes, d.mode)}</td>
                <td>{d.location ?? '—'}</td>
                <td className="num nowrap">
                  <button
                    className="btn btn-ghost btn-small"
                    onClick={() => setEditing({ initial: { ...d }, isNew: false })}
                  >
                    Edytuj
                  </button>
                  <button
                    className="btn btn-ghost btn-small danger"
                    onClick={() =>
                      confirm(`Usunąć urządzenie ${d.name} z rejestru? Jego odczyty zostaną w bazie.`) &&
                      remove.mutate(d.id)
                    }
                  >
                    Usuń
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </>
  )
}
