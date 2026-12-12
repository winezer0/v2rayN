import { onUnmounted, ref, watch, type Ref } from 'vue'
import type { RequestApi, ErrorHandler, Notice, Translate } from './types'
import { classifyLoginResponse, connectEstablishedSession } from './sessionFlow.ts'
import { useApi, type ApiClient } from './useApi'
import { sessionStorageKey } from './apiEndpoint'

export function useSession(options: {
  token: Ref<string>
  authenticated: Ref<boolean>
  loading: Ref<boolean>
  request: RequestApi
  publicRequest?: ApiClient['publicRequest']
  storageKey?: () => string
  t: Translate
  showNotice: Notice
  showError: ErrorHandler
  closeEvents: () => void
  openEvents: () => void
  refreshData: () => Promise<void>
  loadConnectedData: () => Promise<void>
  resetSessionData: () => void
  loadProfiles: () => Promise<void>
}) {
  const t = options.t
  const managementKeyDraft = ref('')
  const healthCheckPending = ref(false)
  const healthCheckState = ref<'idle' | 'success' | 'error'>('idle')
  const healthCheckMessage = ref('')
  const setupStatusReady = ref(false)
  const setupStatusError = ref(false)
  const setupRequired = ref(false)
  const managementKeyConfigured = ref(false)
  const environmentKeyConfigured = ref(false)
  const setupAllowedFromRequest = ref(false)
  const localAuthEnabled = ref(false)
  const localAuthAvailable = ref(false)
  const localSessionPending = ref(false)
  const localSessionError = ref('')
  const authenticationMode = ref<'none' | 'local' | 'management-key'>('none')
  const manualDisconnect = ref(false)
  const setupKey = ref('')
  const setupSubmitting = ref(false)
  const setupError = ref('')
  let refreshTimer: ReturnType<typeof setInterval> | undefined
  let sessionGeneration = 0
  const fallbackApi = useApi({ getToken: () => options.token.value, onUnauthorized: () => clearSession(), translateKey: t })
  const publicRequest = options.publicRequest || fallbackApi.publicRequest
  const storageKey = options.storageKey || sessionStorageKey

  function manualDisconnectKey() { return `${storageKey()}:manual-disconnect` }
  function readManualDisconnect() {
    try { return sessionStorage.getItem(manualDisconnectKey()) === '1' } catch { return false }
  }
  function persistManualDisconnect(disconnected: boolean) {
    manualDisconnect.value = disconnected
    try {
      if (disconnected) sessionStorage.setItem(manualDisconnectKey(), '1')
      else sessionStorage.removeItem(manualDisconnectKey())
    } catch { /* In-memory disconnect remains effective until this page closes. */ }
  }
  manualDisconnect.value = readManualDisconnect()

  async function loadSetupStatus() {
    const generation = sessionGeneration
    try {
      const { response, payload } = await publicRequest('/api/setup/status')
      if (!response.ok) throw new Error(`${response.status}`)
      if (generation !== sessionGeneration) return
      setupStatusError.value = false
      const setupStatus = payload?.data ?? payload
      setupRequired.value = Boolean(setupStatus?.setupRequired)
      managementKeyConfigured.value = Boolean(setupStatus?.managementKeyConfigured ?? !setupStatus?.setupRequired)
      environmentKeyConfigured.value = Boolean(setupStatus?.environmentKeyConfigured)
      setupAllowedFromRequest.value = Boolean(setupStatus?.setupAllowedFromThisRequest)
      localAuthEnabled.value = Boolean(setupStatus?.localAuthEnabled)
      localAuthAvailable.value = Boolean(setupStatus?.localAuthAllowedFromThisRequest)
    } catch (error) {
      if (generation === sessionGeneration) {
        setupStatusError.value = true
        options.showError(error)
      }
    } finally {
      if (generation === sessionGeneration) setupStatusReady.value = true
    }
  }

  async function refreshBase(): Promise<boolean> {
    if (!options.token.value || options.loading.value) return false
    options.loading.value = true
    const generation = sessionGeneration
    try {
      await options.refreshData()
      if (generation !== sessionGeneration) return false
      options.authenticated.value = true
      return true
    } catch (error) {
      if (generation !== sessionGeneration) return false
      if (options.authenticated.value) options.showError(error)
      else throw error
      return false
    } finally {
      if (generation === sessionGeneration) options.loading.value = false
    }
  }

  async function login() {
    const generation = sessionGeneration
    const managementKey = managementKeyDraft.value
    if (!managementKey) {
      options.showNotice(t('auth.tokenRequired'), 'error')
      return
    }

    try {
      await loadSetupStatus()
      if (generation !== sessionGeneration || setupRequired.value) return
      const { response, payload } = await publicRequest('/api/auth/login', {
        method: 'POST',
        body: { key: managementKey },
      })
      if (generation !== sessionGeneration) return
      switch (classifyLoginResponse(response.status, payload)) {
        case 'rate-limited':
          options.showNotice(t('auth.rateLimited'), 'error')
          return
        case 'invalid-key':
          options.showNotice(t('auth.loginFailed'), 'error')
          return
        case 'unavailable':
          options.showNotice(t('auth.loginUnavailable'), 'error')
          return
      }

      managementKeyDraft.value = ''
      persistManualDisconnect(false)
      await connectWithSession(payload.data.token, 'management-key')
    } catch (error) {
      if (generation === sessionGeneration) options.showError(error)
    }
  }

  async function testHealth() {
    if (healthCheckPending.value) return false
    healthCheckPending.value = true
    healthCheckState.value = 'idle'
    healthCheckMessage.value = ''
    try {
      const { response, payload } = await publicRequest('/api/health', {
        signal: AbortSignal.timeout(8000),
      })
      if (!response.ok || payload?.status !== 'ok') {
        healthCheckState.value = 'error'
        healthCheckMessage.value = t('auth.healthCheckFailed')
        return false
      }
      healthCheckState.value = 'success'
      healthCheckMessage.value = t('auth.healthCheckPassed')
      return true
    } catch (error) {
      healthCheckState.value = 'error'
      healthCheckMessage.value = error instanceof Error ? error.message : t('auth.healthCheckFailed')
      return false
    } finally {
      healthCheckPending.value = false
    }
  }

  async function connectWithSession(sessionToken: string, mode: 'local' | 'management-key' = 'management-key') {
    const generation = sessionGeneration
    const key = storageKey()
    authenticationMode.value = mode
    localSessionError.value = ''
    persistManualDisconnect(false)
    await connectEstablishedSession({
      sessionToken,
      setToken: (token) => { options.token.value = token },
      setAuthenticated: (value) => { options.authenticated.value = value },
      isAuthenticated: () => generation === sessionGeneration && options.authenticated.value,
      persistToken: (token) => localStorage.setItem(key, token),
      refreshBase,
      openEvents: options.openEvents,
      loadConnectedData: options.loadConnectedData,
      onDataLoadFailure: () => options.showNotice(t('auth.sessionDataLoadFailed'), 'error'),
      onConnected: () => options.showNotice(t('auth.connected')),
      onSessionExpired: () => { if (generation === sessionGeneration) options.showNotice(t('auth.sessionExpired'), 'error') },
    })
  }

  async function connectLocally() {
    const generation = sessionGeneration
    if (!localAuthAvailable.value || localSessionPending.value) return false
    localSessionPending.value = true
    localSessionError.value = ''
    persistManualDisconnect(false)
    try {
      const { response, payload } = await publicRequest('/api/auth/local-session', {
        method: 'POST',
        body: {},
      })
      if (generation !== sessionGeneration) return false
      const data = payload?.data ?? payload
      if (!response.ok || payload?.success !== true || typeof data?.token !== 'string') {
        localSessionError.value = response.status === 429
          ? t('auth.rateLimited')
          : t('auth.localConnectFailed')
        return false
      }
      await connectWithSession(data.token, 'local')
      return true
    } catch (error) {
      if (generation === sessionGeneration) {
        localSessionError.value = t('auth.localConnectFailed')
        options.showError(error)
      }
      return false
    } finally {
      if (generation === sessionGeneration) localSessionPending.value = false
    }
  }

  async function configureManagementKey() {
    const generation = sessionGeneration
    setupError.value = ''
    if (!setupAllowedFromRequest.value) {
      setupError.value = t('setup.localOnly')
      return
    }
    if (setupKey.value.length < 12) {
      setupError.value = t('setup.keyTooShort')
      return
    }
    if (setupKey.value.length > 4096) {
      setupError.value = t('setup.keyTooLong')
      return
    }
    setupSubmitting.value = true
    try {
      const { response, payload } = await publicRequest('/api/setup', {
        method: 'POST',
        // The API retains its confirmation contract; the UI asks for the key once.
        body: { key: setupKey.value, confirmKey: setupKey.value },
      })
      if (generation !== sessionGeneration) return
      if (!response.ok) {
        setupError.value = payload.error === 'key_too_short'
          ? t('setup.keyTooShort')
          : payload.error === 'key_too_long'
            ? t('setup.keyTooLong')
          : payload.error === 'keys_do_not_match'
            ? t('setup.keysDoNotMatch')
          : payload.error === 'already_configured'
            ? t('setup.alreadyConfigured')
            : t('setup.setupFailed')
        return
      }

      setupRequired.value = false
      managementKeyConfigured.value = true
      const sessionToken = payload.token
      setupKey.value = ''
      if (!sessionToken) {
        setupError.value = t('setup.setupFailed')
        return
      }
      await connectWithSession(sessionToken, 'management-key')
    } catch (error) {
      if (generation === sessionGeneration) options.showError(error)
    } finally {
      if (generation === sessionGeneration) setupSubmitting.value = false
    }
  }

  function clearSession() {
    sessionGeneration += 1
    fallbackApi.cancelPendingRequests()
    options.closeEvents()
    options.token.value = ''
    authenticationMode.value = 'none'
    try {
      localStorage.removeItem(storageKey())
    } catch {
      // Browser storage policy must not prevent clearing in-memory credentials.
    }
    managementKeyDraft.value = ''
    setupKey.value = ''
    options.authenticated.value = false
    options.loading.value = false
    setupSubmitting.value = false
    setupError.value = ''
    localSessionError.value = ''
    localSessionPending.value = false
    options.resetSessionData()
  }

  async function disconnect() {
    const generation = sessionGeneration
    if (localAuthAvailable.value) persistManualDisconnect(true)
    try {
      await options.request('/api/auth/logout', { method: 'POST' })
    } catch {
      // Clear the local session even when the backend is already unavailable.
    }
    if (generation === sessionGeneration) clearSession()
  }

  watch(options.authenticated, (connected) => {
    clearInterval(refreshTimer)
    if (connected) {
      refreshTimer = setInterval(() => {
        void options.loadProfiles().catch(options.showError)
      }, 8000)
    } else {
      options.closeEvents()
    }
  })

  onUnmounted(() => clearInterval(refreshTimer))

  return {
    token: options.token, authenticated: options.authenticated, loading: options.loading,
    managementKeyDraft, healthCheckPending, healthCheckState, healthCheckMessage,
    setupStatusReady, setupStatusError, setupRequired, managementKeyConfigured, environmentKeyConfigured,
    setupAllowedFromRequest, localAuthEnabled, localAuthAvailable, localSessionPending, localSessionError,
    authenticationMode, manualDisconnect, setupKey, setupSubmitting, setupError,
    loadSetupStatus, refreshBase, login, testHealth, connectWithSession, connectLocally, configureManagementKey,
    clearSession, disconnect,
  }
}
