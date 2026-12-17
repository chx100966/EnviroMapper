import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, ApiError } from '../api/client'
import type { AiProvider, AiSettings, AiUsage, ConnectionTest, SettingsAuditEntry } from '../api/types'
import { ErrorBox, Field } from '../components/Field'
import { formatAgo, formatDateTime } from '../lib/format'

interface ProviderInfo {
  label: string
  keyPlaceholder: string
  /** Models offered in the list, with their price per million tokens (input / output). */
  models: { id: string; label: string; price: string }[]
  /** Example id for the free-text field. */
  example: string
}

const PROVIDERS: Record<Exclude<AiProvider, 'none'>, ProviderInfo> = {
  anthropic: {
    label: 'Anthropic (Claude)',
    keyPlaceholder: 'sk-ant-…',
    models: [
      { id: 'claude-haiku-5-5', label: 'Claude Haiku 5.5', price: '0,10 / 0,50 USD' },
      { id: 'claude-sonnet-5-5', label: 'Claude Sonnet 5.5', price: '2 / 10 USD' },
      { id: 'claude-opus-5-5', label: 'Claude Opus 5.5', price: '4 / 20 USD' },
    ],
    example: 'claude-haiku-5-5',
  },
  openai: { label: 'OpenAI', keyPlaceholder: 'sk-…', models: [], example: 'gpt-5-mini' },
  openrouter: {
    label: 'OpenRouter',
    keyPlaceholder: 'sk-or-…',
    models: [],
    example: 'vendor/model, np. z openrouter.ai/models',
  },
  google: { label: 'Google AI (Gemini)', keyPlaceholder: 'AIza…', models: [], example: 'gemini-3.8-flash' },
}

/** Model ids a provider starts with when picked: its first listed models, or empty to type in. */
const defaultModels = (p: AiProvider) => {
  const models = p === 'none' ? [] : PROVIDERS[p].models
  return { escalationModel: models[0]?.id ?? '', agentModel: models[1]?.id ?? models[0]?.id ?? '' }
}

type Form = Omit<AiSettings, 'apiKey' | 'updatedAt'>

const settingsQuery = { queryKey: ['settings', 'ai'], queryFn: () => api<AiSettings>('/settings/ai') }

/**
 * AI settings (admin): the provider and its API key, the models for ML escalation and the
 * platform agent, when the ML is unsure enough to ask the LLM, and the call limits. The key is
 * write-only: the server keeps it encrypted and shows only its mask.
 */
export function AdminAiPage() {
  const { data, error } = useQuery(settingsQuery)
  const audit = useQuery({
    queryKey: ['settings', 'audit'],
    queryFn: () => api<SettingsAuditEntry[]>('/settings/audit?area=ai'),
  })

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Ustawienia AI</h1>
          <p className="muted page-desc">
            Model językowy dostaje do oceny niepewne wykrycia ML, a agent platformy działa na tym samym kluczu. Klucz
            jest przechowywany zaszyfrowany w bazie danych, nie w zmiennych środowiskowych.
          </p>
        </div>
      </div>
      <ErrorBox error={error} />
      {data && (
        <>
          <KeyCard settings={data} />
          {/* Remounted after each save, so the form starts from what the server keeps. */}
          <SettingsForm key={data.updatedAt} settings={data} />
        </>
      )}
      {data && <UsageCard settings={data} />}
      <section className="card settings-card">
        <h2>Historia zmian</h2>
        {audit.data?.length ? (
          <ul className="audit-list">
            {audit.data.map((a) => (
              <li key={`${a.at}-${a.change}`}>
                <span className="muted small nowrap">{formatDateTime(a.at)}</span>
                <span>{a.user ?? 'nieznany użytkownik'}</span>
                <span>{a.change}</span>
              </li>
            ))}
          </ul>
        ) : (
          <p className="muted">Ustawień jeszcze nie zmieniano.</p>
        )}
      </section>
    </>
  )
}

