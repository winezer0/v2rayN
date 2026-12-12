const keyLengths: Record<string, number> = {
  'aes-128-gcm': 32,
  'aes-256-gcm': 32,
  'chacha20-ietf-poly1305': 32,
  '2022-blake3-aes-128-gcm': 16,
  '2022-blake3-aes-256-gcm': 32,
  '2022-blake3-chacha20-poly1305': 32,
}

// getRandomValues also works on HTTP LAN deployments; randomUUID requires HTTPS.
export function generateShadowsocksKey(method: string): string {
  const length = keyLengths[method]
  if (!length) throw new Error('Unsupported Shadowsocks method')
  const bytes = globalThis.crypto.getRandomValues(new Uint8Array(length))
  return btoa(String.fromCharCode(...bytes))
}

interface ShadowsocksPasswordState {
  enabled?: boolean
  method?: string
  password?: string
  clearPassword?: boolean
  passwordConfigured?: boolean
  passwordCompatibleMethods?: string[]
}

export function shadowsocksPasswordError(draft: ShadowsocksPasswordState, saved: ShadowsocksPasswordState = {}): string {
  if (!draft.enabled) return ''
  const method = draft.method || ''
  const password = draft.password || ''
  if (!password) {
    if (draft.clearPassword || !saved.passwordConfigured) return 'settings.shadowsocksPasswordRequired'
    // Older servers may not advertise compatibility. Retaining an unchanged method remains safe.
    const compatible = saved.passwordCompatibleMethods?.includes(method) ?? (saved.method === method)
    return compatible ? '' : 'settings.invalidShadowsocksPassword'
  }
  if (!password.trim()) return 'settings.shadowsocksPasswordRequired'
  if (!method.startsWith('2022-')) return ''
  try {
    const decoded = atob(password)
    if (decoded.length === keyLengths[method] && btoa(decoded) === password) return ''
  } catch { /* Invalid Base64 is reported inline below. */ }
  return 'settings.invalidShadowsocksPassword'
}
