import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, ApiError } from '../api/client'
import type { Role, User } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { ErrorBox, Field } from '../components/Field'
import { formatDateTime } from '../lib/format'

const roleLabel: Record<Role, string> = { Admin: 'Administrator', User: 'Użytkownik' }

export function AdminUsersPage() {
  const { user: me } = useAuth()
  const queryClient = useQueryClient()
  const users = useQuery({ queryKey: ['users'], queryFn: () => api<User[]>('/users') })
  const [form, setForm] = useState({ email: '', displayName: '', password: '', role: 'User' as Role })

  const create = useMutation({
    mutationFn: () => api<User>('/users', { method: 'POST', json: form }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['users'] })
      setForm({ email: '', displayName: '', password: '', role: 'User' })
    },
  })
  const remove = useMutation({
    mutationFn: (id: string) => api(`/users/${id}`, { method: 'DELETE' }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['users'] }),
  })
  const fieldError = (name: string) =>
    create.error instanceof ApiError ? create.error.fieldErrors[name]?.[0] : undefined
  const submit = (e: FormEvent) => {
    e.preventDefault()
    create.mutate()
  }

  return (
    <>
      <div className="page-head">
        <h1>Użytkownicy</h1>
      </div>
      <ErrorBox error={users.error ?? remove.error} />
      <section className="card">
        <table className="table">
          <thead>
            <tr>
              <th>Nazwa</th>
              <th>E-mail</th>
              <th>Rola</th>
              <th>Utworzony</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {users.data?.map((u) => (
              <tr key={u.id}>
                <td>{u.displayName}</td>
                <td>{u.email}</td>
                <td>{roleLabel[u.role]}</td>
                <td>{formatDateTime(u.createdAt)}</td>
                <td className="num">
                  {u.id !== me?.id && (
                    <button
                      className="btn btn-ghost btn-small danger"
                      onClick={() => confirm(`Usunąć konto ${u.email}?`) && remove.mutate(u.id)}
                    >
                      Usuń
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>

      <form className="card form" onSubmit={submit}>
        <h2>Nowy użytkownik</h2>
        <div className="form-grid">
          <Field label="E-mail" error={fieldError('email')}>
            <input
              type="email"
              value={form.email}
              onChange={(e) => setForm({ ...form, email: e.target.value })}
              required
            />
          </Field>
          <Field label="Nazwa" error={fieldError('displayName')}>
            <input
              value={form.displayName}
              onChange={(e) => setForm({ ...form, displayName: e.target.value })}
              required
            />
          </Field>
          <Field label="Hasło startowe" error={fieldError('password')} hint="Co najmniej 8 znaków.">
            <input
              type="password"
              autoComplete="new-password"
              value={form.password}
              onChange={(e) => setForm({ ...form, password: e.target.value })}
              required
            />
          </Field>
          <Field label="Rola" error={fieldError('role')}>
            <select value={form.role} onChange={(e) => setForm({ ...form, role: e.target.value as Role })}>
              <option value="User">{roleLabel.User}</option>
              <option value="Admin">{roleLabel.Admin}</option>
            </select>
          </Field>
        </div>
        <div className="row">
          <button className="btn btn-primary" disabled={create.isPending}>
            Utwórz konto
          </button>
        </div>
      </form>
    </>
  )
}