function KeyCard({ settings }: { settings: AiSettings }) {
  const queryClient = useQueryClient()
  const [value, setValue] = useState('')
  const refresh = () => queryClient.invalidateQueries({ queryKey: ['settings'] })
  const save = useMutation({
    mutationFn: (apiKey: string) => api('/settings/ai/key', { method: 'PUT', json: { apiKey } }),
    onSuccess: () => {
      setValue('')
      refresh()
    },
  })
  const remove = useMutation({
    mutationFn: () => api('/settings/ai/key', { method: 'DELETE' }),
    onSuccess: refresh,
  })
  const fieldError = save.error instanceof ApiError ? save.error.fieldErrors.apiKey?.[0] : undefined

  return (
    <section className="card settings-card">
      <h2>Klucz API</h2>
      <p className="key-status">
        {settings.apiKey ? (
          <>
            Zapisany klucz <code>{settings.apiKey.hint}</code>, zmieniony {formatAgo(settings.apiKey.updatedAt)}.
          </>
        ) : (
          'Brak klucza: eskalacja i agent nie mogą działać.'
        )}
      </p>
      <form
        className="settings-row"
        onSubmit={(e) => {
          e.preventDefault()
          save.mutate(value)
        }}
      >
        <Field
          label={settings.apiKey ? 'Nowy klucz (zastąpi obecny)' : 'Klucz API'}
          error={fieldError}
          hint="Po zapisaniu nie da się go odczytać, widać tylko początek i koniec."
        >
          <input
            type="password"
            autoComplete="off"
            spellCheck={false}
            value={value}
            onChange={(e) => setValue(e.target.value)}
            placeholder={settings.provider === 'none' ? '' : PROVIDERS[settings.provider].keyPlaceholder}
          />
        </Field>
        <button className="btn btn-primary" disabled={!value.trim() || save.isPending}>
          Zapisz klucz
        </button>
        {settings.apiKey && (
          <button
            type="button"
            className="btn btn-ghost"
            disabled={remove.isPending}
            onClick={() => {
              if (window.confirm('Usunąć klucz API? Eskalacja i agent zostaną wyłączone.')) remove.mutate()
            }}
          >
            Usuń klucz
          </button>
        )}
      </form>
      {!fieldError && <ErrorBox error={save.error ?? remove.error} />}
      {settings.apiKey && settings.provider !== 'none' && <ConnectionTestRow />}
    </section>
  )
}

/** Sends one tiny request with the saved provider, key and escalation model. */
function ConnectionTestRow() {
  const test = useMutation({ mutationFn: () => api<ConnectionTest>('/settings/ai/test', { method: 'POST' }) })
  const result = test.data
  return (
    <div className="settings-row">
      <button type="button" className="btn btn-ghost" disabled={test.isPending} onClick={() => test.mutate()}>
        {test.isPending ? 'Testowanie…' : 'Testuj połączenie'}
      </button>
      {result && (
        <p className={result.ok ? 'test-ok' : 'field-error'} role="status">
          {result.ok
            ? `Działa: ${result.model} odpowiedział „${result.reply ?? ''}” w ${result.latencyMs} ms.`
            : `Błąd (${result.model}): ${result.error}`}
        </p>
      )}
      <ErrorBox error={test.error} />
    </div>
  )
}

function ModelSelect({
  provider,
  value,
  onChange,
  label,
  error,
}: {
  provider: AiProvider
  value: string
  onChange: (v: string) => void
  label: string
  error?: string
}) {
  const info = provider === 'none' ? undefined : PROVIDERS[provider]
  const models = info?.models ?? []
  const known = models.some((m) => m.id === value)
  const price = models.find((m) => m.id === value)?.price
  return (
    <Field
      label={label}
      error={error}
      hint={`Cena za milion tokenów (wejście / wyjście): ${price ?? 'zgodnie z cennikiem providera'}.`}
    >
      {models.length > 0 && (
        <select
          value={known ? value : 'other'}
          onChange={(e) => onChange(e.target.value === 'other' ? '' : e.target.value)}
        >
          {models.map((m) => (
            <option key={m.id} value={m.id}>
              {m.label}
            </option>
          ))}
          <option value="other">Inny identyfikator…</option>
        </select>
      )}
      {!known && (
        <input value={value} onChange={(e) => onChange(e.target.value)} placeholder={`np. ${info?.example ?? ''}`} />
      )}
    </Field>
  )
}

