import assert from 'node:assert/strict'
import test from 'node:test'
import { readFile, readdir } from 'node:fs/promises'
import { createSourceHarness } from './helpers/loadSource.mjs'

function harnessFor(t, overrides = {}) {
  const harness = createSourceHarness()
  const names = ['fetch', 'localStorage', 'sessionStorage', 'window', 'location', 'document', 'EventSource']
  const previous = Object.fromEntries(names.map(name => [name, globalThis[name]]))
  const storage = new Map()
  globalThis.location = { origin: 'https://dashboard.example', protocol: 'https:' }
  globalThis.localStorage = {
    getItem: key => storage.get(key) ?? null,
    setItem: (key, value) => storage.set(key, value),
    removeItem: key => storage.delete(key),
    key: index => [...storage.keys()][index] ?? null,
    get length() { return storage.size },
  }
  globalThis.window = { matchMedia: () => ({ matches: false, addEventListener() {}, removeEventListener() {} }), addEventListener() {}, removeEventListener() {} }
  globalThis.document = { documentElement: { dataset: {}, style: {} }, querySelector: () => null, addEventListener() {}, removeEventListener() {} }
  Object.assign(globalThis, overrides)
  t.after(async () => {
    await harness.dispose()
    for (const name of names) {
      if (previous[name] === undefined) delete globalThis[name]
      else globalThis[name] = previous[name]
    }
  })
  return { harness, storage, endpoint: harness.loadSource('Src/Composables/apiEndpoint.ts') }
}

test('API resolver accepts only same-origin /api routes', t => {
  const { endpoint } = harnessFor(t)
  for (const route of ['/api/status', '/api/auth/login', '/api/setup', '/api/backup/download', '/api/events?sse_ticket=one&include_logs=true']) {
    assert.equal(endpoint.resolveApiUrl(route), route)
  }
  for (const route of [
    'https://evil.example/api',
    '//evil.example/api',
    '/NotifyIcon1.ico',
    '/api/../../outside',
    '/api/%2e%2e/outside',
    '/api/status#fragment',
    '/api\\status',
  ]) assert.throws(() => endpoint.resolveApiUrl(route))
})

test('session storage is scoped only to the browser origin and legacy Backend hosts are removed', t => {
  const { endpoint, storage } = harnessFor(t)
  const currentKey = endpoint.sessionStorageKey()
  assert.equal(currentKey, 'v2rayn-api-session:https%3A%2F%2Fdashboard.example')
  assert.equal(endpoint.sessionStorageKey('https://dashboard.example'), currentKey)
  assert.notEqual(endpoint.sessionStorageKey('http://127.0.0.1:5080'), currentKey)

  storage.set('v2rayn-api-endpoint', 'https://old-api.example')
  storage.set('v2rayn-api-endpoint-history', '[\"https://old-api.example\"]')
  storage.set('v2rayn-web-token', 'legacy-token')
  storage.set('v2rayn-api-session:https%3A%2F%2Fold-api.example', 'old-host-token')
  storage.set(currentKey, 'same-origin-token')
  endpoint.clearLegacyBackendStorage(currentKey)

  assert.deepEqual([...storage.entries()], [[currentKey, 'same-origin-token']])
})

test('API requests use relative paths, omit session auth for public calls, and never persist the key', async t => {
  const { harness } = harnessFor(t)
  const { useApi } = harness.loadSource('Src/Composables/useApi.ts')
  const calls = []
  globalThis.fetch = async (url, init) => {
    calls.push({ url, init })
    return Response.json({ success: true, data: {} })
  }
  const api = useApi({ getToken: () => 'same-origin-session', onUnauthorized() {}, translateKey: key => key })
  await api.publicRequest('/api/auth/login', { method: 'POST', body: { key: 'input-only-management-key' } })
  await api.request('/api/status')
  assert.equal(calls[0].url, '/api/auth/login')
  assert.equal(calls[0].init.headers.has('Authorization'), false)
  assert.equal(calls[0].init.headers.has('X-Session-Token'), false)
  assert.equal(calls[1].url, '/api/status')
  assert.equal(calls[1].init.headers.get('Authorization'), null)
  assert.equal(calls[1].init.headers.get('X-Session-Token'), 'same-origin-session')
  assert.equal(calls[1].init.credentials, 'same-origin')
  assert.equal(calls[0].init.redirect, 'error')
  assert.equal(calls[0].init.body, '{\"key\":\"input-only-management-key\"}')
})

