// Who raised an alert: a threshold, an ML model alone, or an ML model whose uncertain verdict went to
// the LLM. Pure, so `node --test` runs alertOrigin.test.ts directly.

export type AlertOrigin = 'threshold' | 'ml' | 'llm' | 'fallback'

export const ALERT_ORIGINS: { key: AlertOrigin; label: string; hint: string }[] = [
  { key: 'threshold', label: 'Próg', hint: 'Przekroczony próg alarmowy' },
  { key: 'ml', label: 'ML', hint: 'Model ML był pewny swego werdyktu' },
  { key: 'llm', label: 'ML → LLM', hint: 'Niepewny wynik ML rozstrzygnął LLM' },
  {
    key: 'fallback',
    label: 'ML (bez LLM)',
    hint: 'Niepewny wynik ML poszedł do LLM, ale bez decyzji (limit, błąd): został werdykt ML',
  },
]

export function alertOrigin(a: { source: string; escalation?: string | null }): AlertOrigin {
  if (a.source === 'threshold') return 'threshold'
  if (a.escalation === 'llm') return 'llm'
  if (a.escalation === 'fallback') return 'fallback'
  return 'ml'
}

export const originLabel = (a: { source: string; escalation?: string | null; escalationModel?: string | null }) => {
  const origin = alertOrigin(a)
  const label = ALERT_ORIGINS.find((o) => o.key === origin)!.label
  return origin === 'llm' && a.escalationModel ? `${label} (${a.escalationModel})` : label
}
