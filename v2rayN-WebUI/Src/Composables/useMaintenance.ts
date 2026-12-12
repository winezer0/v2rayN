import { reactive, ref, type Ref } from 'vue'
import type { ApiServices, Dict, ErrorHandler, Notice, Translate } from './types'

// Consume the API-advertised identity so historical Backends remain usable.
function webUpdateTargetName(target?: Dict) {
  return target?.name === 'v2rayN.Web' ? 'v2rayN.Web' : 'v2rayN.WebAPI'
}

export function useMaintenance(options: ApiServices & {
  t: Translate
  translateKey: (key?: string | null) => string
  showNotice: Notice
  showError: ErrorHandler
  confirm: (message: string) => Promise<boolean>
  token: Ref<string>
  status: Ref<Dict | null>
  operations: Ref<string[]>
  loadOperations: () => Promise<void>
  loadProfiles: () => Promise<void>
}) {
  const t = options.t
  const webdavForm = ref<Dict>({ url: '', userName: '', password: '', dirName: '' })
  const updateSettings = ref<Dict>({ targets: [], geoFilesSelected: true, checkPreReleaseCoreTypes: [], preRelease: false, useProxy: true })
  const updateProgress = ref<Record<string, Dict>>({})
  const geoUpdateSubmitting = ref(false)
  const webUpdateTargetType = () => webUpdateTargetName(updateSettings.value.webTarget)

  async function loadMaintenance() {
    const [webdav, updates, progress, webTarget] = await Promise.all([
      options.data('/api/settings/webdav'),
      options.data('/api/core-updates'),
      options.data('/api/core-updates/progress'),
      options.data('/api/web-updates'),
      options.loadOperations(),
    ])
    webdavForm.value = { ...webdav, password: '' }
    const targets = updates.targets || []
    const supportedPreReleaseTargets = new Set([
      ...targets.filter((target: Dict) => target.supportsPreRelease).map((target: Dict) => target.coreType),
      webUpdateTargetName(webTarget),
    ])
    const checkPreReleaseCoreTypes = [...new Set(
      (Array.isArray(updates.checkPreReleaseCoreTypes) ? updates.checkPreReleaseCoreTypes : [])
        .filter((coreType: string) => supportedPreReleaseTargets.has(coreType)),
    )]
    updateSettings.value = {
      ...updates,
      targets: targets.map((target: Dict) => ({ ...target })),
      checkPreReleaseCoreTypes,
      // The Backend's per-target list is authoritative; preRelease is only kept as a legacy alias.
      preRelease: checkPreReleaseCoreTypes.includes(webUpdateTargetName(webTarget)),
      webTarget,
      webSelected: Boolean(webTarget?.selected),
    }
    updateProgress.value = Object.fromEntries((progress || []).map((item: Dict) => [item.coreType, item]))
  }

  function recordCoreUpdateProgress(progress: Dict) {
    if (typeof progress.coreType !== 'string') return
    const previous = updateProgress.value[progress.coreType]
    updateProgress.value = { ...updateProgress.value, [progress.coreType]: progress }
    if (!progress.isComplete || previous?.isComplete) return

    const messageKey = typeof progress.messageKey === 'string' ? progress.messageKey : ''
    if (messageKey) {
      const coreNames: Record<string, string> = {
        Xray: 'xray',
        mihomo: 'mihomo',
        sing_box: 'singBox',
        v2rayN: 'v2rayN',
      }
      const target = coreNames[progress.coreType]
        ? t(`maintenance.coreNames.${coreNames[progress.coreType]}`)
        : progress.coreType
      const version = typeof progress.version === 'string' ? progress.version : ''
      const isAvailable = messageKey === 'maintenance.updateAvailableGeneric'
      const message = messageKey === 'maintenance.updateAvailableGeneric' || messageKey === 'maintenance.upToDateGeneric'
        ? version
          ? t(isAvailable ? 'maintenance.updateTargetAvailable' : 'maintenance.updateTargetCurrent', { target, version })
          : t(isAvailable ? 'maintenance.updateTargetAvailableNoVersion' : 'maintenance.updateTargetCurrentNoVersion', { target })
        : options.translateKey(messageKey)
      const isInformational = isAvailable || messageKey === 'maintenance.geoBatchApplyHint'
      options.showNotice(message, isInformational ? 'info' : 'success')
      return
    }

    if (!progress.batch && progress.coreType !== 'GeoFiles') {
      options.showNotice(
        t(progress.success ? 'maintenance.updateCompleted' : 'maintenance.updateFailed'),
        progress.success ? 'success' : 'error',
      )
      if (!progress.success && progress.rollbackSucceeded !== null && progress.rollbackSucceeded !== undefined) {
        options.showNotice(t(progress.rollbackSucceeded ? 'maintenance.webRollbackSucceeded' : 'maintenance.webRollbackFailed'), 'warning')
      }
    }
  }

  function notifyCoreUpdateBatchComplete(result: Dict) {
    options.showNotice(
      t(result.success ? 'maintenance.batchCompleted' : 'maintenance.batchFailed'),
      result.success ? 'success' : 'error',
    )
  }

  function notifyGeoUpdateComplete(result: Dict) {
    if (result.data?.batch === true) return
    const key = typeof result.messageKey === 'string' ? result.messageKey : result.success ? 'common.completed' : 'maintenance.updateFailed'
    options.showNotice(options.translateKey(key), result.success ? 'success' : 'error')
  }

  async function loadCoreUpdateProgress() {
    const progress = await options.data('/api/core-updates/progress')
    updateProgress.value = Object.fromEntries((progress || []).map((item: Dict) => [item.coreType, item]))
  }

  async function persistUpdateSettings(showSavedNotice: boolean): Promise<boolean> {
    try {
      const selectedCoreTypes = (updateSettings.value.targets || [])
        .filter((target: Dict) => target.selected)
        .map((target: Dict) => target.coreType)
      if (updateSettings.value.geoFilesSelected) selectedCoreTypes.push('GeoFiles')
      if (updateSettings.value.webSelected) selectedCoreTypes.push(webUpdateTargetType())
      const supportedPreReleaseTargets = new Set([
        ...(updateSettings.value.targets || [])
          .filter((target: Dict) => target.supportsPreRelease)
          .map((target: Dict) => target.coreType),
        webUpdateTargetType(),
      ])
      const checkPreReleaseCoreTypes = [...new Set(
        (updateSettings.value.checkPreReleaseCoreTypes || [])
          .filter((coreType: string) => supportedPreReleaseTargets.has(coreType)),
      )]
      const result = await options.request('/api/core-updates/settings', {
        method: 'PUT',
        body: {
          selectedCoreTypes,
          checkPreReleaseCoreTypes,
          preRelease: checkPreReleaseCoreTypes.includes(webUpdateTargetType()),
          useProxy: Boolean(updateSettings.value.useProxy),
        },
      })
      if (showSavedNotice) options.showNotice(options.operationMessage(result))
      return true
    } catch (error) {
      options.showError(error)
      return false
    }
  }

  function setPreReleaseTarget(coreType: string, enabled: boolean) {
    const isSupported = coreType === webUpdateTargetType()
      || (updateSettings.value.targets || []).some((target: Dict) => target.coreType === coreType && target.supportsPreRelease)
    if (!isSupported) return

    const current: string[] = updateSettings.value.checkPreReleaseCoreTypes || []
    updateSettings.value.checkPreReleaseCoreTypes = enabled
      ? current.includes(coreType) ? current : [...current, coreType]
      : current.filter((target: string) => target !== coreType)
    updateSettings.value.preRelease = updateSettings.value.checkPreReleaseCoreTypes.includes(webUpdateTargetType())
  }

  async function saveUpdateSettings() {
    await persistUpdateSettings(true)
  }

  async function checkCoreUpdate(coreType: string) {
    try {
      if (!await persistUpdateSettings(false)) return
      const result = await options.request(`/api/core-updates/${encodeURIComponent(coreType)}/check`)
      const check = result.data || {}
      options.showNotice(check.updateAvailable
        ? t('maintenance.updateAvailable', { version: check.version })
        : check.isUpToDate ? t('maintenance.upToDateGeneric') : options.translateKey(result.messageKey || 'maintenance.updateCheckFailed'),
      check.updateAvailable ? 'info' : check.isUpToDate ? 'success' : 'error')
    } catch (error) { options.showError(error) }
  }

  async function updateCore(coreType: string) {
    try {
      if (!await persistUpdateSettings(false)) return
      const result = await options.request(`/api/core-updates/${encodeURIComponent(coreType)}/update`, { method: 'POST' })
      options.showNotice(options.operationMessage(result, 'maintenance.updateStarted'))
      await options.loadOperations()
    } catch (error) { options.showError(error) }
  }

  async function checkWebUpdate() {
    try {
      if (!await persistUpdateSettings(false)) return
      const result = await options.request('/api/web-updates/check')
      const check = result.data || {}
      const isUpToDate = !check.updateAvailable && result.messageKey === 'maintenance.upToDateGeneric'
      const message = check.updateAvailable
        ? t('maintenance.updateAvailable', { version: check.latestVersion })
        : isUpToDate
          ? t('maintenance.webBuildsUpToDate')
          : options.translateKey(result.messageKey || 'maintenance.updateCheckFailed')
      options.showNotice(message, check.updateAvailable ? 'info' : isUpToDate ? 'success' : 'error')
      await loadMaintenance()
    } catch (error) { options.showError(error) }
  }

  async function updateWeb() {
    try {
      if (!await persistUpdateSettings(false)) return
      const result = await options.request('/api/web-updates/update', { method: 'POST' })
      options.showNotice(options.operationMessage(result, 'maintenance.updateStarted'))
      await options.loadOperations()
    } catch (error) { options.showError(error) }
  }

  async function runSelectedUpdateBatch(apply: boolean) {
    try {
      if (!await persistUpdateSettings(false)) return
      const result = await options.request('/api/core-updates/batch', {
        method: 'POST',
        body: { apply },
      })
      options.showNotice(options.operationMessage(result, apply ? 'maintenance.batchStarted' : 'maintenance.batchCheckStarted'))
      await options.loadOperations()
    } catch (error) { options.showError(error) }
  }

  async function updateGeo() {
    if (geoUpdateSubmitting.value) return
    geoUpdateSubmitting.value = true
    try {
      if (!await persistUpdateSettings(false)) return
      const result = await options.request('/api/core/geo/update', { method: 'POST' })
      options.showNotice(options.operationMessage(result, 'updates.geoStarted'))
      await options.loadOperations()
    } catch (error) { options.showError(error) }
    finally { geoUpdateSubmitting.value = false }
  }

  async function saveWebdav() {
    try {
      const result = await options.request('/api/settings/webdav', { method: 'PUT', body: {
        url: webdavForm.value.url, userName: webdavForm.value.userName,
        password: webdavForm.value.password || null, dirName: webdavForm.value.dirName,
      } })
      webdavForm.value.password = ''
      options.showNotice(options.operationMessage(result))
    } catch (error) { options.showError(error) }
  }

  async function webdavAction(action: 'check' | 'backup' | 'restore') {
    try {
      if (action === 'restore' && !await options.confirm(t('maintenance.restoreConfirm'))) return
      const result = await options.request(`/api/backup/webdav${action === 'check' ? '/check' : action === 'restore' ? '/restore' : ''}`, { method: 'POST' })
      options.showNotice(options.operationMessage(result))
    } catch (error) { options.showError(error) }
  }

  async function downloadBackup() {
    try {
      const { blob, filename } = await options.download('/api/backup/download')
      const url = URL.createObjectURL(blob)
      const link = document.createElement('a')
      link.href = url
      link.download = filename
      link.click()
      URL.revokeObjectURL(url)
    } catch (error) { options.showError(error) }
  }

  async function uploadRestore(event: Event) {
    const input = event.target as HTMLInputElement
    const file = input.files?.[0]
    if (!file) return
    try {
      if (!await options.confirm(t('maintenance.restoreConfirm'))) return
      const formData = new FormData()
      formData.set('file', file)
      const result = await options.request('/api/backup/restore', { method: 'POST', body: formData })
      options.showNotice(options.operationMessage(result))
    } catch (error) { options.showError(error) } finally { input.value = '' }
  }

  async function clearStatistics() {
    if (!await options.confirm(t('maintenance.clearConfirm'))) return
    try {
      const result = await options.request('/api/statistics', { method: 'DELETE' })
      options.showNotice(options.operationMessage(result))
      await options.loadProfiles()
    } catch (error) { options.showError(error) }
  }

  const maintenancePageState = reactive({
    updateSettings, updateProgress, geoUpdateSubmitting,
    operations: options.operations, status: options.status, webdavForm,
  })

  function reset() {
    webdavForm.value = { url: '', userName: '', password: '', dirName: '' }
    updateSettings.value = { targets: [], geoFilesSelected: true, checkPreReleaseCoreTypes: [], preRelease: false, useProxy: true }
    updateProgress.value = {}
    geoUpdateSubmitting.value = false
  }

  return {
    webdavForm, updateSettings, updateProgress, loadMaintenance, loadCoreUpdateProgress,
    recordCoreUpdateProgress, notifyCoreUpdateBatchComplete, notifyGeoUpdateComplete, maintenancePageState, reset,
    maintenancePageActions: {
      checkCoreUpdate, updateCore, checkWebUpdate, updateWeb, runSelectedUpdateBatch, saveUpdateSettings, setPreReleaseTarget, updateGeo, clearStatistics, saveWebdav,
      webdavAction, downloadBackup, uploadRestore, loadMaintenance, loadOperations: options.loadOperations,
    },
  }
}