test('API client rejects host switching and aborts requests when the session changes', async t => {
  const { harness } = harnessFor(t)
  const { useApi } = harness.loadSource('Src/Composables/useApi.ts')
  let token = 'first-session'
  let resolve
  const api = useApi({ getToken: () => token, onUnauthorized() {}, translateKey: key => key })
  globalThis.fetch = async () => new Promise(complete => { resolve = complete })
  assert.throws(() => api.resolveUrl('https://other-host.example/api/status'))
  const pending = api.request('/api/status')
  api.cancelPendingRequests()
  token = 'new-session'
  resolve(Response.json({ success: true }))
  await assert.rejects(pending, { name: 'AbortError' })
})

test('new API update identity is consumed without breaking the legacy API name', async t => {
  const { harness } = harnessFor(t)
  const { useMaintenance } = harness.loadSource('Src/Composables/useMaintenance.ts')
  let saved
  const maintenance = useMaintenance({ t: key => key, translateKey: key => key, showNotice() {}, showError: error => { throw error }, token: harness.vue.ref(''), status: harness.vue.ref(null), operations: harness.vue.ref([]), loadOperations: async () => {}, data: async path => path === '/api/web-updates' ? { name: 'v2rayN.WebAPI', selected: true } : path === '/api/core-updates' ? { targets: [], checkPreReleaseCoreTypes: [] } : path.endsWith('/progress') ? [] : {}, request: async (_path, init) => { saved = init.body; return {} }, operationMessage: () => '' })
  await maintenance.loadMaintenance()
  maintenance.maintenancePageActions.setPreReleaseTarget('v2rayN.WebAPI', true)
  await maintenance.maintenancePageActions.saveUpdateSettings()
  assert.deepEqual(saved.selectedCoreTypes, ['v2rayN.WebAPI'])
  assert.deepEqual(saved.checkPreReleaseCoreTypes, ['v2rayN.WebAPI'])
})

test('SSE uses the same-origin API route and discards a pending ticket after disconnect', async t => {
  const { harness } = harnessFor(t)
  const { useEvents } = harness.loadSource('Src/Composables/useEvents.ts')
  const { resolveApiUrl } = harness.loadSource('Src/Composables/apiEndpoint.ts')
  const sources = []
  globalThis.EventSource = class {
    constructor(url) { this.url = url; sources.push(this) }
    listeners = new Map()
    addEventListener(name, listener) { this.listeners.set(name, listener) }
    removeEventListener(name) { this.listeners.delete(name) }
    close() { this.closed = true }
  }
  let complete
  const status = harness.vue.ref(null)
  const events = harness.setup(() => useEvents({
    token: harness.vue.ref('session'),
    activePage: harness.vue.ref('nodes'),
    status,
    logs: harness.vue.ref([]),
    logTotal: harness.vue.ref(0),
    logPage: harness.vue.ref(1),
    logPageSize: 100,
    t: key => key,
    showNotice() {},
    matchesLogFilter: () => true,
    request: () => new Promise(resolve => { complete = resolve }),
    resolveUrl: route => resolveApiUrl(route),
    loadGroups: async () => {}, loadProfiles: async () => {}, loadSubscriptions: async () => {}, loadStatus: async () => {},
    loadRouting: async () => {}, loadOperations: async () => {}, onCoreUpdateProgress() {}, onCoreUpdateBatchComplete() {},
    onGeoUpdateComplete() {}, onSpeedTestResult() {}, onLogsCleared() {},
  }))
  events.openEvents()
  complete({ data: { ticket: 'one-time-ticket' } })
  await Promise.resolve()
  assert.equal(sources[0].url, '/api/events?sse_ticket=one-time-ticket&include_logs=false')
  events.openEvents()
  assert.equal(sources[0].closed, true)
  events.closeEvents()
  complete({ data: { ticket: 'old-ticket' } })
  await Promise.resolve()
  assert.equal(sources.length, 1)
  sources[0].listeners.get('status')({ data: JSON.stringify({ stale: true }) })
  assert.equal(status.value, null)
})

