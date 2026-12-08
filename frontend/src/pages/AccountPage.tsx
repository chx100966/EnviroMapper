import { useState, type FormEvent } from 'react'
import { useMutation } from '@tanstack/react-query'
import { api, ApiError } from '../api/client'
import { useAuth } from '../auth/AuthContext'
import { Field } from '../components/Field'

export function AccountPage() {
  const { user } = useAuth()
  const [form, setForm] = useState({ currentPassword: '', newPassword: '' })
  const change = useMutation({
    mutationFn: () => api('/auth/password', { method: 'POST', json: form }),
    onSuccess: () => setForm({ currentPassword: '', newPassword: '' }),
  })
  const fieldError = (name: string) =>
    change.error instanceof ApiError ? change.error.fieldErrors[name]?.[0] : undefined
  const submit = (e: FormEvent) => {
    e.preventDefault()
    change.mutate()
  }

  return (
    <>
      <div className="page-head">
        <h1>Konto</h1>
      </div>
      <section className="card">
        <p>
          <strong>{user?.displayName}</strong> · {user?.email} ·{' '}
          {user?.role === 'Admin' ? 'Administrator' : 'Użytkownik'}
        </p>
      </section>
      <form className="card form narrow" onSubmit={submit}>
        <h2>Zmiana hasła</h2>
        {change.isSuccess && <div className="ok-box">Hasło zostało zmienione.</div>}
        <Field label="Obecne hasło" error={fieldError('currentPassword')}>
          <input
            type="password"
            autoComplete="current-password"
            value={form.currentPassword}
            onChange={(e) => setForm({ ...form, currentPassword: e.target.value })}
            required
          />
        </Field>
        <Field label="Nowe hasło" error={fieldError('newPassword')} hint="Co najmniej 8 znaków.">
          <input
            type="password"
            autoComplete="new-password"
            value={form.newPassword}
            onChange={(e) => setForm({ ...form, newPassword: e.target.value })}
            required
          />
        </Field>
        <button className="btn btn-primary" disabled={change.isPending}>
          Zmień hasło
        </button>
      </form>
    </>
  )
}
