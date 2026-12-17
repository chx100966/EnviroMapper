// Shapes returned by the EnviroMapper API (backend/src/EnviroMapper.Api/Endpoints/Dtos.cs).

export type Mode = 'agriculture' | 'industry' | 'weather'
export type Role = 'Admin' | 'User'

export interface User {
  id: string
  email: string
  displayName: string
  role: Role
  createdAt: string
}

export interface LoginResponse {
  token: string
  expiresAt: string
  user: User
}

export interface SensorInfo {
  key: string
  label: string
  unit: string
  min: number
  max: number
}

export interface ModeInfo {
  key: Mode
  label: string
  sensors: SensorInfo[]
}

export interface LatestReading {
  deviceId: string
  mode: Mode
  sensor: string
  value: number
  time: string
}

export interface Device {
  id: string
  name: string
  mode: Mode
  location: string | null
  latitude: number | null
  longitude: number | null
  description: string | null
  createdAt: string
  lastSeen: string | null
  latest: LatestReading[]
  activeAlerts: number
}

export interface DeviceRequest {
  id: string
  name: string
  mode: Mode
  location: string | null
  latitude: number | null
  longitude: number | null
  description: string | null
}

export interface SeenDevice {
  deviceId: string
  mode: Mode
  lastSeen: string
}

export interface SeriesPoint {
  time: string
  avg: number
  min: number
  max: number
}

export interface ReadingsResult {
  from: string
  to: string
  bucketSeconds: number
  series: { sensor: string; points: SeriesPoint[] }[]
}

/** A reading a model flagged as anomalous (GET /devices/{id}/ai). */
export interface AnomalyPoint {
  time: string
  sensor: string
  model: string
  score: number
}

export interface PredictionSeries {
  sensor: string
  model: string
  points: { time: string; value: number }[]
}

export interface AiResultsResult {
  from: string
  to: string
  bucketSeconds: number
  anomalies: AnomalyPoint[]
  predictions: PredictionSeries[]
}

export interface Threshold {
  sensor: string
  min: number | null
  max: number | null
  enabled: boolean
}

export type AlertStatus = 'open' | 'acknowledged' | 'resolved'

export interface Alert {
  id: string
  deviceId: string
  sensor: string
  source: 'threshold' | 'ai'
  status: AlertStatus
  message: string
  kind: 'above' | 'below' | null
  limit: number | null
  peakValue: number
  lastValue: number
  startedAt: string
  lastSeenAt: string
  resolvedAt: string | null
  acknowledgedAt: string | null
  /** AI alerts: the ML verdict went to the LLM, which decided ('llm') or couldn't ('fallback'). */
  escalation: 'llm' | 'fallback' | null
  /** The LLM that decided. */
  escalationModel: string | null
}

/** A validated device message pushed live by the API (SignalR "reading"). */
export interface LiveReading {
  messageId: string
  deviceId: string
  mode: Mode
  timestamp: string
  readings: Record<string, number>
}

export interface SensorSummary {
  sensor: string
  label: string
  unit: string
  count: number
  avg: number
  min: number
  max: number
}

/** Alerts that started in the period: all, by source, and how many are still not resolved. */
export interface AlertCounts {
  total: number
  threshold: number
  ai: number
  open: number
}

export interface DeviceReport {
  id: string
  name: string
  location: string | null
  sensors: SensorSummary[]
  alerts: AlertCounts
}

/** GET /reports/{mode}?from&to */
export interface ModeReport {
  mode: Mode
  label: string
  from: string
  to: string
  devices: DeviceReport[]
  sensors: SensorSummary[]
  alerts: AlertCounts
}

/** GET /dashboards; the definition is the frontend's panel JSON (lib/dashboards). */
export interface DashboardInfo {
  id: string
  name: string
  description: string | null
  shared: boolean
  ownerId: string
  ownerName: string
  canEdit: boolean
  definition: unknown
  createdAt: string
  updatedAt: string
}

export interface DashboardRequest {
  name: string
  description: string | null
  shared: boolean
  definition: { panels: unknown[] }
}

/** GET /settings/ai (admin). The API key itself is never returned, only its mask. */
export type AiProvider = 'none' | 'anthropic' | 'openai' | 'openrouter' | 'google'

export interface AiSettings {
  provider: AiProvider
  escalationModel: string
  agentModel: string
  escalationEnabled: boolean
  agentEnabled: boolean
  uncertaintyMin: number
  uncertaintyMax: number
  maxCallsPerHour: number
  maxCallsPerDay: number
  monthlyBudgetUsd: number
  maxCallsPerMinute: number
  escalationCooldownMinutes: number
  agentMaxCallsPerHour: number
  agentMaxCallsPerUserPerDay: number
  maxTokensPerDay: number
  inputPricePerMTokUsd: number
  outputPricePerMTokUsd: number
  /** Without an LLM decision (limit, error): keep the ML verdict, or skip the finding. */
  escalationFallback: 'ml' | 'skip'
  apiKey: { hint: string; updatedAt: string } | null
  updatedAt: string
}

export interface UsageTotals {
  calls: number
  errors: number
  inputTokens: number
  outputTokens: number
  costUsd: number
}

/** GET /settings/ai/usage (admin): totals per purpose (test, escalation, agent), limits used, latest calls. */
export interface AiUsage {
  day: Record<string, UsageTotals>
  month: Record<string, UsageTotals>
  used: {
    escalationLastMinute: number
    escalationLastHour: number
    escalationLastDay: number
    agentLastHour: number
    tokensLastDay: number
    costThisMonth: number
  }
  escalationRefusal: string | null
  recent: {
    at: string
    purpose: string
    user: string | null
    model: string
    inputTokens: number
    outputTokens: number
    costUsd: number
    durationMs: number
    error: string | null
  }[]
}

/** POST /settings/ai/test: one tiny request with the saved provider, key and escalation model. */
export interface ConnectionTest {
  ok: boolean
  provider: AiProvider
  model: string
  latencyMs: number
  reply: string | null
  error: string | null
}

export interface SettingsAuditEntry {
  at: string
  user: string | null
  area: string
  change: string
}

/** One step of the agent, streamed by POST /agent/messages and /agent/conversations/{id}/confirm. */
export interface AgentEvent {
  type: 'conversation' | 'text' | 'action' | 'confirm' | 'error' | 'done'
  text?: string | null
  tool?: string | null
  ok?: boolean | null
  input?: Record<string, unknown> | null
}

export interface AgentConversation {
  id: string
  title: string
  updatedAt: string
}

export interface AgentEntry {
  role: 'user' | 'assistant' | 'action'
  text: string
  tool?: string | null
}

export interface AgentConversationDetail {
  id: string
  title: string
  entries: AgentEntry[]
  pending: AgentEvent | null
}