test('changing a session resets the old log generation before accepting new SSE entries', async t => {
  const { harness } = harnessFor(t)
  const { useEvents } = harness.loadSource('Src/Composables/useEvents.ts')
  const sources = []
  globalThis.EventSource = class {
    constructor() { sources.push(this) }
    listeners = new Map()
    addEventListener(name, listener) { this.listeners.set(name, listener) }
    removeEventListener(name) { this.listeners.delete(name) }
    close() {}
    emit(name, data) { this.listeners.get(name)?.({ data: JSON.stringify(data) }) }
  }
  const logs = harness.vue.ref([])
  const events = harness.setup(() => useEvents({
    token: harness.vue.ref('session'),
    activePage: harness.vue.ref('logs'),
    status: harness.vue.ref(null),
    logs,
    logTotal: harness.vue.ref(0),
    logPage: harness.vue.ref(1),
    logPageSize: 100,
    t: key => key,
    showNotice() {},
    matchesLogFilter: () => true,
    request: async () => ({ data: { ticket: 'ticket' } }),
    loadGroups: async () => {}, loadProfiles: async () => {}, loadSubscriptions: async () => {}, loadStatus: async () => {},
    loadRouting: async () => {}, loadOperations: async () => {}, onCoreUpdateProgress() {}, onCoreUpdateBatchComplete() {},
    onGeoUpdateComplete() {}, onSpeedTestResult() {}, onLogsCleared() {},
  }))
  events.openEvents()
  await Promise.resolve()
  sources[0].emit('logs-cleared', { generation: 10 })
  events.resetEvents()
  events.openEvents()
  await Promise.resolve()
  sources[1].emit('log', { generation: 0, message: 'stale log' })
  await new Promise(resolve => setTimeout(resolve, 100))
  assert.deepEqual(logs.value, [{ generation: 0, message: 'stale log' }])
})

test('one setup-key input satisfies the API confirmation contract without persisting the key', async t => {
  const { harness, storage, endpoint } = harnessFor(t)
  const { useApi } = harness.loadSource('Src/Composables/useApi.ts')
  const { useSession } = harness.loadSource('Src/Composables/useSession.ts')
  const calls = []
  globalThis.fetch = async (url, init) => {
    calls.push({ url, init })
    return Response.json({ success: true, token: 'new-session-token' })
  }
  const token = harness.vue.ref('')
  const api = useApi({ getToken: () => token.value, onUnauthorized() {}, translateKey: key => key })
  const session = harness.setup(() => useSession({
    token,
    authenticated: harness.vue.ref(false),
    loading: harness.vue.ref(false),
    ...api,
    t: key => key,
    showNotice() {},
    showError: error => { throw error },
    closeEvents() {},
    openEvents() {},
    refreshData: async () => {},
    loadConnectedData: async () => {},
    loadProfiles: async () => {},
    resetSessionData() {},
  }))
  session.setupAllowedFromRequest.value = true
  session.setupKey.value = 'input-only-management-key'
  await session.configureManagementKey()
  assert.equal(calls[0].url, '/api/setup')
  assert.deepEqual(JSON.parse(calls[0].init.body), {
    key: 'input-only-management-key',
    confirmKey: 'input-only-management-key',
  })
  assert.equal([...storage.values()].includes('input-only-management-key'), false)
  assert.equal(storage.get(endpoint.sessionStorageKey()), 'new-session-token')
})