const formOf = (s: AiSettings): Form => ({
  provider: s.provider,
  escalationModel: s.escalationModel,
  agentModel: s.agentModel,
  escalationEnabled: s.escalationEnabled,
  agentEnabled: s.agentEnabled,
  uncertaintyMin: s.uncertaintyMin,
  uncertaintyMax: s.uncertaintyMax,
  maxCallsPerHour: s.maxCallsPerHour,
  maxCallsPerDay: s.maxCallsPerDay,
  monthlyBudgetUsd: s.monthlyBudgetUsd,
  maxCallsPerMinute: s.maxCallsPerMinute,
  escalationCooldownMinutes: s.escalationCooldownMinutes,
  agentMaxCallsPerHour: s.agentMaxCallsPerHour,
  agentMaxCallsPerUserPerDay: s.agentMaxCallsPerUserPerDay,
  maxTokensPerDay: s.maxTokensPerDay,
  inputPricePerMTokUsd: s.inputPricePerMTokUsd,
  outputPricePerMTokUsd: s.outputPricePerMTokUsd,
  escalationFallback: s.escalationFallback,
})

const PURPOSES: Record<string, string> = { escalation: 'Eskalacja', agent: 'Agent', test: 'Test połączenia' }
const usd = (v: number) => `${v.toLocaleString('pl-PL', { maximumFractionDigits: 4 })} USD`
const of = (used: number, limit: number) => (limit > 0 ? `${used} / ${limit}` : `${used} (bez limitu)`)

