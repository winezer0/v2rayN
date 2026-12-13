type Inbound = Record<string, any>

export function initialAdditionalMixedPort(savedPort: unknown, localPort: unknown): number | null {
  const saved = Number(savedPort), local = Number(localPort)
  return saved > 0 ? saved : Number.isInteger(local) && local > 0 && local < 65535 ? local + 1 : null
}

function credentialsValid(auth: Inbound): boolean {
  const user = String(auth.user || ''), password = String(auth.password || '')
  return Boolean(user.trim()) && !user.includes(':') && new TextEncoder().encode(user).length <= 255
    && (password ? Boolean(password.trim()) && new TextEncoder().encode(password).length <= 255
      : Boolean(auth.passwordConfigured && !auth.clearPassword))
}

export function localMixedError(form: Inbound): string | null {
  const auth = form.localAuthentication || {}
  const networkAccessWithoutAuth = Boolean(form.allowLANConn) && !auth.enabled
  const enabledAuthWithInvalidCredentials = auth.enabled && !credentialsValid(auth)
  return networkAccessWithoutAuth || enabledAuthWithInvalidCredentials
    ? 'settings.localMixedCredentialsRequired'
    : null
}

export function additionalMixedError(form: Inbound, saved: Inbound = {}): string | null {
  if (saved?.mixedMigrationChoices?.length && !form.mixedMigrationChoice) return 'settings.mixedMigrationRequired'
  const extra = form.additionalMixed || {}
  if (!extra.enabled) return null
  if (!Number.isInteger(Number(extra.port)) || Number(extra.port) < 1 || Number(extra.port) > 65535) return 'settings.mixedPortRequired'
  const port = Number(extra.port), local = Number(form.localPort)
  if ([local, local + 3, local + 4, local + 5].includes(port)
    || (form.shadowsocks?.enabled && Number(form.shadowsocks.port) === port)) return 'settings.inboundPortConflict'
  if (!credentialsValid(extra)) return 'settings.mixedCredentialsRequired'
  return null
}
