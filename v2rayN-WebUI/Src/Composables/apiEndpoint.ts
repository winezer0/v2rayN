// The UI and API share a browser origin. Reverse proxies may route /api to a
// separate backend, but the browser never selects or contacts another host.
export function resolveApiUrl(path: string): string {
  if (!/^\/api(?:\/|\?|$)/.test(path) || /[\\#\u0000-\u001f]/.test(path)) {
    throw new Error('Invalid API route')
  }

  const origin = globalThis.location?.origin || 'http://resolver.invalid'
  const url = new URL(path, origin)
  if (url.origin !== origin || (url.pathname !== '/api' && !url.pathname.startsWith('/api/'))) {
    throw new Error('Invalid API route')
  }
  return url.pathname + url.search
}

export function sessionStorageKey(origin = globalThis.location?.origin || ''): string {
  return 'v2rayn-api-session:' + encodeURIComponent(origin || 'same-origin')
}

// Old releases let each browser store arbitrary Backend hosts and per-host
// sessions. Keep only the current same-origin session during migration.
export function clearLegacyBackendStorage(currentSessionKey = sessionStorageKey()): void {
  try {
    localStorage.removeItem('v2rayn-api-endpoint')
    localStorage.removeItem('v2rayn-api-endpoint-history')
    localStorage.removeItem('v2rayn-web-token')
    for (let index = localStorage.length - 1; index >= 0; index -= 1) {
      const key = localStorage.key(index)
      if (!key) continue
      if (key.startsWith('v2rayn-api-session:') && key !== currentSessionKey) {
        localStorage.removeItem(key)
      }
    }
  } catch {
    // Storage restrictions must not prevent the same-origin UI from starting.
  }
}