/** Calls, tokens and estimated cost per purpose, what the limits allow, and the latest calls. */
function UsageCard({ settings }: { settings: AiSettings }) {
  const { data, error } = useQuery({
    queryKey: ['settings', 'usage'],
    queryFn: () => api<AiUsage>('/settings/ai/usage'),
    refetchInterval: 30_000,
  })
  const rows = data ? Object.keys(PURPOSES).filter((p) => data.month[p]) : []
  return (
    <section className="card settings-card">
      <h2>Zużycie</h2>
      <ErrorBox error={error} />
      {data && (
        <>
          {data.escalationRefusal && (
            <p className="field-error" role="status">
              Eskalacja wstrzymana: {data.escalationRefusal}
            </p>
          )}
          <ul className="usage-limits">
            <li>Eskalacja w ostatniej minucie: {of(data.used.escalationLastMinute, settings.maxCallsPerMinute)}</li>
            <li>Eskalacja w ostatniej godzinie: {of(data.used.escalationLastHour, settings.maxCallsPerHour)}</li>
            <li>Eskalacja w ostatniej dobie: {of(data.used.escalationLastDay, settings.maxCallsPerDay)}</li>
            <li>Agent w ostatniej godzinie: {of(data.used.agentLastHour, settings.agentMaxCallsPerHour)}</li>
            <li>Tokeny w ostatniej dobie: {of(data.used.tokensLastDay, settings.maxTokensPerDay)}</li>
            <li>
              Koszt w tym miesiącu: {usd(data.used.costThisMonth)}
              {settings.monthlyBudgetUsd > 0 && ` z ${usd(settings.monthlyBudgetUsd)}`}
            </li>
          </ul>
          {rows.length ? (
            <div className="table-scroll">
              <table className="table">
                <thead>
                  <tr>
                    <th>Cel</th>
                    <th>Zapytania (24 h / miesiąc)</th>
                    <th>Błędy (miesiąc)</th>
                    <th>Tokeny we / wy (miesiąc)</th>
                    <th>Koszt (miesiąc)</th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((p) => (
                    <tr key={p}>
                      <td>{PURPOSES[p]}</td>
                      <td>
                        {data.day[p]?.calls ?? 0} / {data.month[p].calls}
                      </td>
                      <td>{data.month[p].errors}</td>
                      <td>
                        {data.month[p].inputTokens} / {data.month[p].outputTokens}
                      </td>
                      <td>{usd(data.month[p].costUsd)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            <p className="muted">W tym miesiącu nie było wywołań modelu.</p>
          )}
          {data.recent.length > 0 && (
            <>
              <h3>Ostatnie wywołania</h3>
              <ul className="audit-list">
                {data.recent.map((c) => (
                  <li key={`${c.at}-${c.purpose}-${c.durationMs}`}>
                    <span className="muted small nowrap">{formatDateTime(c.at)}</span>
                    <span>
                      {PURPOSES[c.purpose] ?? c.purpose}
                      {c.user && ` · ${c.user}`} · {c.model}
                    </span>
                    <span className={c.error ? 'field-error' : undefined}>
                      {c.error ?? `${c.inputTokens}+${c.outputTokens} tok., ${usd(c.costUsd)}, ${c.durationMs} ms`}
                    </span>
                  </li>
                ))}
              </ul>
            </>
          )}
        </>
      )}
    </section>
  )
}

function SettingsForm({ settings }: { settings: AiSettings }) {
  const queryClient = useQueryClient()
  const initial = formOf(settings)
  const [form, setForm] = useState<Form>(initial)
  const set = <K extends keyof Form>(key: K, value: Form[K]) => setForm({ ...form, [key]: value })
  const save = useMutation({
    mutationFn: (f: Form) => api<AiSettings>('/settings/ai', { method: 'PUT', json: f }),
    onSuccess: (saved) => {
      queryClient.setQueryData(['settings', 'ai'], saved)
      queryClient.invalidateQueries({ queryKey: ['settings', 'audit'] })
    },
  })
  const errors = save.error instanceof ApiError ? save.error.fieldErrors : {}
  const err = (k: string) => errors[k]?.[0]
  const num = (v: string) => (v === '' ? 0 : Number(v.replace(',', '.')))
  const dirty = JSON.stringify(form) !== JSON.stringify(initial)

  return (
    <form
      className="card settings-card"
      onSubmit={(e) => {
        e.preventDefault()
        save.mutate(form)
      }}
    >
      <h2>Provider i modele</h2>
      <div className="settings-grid">
        <Field label="Provider" error={err('provider')}>
          <select
            value={form.provider}
            onChange={(e) => {
              const provider = e.target.value as AiProvider
              setForm({ ...form, provider, ...defaultModels(provider) })
            }}
          >
            <option value="none">Brak (AI wyłączone)</option>
            {Object.entries(PROVIDERS).map(([id, p]) => (
              <option key={id} value={id}>
                {p.label}
              </option>
            ))}
          </select>
        </Field>
      </div>

      <h3>Eskalacja niepewnych wykryć ML</h3>
      <label className="check">
        <input
          type="checkbox"
          checked={form.escalationEnabled}
          onChange={(e) => set('escalationEnabled', e.target.checked)}
        />
        Pytaj model językowy, gdy ML nie jest pewne
      </label>
      <div className="settings-grid">
        <ModelSelect
          label="Model eskalacji"
          provider={form.provider}
          error={err('escalationModel')}
          value={form.escalationModel}
          onChange={(v) => set('escalationModel', v)}
        />
        <Field
          label="Niepewność od"
          error={err('uncertaintyMin')}
          hint="Wynik ML (0–1), od którego wykrycie idzie do modelu."
        >
          <input
            type="number"
            min={0}
            max={1}
            step={0.05}
            value={form.uncertaintyMin}
            onChange={(e) => set('uncertaintyMin', num(e.target.value))}
          />
        </Field>
        <Field label="Niepewność do" error={err('uncertaintyMax')} hint="Powyżej tej wartości ML decyduje samo.">
          <input
            type="number"
            min={0}
            max={1}
            step={0.05}
            value={form.uncertaintyMax}
            onChange={(e) => set('uncertaintyMax', num(e.target.value))}
          />
        </Field>
        <Field
          label="Gdy model nie odpowie"
          error={err('escalationFallback')}
          hint="Limit wyczerpany, błąd providera lub nieczytelna odpowiedź. Zawsze trafia do logu."
        >
          <select
            value={form.escalationFallback}
            onChange={(e) => set('escalationFallback', e.target.value as Form['escalationFallback'])}
          >
            <option value="ml">Zostaw werdykt ML</option>
            <option value="skip">Pomiń wykrycie</option>
          </select>
        </Field>
      </div>

      <h3>Agent platformy</h3>
      <label className="check">
        <input type="checkbox" checked={form.agentEnabled} onChange={(e) => set('agentEnabled', e.target.checked)} />
        Włącz agenta (raporty, analiza, zmiany dashboardów na polecenie użytkownika)
      </label>
      <div className="settings-grid">
        <ModelSelect
          label="Model agenta"
          provider={form.provider}
          error={err('agentModel')}
          value={form.agentModel}
          onChange={(v) => set('agentModel', v)}
        />
      </div>

      <h3>Limity</h3>
      <p className="muted small">0 = bez limitu. Liczniki są w bazie, więc obejmują wszystkie instancje API.</p>
      <h4>Eskalacja</h4>
      <div className="settings-grid">
        <Field label="Zapytań na minutę" error={err('maxCallsPerMinute')}>
          <input
            type="number"
            min={0}
            value={form.maxCallsPerMinute}
            onChange={(e) => set('maxCallsPerMinute', num(e.target.value))}
          />
        </Field>
        <Field label="Zapytań na godzinę" error={err('maxCallsPerHour')}>
          <input
            type="number"
            min={0}
            value={form.maxCallsPerHour}
            onChange={(e) => set('maxCallsPerHour', num(e.target.value))}
          />
        </Field>
        <Field label="Zapytań na dobę" error={err('maxCallsPerDay')}>
          <input
            type="number"
            min={0}
            value={form.maxCallsPerDay}
            onChange={(e) => set('maxCallsPerDay', num(e.target.value))}
          />
        </Field>
        <Field
          label="Odstęp dla czujnika (min)"
          error={err('escalationCooldownMinutes')}
          hint="Najwyżej jedno zapytanie o ten sam czujnik w tym czasie."
        >
          <input
            type="number"
            min={0}
            value={form.escalationCooldownMinutes}
            onChange={(e) => set('escalationCooldownMinutes', num(e.target.value))}
          />
        </Field>
      </div>
      <h4>Agent</h4>
      <div className="settings-grid">
        <Field
          label="Zapytań na godzinę (wszyscy)"
          error={err('agentMaxCallsPerHour')}
          hint="Każdy krok rozmowy to jedno zapytanie."
        >
          <input
            type="number"
            min={0}
            value={form.agentMaxCallsPerHour}
            onChange={(e) => set('agentMaxCallsPerHour', num(e.target.value))}
          />
        </Field>
        <Field label="Zapytań na użytkownika na dobę" error={err('agentMaxCallsPerUserPerDay')}>
          <input
            type="number"
            min={0}
            value={form.agentMaxCallsPerUserPerDay}
            onChange={(e) => set('agentMaxCallsPerUserPerDay', num(e.target.value))}
          />
        </Field>
      </div>
      <h4>Budżet</h4>
      <div className="settings-grid">
        <Field label="Tokenów na dobę" error={err('maxTokensPerDay')}>
          <input
            type="number"
            min={0}
            value={form.maxTokensPerDay}
            onChange={(e) => set('maxTokensPerDay', num(e.target.value))}
          />
        </Field>
        <Field
          label="Budżet miesięczny (USD)"
          error={err('monthlyBudgetUsd')}
          hint="Po przekroczeniu AI się wstrzymuje."
        >
          <input
            type="number"
            min={0}
            step={1}
            value={form.monthlyBudgetUsd}
            onChange={(e) => set('monthlyBudgetUsd', num(e.target.value))}
          />
        </Field>
        <Field
          label="Cena wejścia (USD / 1M tokenów)"
          error={err('inputPricePerMTokUsd')}
          hint="Z cennika providera, do szacowania kosztu."
        >
          <input
            type="number"
            min={0}
            step={0.01}
            value={form.inputPricePerMTokUsd}
            onChange={(e) => set('inputPricePerMTokUsd', num(e.target.value))}
          />
        </Field>
        <Field label="Cena wyjścia (USD / 1M tokenów)" error={err('outputPricePerMTokUsd')}>
          <input
            type="number"
            min={0}
            step={0.01}
            value={form.outputPricePerMTokUsd}
            onChange={(e) => set('outputPricePerMTokUsd', num(e.target.value))}
          />
        </Field>
      </div>

      {err('apiKey') && <p className="field-error">{err('apiKey')}</p>}
      <div className="settings-actions">
        <button className="btn btn-primary" disabled={!dirty || save.isPending}>
          Zapisz ustawienia
        </button>
        {dirty && (
          <button type="button" className="btn btn-ghost" onClick={() => setForm(initial)}>
            Cofnij zmiany
          </button>
        )}
      </div>
    </form>
  )
}
