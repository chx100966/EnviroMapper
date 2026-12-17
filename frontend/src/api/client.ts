// Thin fetch wrapper for the API. The API is served from the same origin under /api (CloudFront in
// AWS, nginx in the container, the Vite proxy in development), so there is no base URL and no CORS.

const TOKEN_KEY = 'enviromapper.token'

export const tokenStore = {
  get: () => localStorage.getItem(TOKEN_KEY),
  set: (token: string) => localStorage.setItem(TOKEN_KEY, token),
  clear: () => localStorage.removeItem(TOKEN_KEY),
}

/** Error with the API's problem details (RFC 9457): title/detail and per-field validation errors. */
export class ApiError extends Error {
  readonly status: number
  readonly fieldErrors: Record<string, string[]>

  constructor(status: number, message: string, fieldErrors: Record<string, string[]> = {}) {
    super(message)
    this.status = status
    this.fieldErrors = fieldErrors
  }
}

let onUnauthorized: () => void = () => {}

/** Called when the API answers 401 (token expired or revoked): the app signs out. */
export function setUnauthorizedHandler(handler: () => void) {
  onUnauthorized = handler
}

/** The API's problem details of a failed response as an ApiError. */
export async function apiError(response: Response): Promise<ApiError> {
  let message = `Błąd ${response.status}`
  let fieldErrors: Record<string, string[]> = {}
  try {
    const problem = await response.json()
    message = problem.detail ?? problem.title ?? message
    fieldErrors = problem.errors ?? {}
    const first = Object.values(fieldErrors)[0]
    if (first?.length) message = first[0]
  } catch {
    // not JSON - keep the generic message
  }
  return new ApiError(response.status, message, fieldErrors)
}

/** Sends a request with the signed-in user's token; signs out on 401. */
export async function authorizedFetch(path: string, init: RequestInit & { json?: unknown } = {}): Promise<Response> {
  const headers = new Headers(init.headers)
  const token = tokenStore.get()
  if (token) headers.set('Authorization', `Bearer ${token}`)
  let body = init.body
  if (init.json !== undefined) {
    headers.set('Content-Type', 'application/json')
    body = JSON.stringify(init.json)
  }
  const response = await fetch(`/api${path}`, { ...init, headers, body })
  if (response.status === 401 && token && !path.startsWith('/auth/login')) {
    onUnauthorized()
  }
  return response
}

export async function api<T>(path: string, init: RequestInit & { json?: unknown } = {}): Promise<T> {
  const response = await authorizedFetch(path, init)
  if (!response.ok) throw await apiError(response)
  if (response.status === 204) return undefined as T
  return (await response.json()) as T
}
