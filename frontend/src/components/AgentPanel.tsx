import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { api, apiError, authorizedFetch } from '../api/client'
import type { AgentConversation, AgentConversationDetail, AgentEntry, AgentEvent } from '../api/types'
import { readEvents } from '../lib/agentStream'
import { ErrorBox } from './Field'
import { Icon } from './Icon'

const examples = [
  'Które urządzenia mają teraz aktywne alerty?',
  'Podsumuj tydzień w trybie przemysłowym: alerty progowe vs AI.',
  'Zrób dashboard z temperaturą we wszystkich trybach.',
]

/**
 * Chat with the platform agent, in a side panel over any page. Its steps stream in as they happen;
 * a change it wants to make shows as a card to approve or reject. After the agent changes data the
 * app's queries are refreshed, so pages show the change.
 */
export function AgentPanel({ onClose }: { onClose: () => void }) {
  const queryClient = useQueryClient()
  const [conversationId, setConversationId] = useState<string | null>(null)
  const [entries, setEntries] = useState<AgentEntry[]>([])
  const [pending, setPending] = useState<AgentEvent | null>(null)
  const [text, setText] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<unknown>(null)
  const list = useRef<HTMLDivElement>(null)
  const conversations = useQuery({
    queryKey: ['agent', 'conversations'],
    queryFn: () => api<AgentConversation[]>('/agent/conversations'),
  })

  useEffect(() => {
    list.current?.scrollTo({ top: list.current.scrollHeight })
  }, [entries, pending, busy])

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose()
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  const open = async (id: string | null) => {
    setError(null)
    setPending(null)
    setConversationId(id)
    if (!id) {
      setEntries([])
      return
    }
    try {
      const detail = await api<AgentConversationDetail>(`/agent/conversations/${id}`)
      setEntries(detail.entries)
      setPending(detail.pending)
    } catch (e) {
      setError(e)
    }
  }

  const run = async (path: string, json: unknown) => {
    setBusy(true)
    setError(null)
    let changed = false
    try {
      const response = await authorizedFetch(path, { method: 'POST', json })
      if (!response.ok) throw await apiError(response)
      await readEvents<AgentEvent>(response, (e) => {
        if (e.type === 'conversation') setConversationId(e.text ?? null)
        else if (e.type === 'text') setEntries((all) => [...all, { role: 'assistant', text: e.text ?? '' }])
        else if (e.type === 'action') {
          setEntries((all) => [...all, { role: 'action', text: e.text ?? '', tool: e.tool }])
          changed ||= e.ok === true
        } else if (e.type === 'confirm') setPending(e)
        else if (e.type === 'error') setError(new Error(e.text ?? 'Błąd asystenta'))
      })
    } catch (e) {
      setError(e)
    } finally {
      setBusy(false)
      queryClient.invalidateQueries({ queryKey: ['agent', 'conversations'] })
      // Read tools change nothing, but telling them apart here isn't worth it: refetching is cheap.
      if (changed) queryClient.invalidateQueries()
    }
  }

  const send = () => {
    const message = text.trim()
    if (!message || busy || pending) return
    setText('')
    setEntries((all) => [...all, { role: 'user', text: message }])
    run('/agent/messages', { text: message, conversationId })
  }

  const confirm = (approve: boolean) => {
    if (!conversationId) return
    setPending(null)
    run(`/agent/conversations/${conversationId}/confirm`, { approve })
  }

  const remove = async () => {
    if (!conversationId || !window.confirm('Usunąć tę rozmowę?')) return
    try {
      await api(`/agent/conversations/${conversationId}`, { method: 'DELETE' })
      queryClient.invalidateQueries({ queryKey: ['agent', 'conversations'] })
      open(null)
    } catch (e) {
      setError(e)
    }
  }

  return (
    <>
      <div className="backdrop agent-backdrop" onClick={onClose} />
      <section className="agent-panel" role="dialog" aria-label="Asystent AI">
        <header className="agent-head">
          <Icon name="sparkle" />
          <select
            aria-label="Rozmowa"
            value={conversationId ?? ''}
            onChange={(e) => open(e.target.value || null)}
            disabled={busy}
          >
            <option value="">Nowa rozmowa</option>
            {conversations.data?.map((c) => (
              <option key={c.id} value={c.id}>
                {c.title}
              </option>
            ))}
          </select>
          {conversationId && (
            <button className="btn btn-ghost btn-icon btn-small" onClick={remove} disabled={busy} title="Usuń rozmowę">
              <Icon name="trash" />
            </button>
          )}
          <button className="btn btn-ghost btn-icon btn-small" onClick={onClose} aria-label="Zamknij">
            <Icon name="x" />
          </button>
        </header>

        <div className="agent-log" ref={list} aria-live="polite">
          {entries.length === 0 && !busy && (
            <div className="agent-intro">
              <p className="muted">
                Pytaj o urządzenia, odczyty, alerty i raporty albo poproś o dashboard. Asystent działa z Twoimi
                uprawnieniami, a każdą zmianę najpierw pokaże do zatwierdzenia.
              </p>
              {examples.map((e) => (
                <button key={e} className="agent-example" onClick={() => setText(e)}>
                  {e}
                </button>
              ))}
            </div>
          )}
          {entries.map((e, i) =>
            e.role === 'action' ? (
              <div key={i} className="agent-action">
                <Icon name="check" /> {e.text}
              </div>
            ) : (
              <div key={i} className={`agent-msg agent-${e.role}`}>
                {e.text}
              </div>
            ),
          )}
          {pending && (
            <div className="agent-confirm" role="alert">
              <strong>Asystent chce wykonać zmianę:</strong>
              <p>{pending.text}</p>
              <details>
                <summary>Szczegóły ({pending.tool})</summary>
                <pre>{JSON.stringify(pending.input, null, 2)}</pre>
              </details>
              <div className="agent-confirm-actions">
                <button className="btn btn-primary btn-small" onClick={() => confirm(true)} disabled={busy}>
                  Zatwierdź
                </button>
                <button className="btn btn-small" onClick={() => confirm(false)} disabled={busy}>
                  Odrzuć
                </button>
              </div>
            </div>
          )}
          {busy && <div className="agent-typing muted">Asystent pracuje…</div>}
          <ErrorBox error={error} />
        </div>

        <form
          className="agent-input"
          onSubmit={(e) => {
            e.preventDefault()
            send()
          }}
        >
          <textarea
            value={text}
            onChange={(e) => setText(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter' && !e.shiftKey) {
                e.preventDefault()
                send()
              }
            }}
            placeholder={pending ? 'Najpierw zatwierdź albo odrzuć zmianę' : 'Napisz wiadomość…'}
            aria-label="Wiadomość do asystenta"
            rows={2}
            maxLength={4000}
            disabled={busy || !!pending}
          />
          <button className="btn btn-primary" type="submit" disabled={busy || !!pending || !text.trim()}>
            Wyślij
          </button>
        </form>
      </section>
    </>
  )
}