test('local auth uses an ordinary API session and explicit disconnect persists until reconnect', async t => {
  const { harness, storage, endpoint } = harnessFor(t)
  const sessionStorageValues = new Map()
  globalThis.sessionStorage = {
    getItem: key => sessionStorageValues.get(key) ?? null,
    setItem: (key, value) => sessionStorageValues.set(key, value),
    removeItem: key => sessionStorageValues.delete(key),
  }
  const { useApi } = harness.loadSource('Src/Composables/useApi.ts')
  const { useSession } = harness.loadSource('Src/Composables/useSession.ts')
  const calls = []
  globalThis.fetch = async (url, init) => {
    calls.push({ url, init })
    if (url === '/api/setup/status') return Response.json({ success: true, data: {
      setupRequired: true,
      managementKeyConfigured: false,
      localAuthEnabled: true,
      localAuthAllowedFromThisRequest: true,
    } })
    if (url === '/api/auth/local-session') return Response.json({ success: true, data: { token: 'local-session-token' } })
    if (url === '/api/auth/logout') return Response.json({ success: true })
    return Response.json({ success: true, data: {} })
  }
  const token = harness.vue.ref('')
  const authenticated = harness.vue.ref(false)
  const api = useApi({ getToken: () => token.value, onUnauthorized() {}, translateKey: key => key })
  const session = harness.setup(() => useSession({
    token,
    authenticated,
    loading: harness.vue.ref(false),
    ...api,
    storageKey: () => endpoint.sessionStorageKey(),
    t: key => key,
    showNotice() {},
    showError: error => { throw error },
    closeEvents() {},
    openEvents() {},
    refreshData: async () => {},
    loadConnectedData: async () => {},
    loadProfiles: async () => {},
    resetSessionData() {},
  }))

  await session.loadSetupStatus()
  assert.equal(session.setupRequired.value, true, 'missing Management Key setup remains visible in session state')
  assert.equal(session.localAuthAvailable.value, true)
  assert.equal(await session.connectLocally(), true)
  assert.equal(session.authenticationMode.value, 'local')
  assert.equal(token.value, 'local-session-token')
  assert.equal(authenticated.value, true)
  assert.equal(calls.some(call => call.url === '/api/auth/login'), false)
  assert.equal(storage.get(endpoint.sessionStorageKey()), 'local-session-token')

  await session.disconnect()
  assert.equal(authenticated.value, false)
  assert.equal(session.manualDisconnect.value, true)
  assert.equal(sessionStorageValues.get(endpoint.sessionStorageKey() + ':manual-disconnect'), '1')

  await session.loadSetupStatus()
  assert.equal(session.manualDisconnect.value, true, 'reloading auth policy keeps the explicit disconnect choice')
  assert.equal(await session.connectLocally(), true, 'the visible reconnect action can explicitly resume the local session')
  assert.equal(session.manualDisconnect.value, false)
  assert.equal(authenticated.value, true)
})

test('same-origin App does not silently recreate a local session after explicit disconnect', async t => {
  const { harness, endpoint } = harnessFor(t)
  const sessionStorageValues = new Map()
  globalThis.location = { origin: 'http://127.0.0.1:5080', protocol: 'http:' }
  window.location = globalThis.location
  globalThis.sessionStorage = {
    getItem: key => sessionStorageValues.get(key) ?? null,
    setItem: (key, value) => sessionStorageValues.set(key, value),
    removeItem: key => sessionStorageValues.delete(key),
  }
  sessionStorageValues.set(endpoint.sessionStorageKey() + ':manual-disconnect', '1')

  const calls = []
  globalThis.fetch = async (url, init) => {
    calls.push({ url, init })
    if (url === '/api/setup/status') return Response.json({ success: true, data: {
      setupRequired: true,
      managementKeyConfigured: false,
      localAuthEnabled: true,
      localAuthAllowedFromThisRequest: true,
    } })
    return Response.json({ success: true, data: {} })
  }
  const app = harness.setup(() => harness.loadSource('Src/App.vue').default.setup({}, { expose() {} }))
  for (const hook of harness.mounted) await hook()

  assert.deepEqual(calls.map(call => call.url), ['/api/setup/status'])
  assert.equal(app.authenticated.value, false)
  assert.equal(app.sessionToken.value, '')
})

test('network calls stay behind the API client and application assets use the UI origin', async () => {
  async function check(directory) {
    for (const entry of await readdir(directory, { withFileTypes: true })) {
      const file = new URL(entry.name + (entry.isDirectory() ? '/' : ''), directory)
      if (entry.isDirectory()) await check(file)
      else if (/\.(ts|js|vue)$/.test(entry.name)) {
        const source = await readFile(file, 'utf8')
        if (entry.name !== 'useApi.ts') assert.doesNotMatch(source, /\bfetch\s*\(/, file.pathname)
        if (entry.name !== 'useEvents.ts') assert.doesNotMatch(source, /new\s+EventSource\s*\(/, file.pathname)
      }
    }
  }
  await check(new URL('../Src/', import.meta.url))
  const app = await readFile(new URL('../Src/App.vue', import.meta.url), 'utf8')
  assert.match(app, /proxy: '\.\/NotifyIcon2\.ico', off: '\.\/NotifyIcon1\.ico'/)
  const screen = await readFile(new URL('../Src/Features/Session/SessionScreen.vue', import.meta.url), 'utf8')
  assert.match(screen, /const brandLogoSrc = '\.\/v2rayN\.png'/)
  assert.match(screen, /:src=\"brandLogoSrc\"/)
  const index = await readFile(new URL('../index.html', import.meta.url), 'utf8')
  assert.doesNotMatch(index, /webui-config/)
})
