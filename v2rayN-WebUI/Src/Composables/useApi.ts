import type { ApiError, ApiInit, Dict } from './types'
import { resolveApiUrl } from './apiEndpoint'

function isBasicChallenge(response: Response): boolean {
  return /^\s*Basic(?:\s|$)/i.test(response.headers.get('WWW-Authenticate') || '')
}

function isSessionUnauthorized(response: Response, payload: Dict | null): boolean {
  // Basic Auth and the app session both use 401; only the session error clears the app token.
  return response.status === 401 && payload?.code === 'unauthorized' && !isBasicChallenge(response)
}

export function useApi(options: {
  getToken: () => string
  onUnauthorized: () => void
  translateKey: (key?: string | null) => string
}) {
  let requestGeneration = 0
  const pendingRequests = new Set<AbortController>()

  function cancelPendingRequests() {
    requestGeneration += 1
    for (const controller of pendingRequests) controller.abort()
    pendingRequests.clear()
  }

  async function performRequest(path: string, init: ApiInit = {}, binary = false, publicRequest = false): Promise<any> {
    const generation = requestGeneration
    const url = resolveApiUrl(path)
    const controller = new AbortController()
    const headers = new Headers(init.headers)
    const token = options.getToken()
    headers.delete('Authorization')
    headers.delete('X-Session-Token')
    if (token && !publicRequest) headers.set('X-Session-Token', token)
    let body: BodyInit | undefined
    if (init.body && typeof init.body === 'object' && !(init.body instanceof FormData) && !(init.body instanceof Blob)) {
      headers.set('Content-Type', 'application/json')
      body = JSON.stringify(init.body)
    } else if (init.body !== undefined && init.body !== null) {
      body = init.body as BodyInit
    }
    const signal = init.signal ? AbortSignal.any([controller.signal, init.signal]) : controller.signal
    pendingRequests.add(controller)
    try {
      const response = await fetch(url, { ...init, headers, body, signal, credentials: 'same-origin', redirect: 'error' })
      const payload = response.status === 204 || (binary && response.ok) ? null : await response.json().catch(() => null)
      if (signal.aborted || generation !== requestGeneration || token !== options.getToken()) {
        throw new DOMException('The API session changed.', 'AbortError')
      }
      if (publicRequest) return { response, payload }
      if (isSessionUnauthorized(response, payload)) options.onUnauthorized()
      if (!response.ok || payload?.success === false) {
        const message = payload?.messageKey
          ? options.translateKey(payload.messageKey)
          : payload?.code || `${options.translateKey('common.unknownError')} (HTTP ${response.status})`
        const error = new Error(message) as ApiError
        error.messageKey = payload?.messageKey
        error.code = payload?.code
        error.data = payload?.data
        error.status = response.status
        throw error
      }
      if (binary) {
        const blob = await response.blob()
        if (signal.aborted || generation !== requestGeneration || token !== options.getToken()) {
          throw new DOMException('The API session changed.', 'AbortError')
        }
        return { blob, filename: response.headers.get('Content-Disposition')?.match(/filename="?([^";]+)"?/i)?.[1] || 'v2rayN-backup.zip' }
      }
      return payload || {}
    } catch (error) {
      // A valid 401 clears the session synchronously, which also cancels requests.
      // Keep that HTTP failure rather than misclassifying our own cleanup as a switch.
      if ((error as ApiError)?.status) throw error
      if (signal.aborted || generation !== requestGeneration) {
        if (generation === requestGeneration && (signal.reason as Error)?.name === 'TimeoutError') {
          throw new Error(options.translateKey('backend.timeout'))
        }
        throw new DOMException('The session changed.', 'AbortError')
      }
      if (error instanceof TypeError) throw new Error(options.translateKey('backend.networkFailure'))
      throw error
    } finally {
      pendingRequests.delete(controller)
    }
  }

  async function request(path: string, init: ApiInit = {}): Promise<Dict> {
    return performRequest(path, init)
  }

  async function download(path: string): Promise<{ blob: Blob; filename: string }> {
    return performRequest(path, {}, true)
  }

  async function data(path: string, init: ApiInit = {}): Promise<any> {
    const payload = await request(path, init)
    return payload && typeof payload === 'object' && 'data' in payload ? payload.data : payload
  }

  function operationMessage(payload: Dict, fallback = 'common.operationDone') {
    return options.translateKey(payload?.messageKey || fallback)
  }

  function queryPath(path: string, values: Dict): string {
    const query = new URLSearchParams()
    Object.entries(values).forEach(([key, value]) => {
      if (value !== undefined && value !== null && value !== '') query.set(key, String(value))
    })
    return query.size ? `${path}?${query}` : path
  }

  function canonicalCode(value: unknown, codes: string[]): string {
    const match = codes.find((code) => code.toLocaleLowerCase() === String(value ?? '').toLocaleLowerCase())
    return match || String(value ?? '')
  }

  function coreTypeRoute(value: string): string {
    return value.toLocaleLowerCase() === 'xray' ? 'Xray' : value
  }

  return {
    request, download, data, operationMessage, queryPath, canonicalCode, coreTypeRoute, cancelPendingRequests,
    publicRequest: (path: string, init: ApiInit = {}) => performRequest(path, init, false, true) as Promise<{ response: Response; payload: any }>,
    resolveUrl: (path: string) => resolveApiUrl(path),
  }
}

export type ApiClient = ReturnType<typeof useApi>
