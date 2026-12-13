import { reactive, ref, type Ref } from 'vue'
import type { ApiServices, Dict, ErrorHandler, Notice } from './types'
import type { Translate } from './types'
import { buildApplicationSettingsBody, buildCoreSettingsBody, buildInboundSettingsBody, buildSettingsApplyBody, buildSpeedSettingsBody } from './settingsPayloads.ts'
import { saveSettingsAndReload } from './settingsSaveFlow.ts'
import { shadowsocksPasswordError } from './shadowsocksKey'
import { additionalMixedError, localMixedError, initialAdditionalMixedPort } from './mixedInbound'
import { vmessInboundPortError } from './vmessInbound'

export function useSettings(options: ApiServices & {
  t: Translate
  showNotice: Notice
  showError: ErrorHandler
  loadStatus: () => Promise<void>
  coreTypes: Ref<string[]>
  runtimeStatus: Ref<Dict | null>
  routingForm: Ref<Dict>
  routingOptions: Ref<Dict>
}) {
  const settings = ref<Dict>({})
  const inboundForm = ref<Dict>({})
  const coreForm = ref<Dict>({})
  const appForm = ref<Dict>({})
  const speedForm = ref<Dict>({})
  const saving = ref(false)
  let loadGeneration = 0

  async function loadSettings() {
    const generation = ++loadGeneration
    const loaded = await options.data('/api/settings') || {}
    if (generation !== loadGeneration) return
    settings.value = loaded
    options.routingOptions.value = settings.value.options || {}
    settings.value.coreTypes = (settings.value.coreTypes || []).map((mapping: Dict) => ({
      ...mapping,
      coreType: options.canonicalCode(mapping.coreType, options.coreTypes.value),
    }))
    const inb = settings.value.inbound || {}
    const shadowsocks = inb.shadowsocks || {}
    const vmess = inb.vmess || {}
    inboundForm.value = {
      ...inb,
      allowLocalAccess: Boolean(inb.allowLocalAccess),
      destOverride: inb.destOverride || [],
      mixedMigrationChoice: '',
      localAuthentication: { enabled: false, user: '', ...inb.localAuthentication, password: '', clearPassword: false },
      additionalMixed: { ...inb.additionalMixed, allowLocalAccess: Boolean(inb.additionalMixed?.allowLocalAccess), port: initialAdditionalMixedPort(inb.additionalMixed?.port, inb.localPort), password: '', clearPassword: false },
      shadowsocks: {
        ...shadowsocks,
        allowLANConn: Boolean(shadowsocks.allowLANConn),
        allowLocalAccess: Boolean(shadowsocks.allowLocalAccess),
        port: shadowsocks.port > 0 ? shadowsocks.port : null,
        password: '',
        clearPassword: false,
      },
      vmess: {
        ...vmess,
        enabled: Boolean(vmess.enabled),
        clientIdConfigured: Boolean(vmess.clientIdConfigured),
        allowLANConn: Boolean(vmess.allowLANConn),
        allowLocalAccess: Boolean(vmess.allowLocalAccess),
        port: vmess.port > 0 ? vmess.port : null,
      },
    }
    const core = settings.value.core || {}
    coreForm.value = {
      ...core,
      fragmentLengthsText: (core.fragmentLengths || []).join('\n'),
      fragmentDelaysText: (core.fragmentDelays || []).join('\n'),
    }
    appForm.value = { ...(settings.value.app || {}) }
    speedForm.value = { ...(settings.value.speedTest || {}) }
    options.routingForm.value = {
      domainStrategy: settings.value.domainStrategy || '',
      domainStrategy4Singbox: settings.value.domainStrategy4Singbox || '',
    }
  }

  function toggleDestOverride(protocol: string, checked: boolean) {
    const selected = new Set<string>(inboundForm.value.destOverride || [])
    if (checked) selected.add(protocol)
    else selected.delete(protocol)
    inboundForm.value.destOverride = [...selected]
  }

  async function saveInbound() {
    try {
      validateInbounds()
      const result = await saveSettingsAndReload(options.request, '/api/settings/inbound', {
        method: 'PUT', body: buildInboundSettingsBody(inboundForm.value),
      }, loadSettings, options.loadStatus)
      options.showNotice(options.operationMessage(result))
    } catch (error) { options.showError(error) }
  }

  async function saveCoreSettings() {
    try {
      const result = await saveSettingsAndReload(options.request, '/api/settings/core', {
        method: 'PUT', body: buildCoreSettingsBody(coreForm.value),
      }, loadSettings)
      options.showNotice(options.operationMessage(result))
    } catch (error) { options.showError(error) }
  }

  async function saveAppSettings() {
    try {
      const result = await saveSettingsAndReload(options.request, '/api/settings/application', { method: 'PUT', body: buildApplicationSettingsBody(appForm.value) }, loadSettings)
      options.showNotice(options.operationMessage(result))
    } catch (error) { options.showError(error) }
  }

  async function saveSpeedSettings() {
    try {
      const result = await saveSettingsAndReload(options.request, '/api/settings/speedtest', { method: 'PUT', body: buildSpeedSettingsBody(speedForm.value) }, loadSettings)
      options.showNotice(options.operationMessage(result))
    } catch (error) { options.showError(error) }
  }

  async function saveCoreTypes() {
    try {
      const result = await saveSettingsAndReload(options.request, '/api/settings/core-types', { method: 'PUT', body: { mappings: settings.value.coreTypes || [] } }, loadSettings)
      options.showNotice(options.operationMessage(result))
    } catch (error) { options.showError(error) }
  }

  async function saveAllSettings() {
    if (saving.value) return { completed: [], failed: null }
    saving.value = true
    // A GET started before this save must not restore an older snapshot.
    loadGeneration += 1
    try {
      validateInbounds()
      const body = buildSettingsApplyBody({
        inbound: inboundForm.value,
        core: coreForm.value,
        app: appForm.value,
        speed: speedForm.value,
        coreTypes: settings.value.coreTypes || [],
        routing: options.routingForm.value,
      })
      const result = await saveSettingsAndReload(options.request, '/api/settings/apply', { method: 'PUT', body }, loadSettings, options.loadStatus)
      options.showNotice(options.operationMessage(result, 'settings.allSaved'))
      return { completed: ['settings.allSaved'], failed: null }
    } catch (error) {
      options.showError(error)
      return { completed: [], failed: 'settings.allSaved' }
    } finally {
      saving.value = false
    }
  }

  function inboundSharePath(kind: string) {
    return kind === 'shadowsocks' || kind === 'vmess' ? '/api/settings/inbound/' + kind
      : '/api/settings/inbound/mixed/' + kind
  }

  async function getInboundShareOptions(kind: string) {
    return await options.data(inboundSharePath(kind) + '/share-options')
  }

  async function getPublicIp() {
    return await options.data('/api/settings/inbound/public-ip', { method: 'POST' })
  }

  function selectMixedMigrationChoice(id: string) {
    const choice = settings.value.inbound?.mixedMigrationChoices?.find((item: Dict) => item.id === id)
    inboundForm.value.mixedMigrationChoice = id
    if (choice) {
      inboundForm.value.additionalMixed = { ...choice.inbound, password: '', clearPassword: false }
      inboundForm.value.allowLANConn = false
    }
  }

  function validateInbounds() {
    const error = localMixedError(inboundForm.value) || additionalMixedError(inboundForm.value, settings.value.inbound)
      || shadowsocksPasswordError(inboundForm.value.shadowsocks || {}, settings.value.inbound?.shadowsocks)
      || vmessInboundPortError(inboundForm.value.vmess || {})
    if (error) throw new Error(options.t(error))
  }

  async function generateInboundShare(kind: string, address: string, remarks: string) {
    return await options.data(inboundSharePath(kind) + '/share', {
      method: 'POST', body: { address, remarks },
    })
  }

  const settingsPageState = reactive({ inboundForm, coreForm, appForm, speedForm, settings, saving, coreTypes: options.coreTypes, runtimeStatus: options.runtimeStatus })

  function reset() {
    loadGeneration += 1
    settings.value = {}
    inboundForm.value = {}
    coreForm.value = {}
    appForm.value = {}
    speedForm.value = {}
  }

  return { settings, inboundForm, coreForm, appForm, speedForm, loadSettings, settingsPageState, reset, settingsPageActions: { saveInbound, saveCoreSettings, saveAppSettings, saveSpeedSettings, saveCoreTypes, saveAllSettings, toggleDestOverride, selectMixedMigrationChoice, getInboundShareOptions, getPublicIp, generateInboundShare } }
}
