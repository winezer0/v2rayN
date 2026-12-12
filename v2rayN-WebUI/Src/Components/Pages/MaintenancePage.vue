<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import type { UiProps } from '../types'
import UiIcon from '../UiIcon.vue'
import UiCheckbox from '../UiCheckbox.vue'
import ActionDropdown from '../ActionDropdown.vue'
import SaveBar from '../SaveBar.vue'
import WebUpdateSection from '../../Features/Maintenance/WebUpdateSection.vue'
import PageFeedback from '../UI/PageFeedback.vue'
import { usePageRequests } from '../../UI/useUiRequests'

const { t } = useI18n()
const props = defineProps<UiProps>()
const state = props.state
const actions = props.actions
const activeTab = ref('updates')
const { run } = usePageRequests('maintenance')
const refreshMaintenance = () => run(() => actions.loadMaintenance())
</script>

<template>
  <section class="page maintenance-page">
    <div class="page-header page-toolbar"><div class="page-title"><h1>{{ t('maintenance.title') }}</h1></div><button class="button" @click="refreshMaintenance">{{ t('common.refresh') }}</button></div>
    <PageFeedback scope="maintenance" />
    <nav class="section-tabs" :aria-label="t('maintenance.title')"><button :aria-pressed="activeTab === 'updates'" :class="{ selected: activeTab === 'updates' }" @click="activeTab = 'updates'">{{ t('maintenance.updates') }}</button><button :aria-pressed="activeTab === 'backup'" :class="{ selected: activeTab === 'backup' }" @click="activeTab = 'backup'">{{ t('maintenance.backupRestore') }}</button></nav>

    <section v-if="activeTab === 'updates'" class="settings-section">
      <div class="update-table-panel">
        <table class="update-components-table" role="table">
          <thead role="rowgroup">
            <tr role="row">
              <th role="columnheader" scope="col">{{ t('maintenance.updateComponent') }}</th>
              <th role="columnheader" scope="col">{{ t('maintenance.updateSelection') }}</th>
              <th role="columnheader" scope="col">{{ t('maintenance.updateStatus') }}</th>
              <th role="columnheader" scope="col">{{ t('maintenance.updateActions') }}</th>
            </tr>
          </thead>
          <tbody role="rowgroup">
            <WebUpdateSection :state="state" :actions="actions" />

            <tr v-for="target in state.updateSettings.targets" :key="target.coreType" class="update-component-row" role="row">
              <th class="update-component-cell" role="rowheader" scope="row" :data-label="t('maintenance.updateComponent')">
                <strong>{{ t(target.nameKey) }}</strong>
                <small>{{ t('polish.targetCore') }}</small>
                <small v-if="target.unsupportedReasonKey" class="field-hint">{{ t(target.unsupportedReasonKey) }}</small>
              </th>
              <td class="update-selection-cell" role="cell" :data-label="t('maintenance.updateSelection')">
                <div class="update-selection-list">
                  <label class="check-inline"><UiCheckbox v-model="target.selected" :disabled="!target.isSupported" />{{ t('maintenance.includeCoreUpdate') }}</label>
                  <label v-if="target.supportsPreRelease" class="check-inline"><UiCheckbox :model-value="state.updateSettings.checkPreReleaseCoreTypes.includes(target.coreType)" @change="actions.setPreReleaseTarget(target.coreType, $event)" />{{ t('maintenance.preRelease') }}</label>
                </div>
              </td>
              <td class="update-status-cell" role="cell" :data-label="t('maintenance.updateStatus')">
                <span v-if="state.updateProgress[target.coreType] && !state.updateProgress[target.coreType].isComplete" class="update-state">{{ t(`maintenance.phase.${state.updateProgress[target.coreType].phase}`) }}</span>
                <span v-else class="muted">—</span>
              </td>
              <td class="update-actions-cell" role="cell" :data-label="t('maintenance.updateActions')">
                <div class="update-row-actions">
                  <button class="button" :disabled="!target.isSupported || !target.selected || state.operations.includes('core-update-batch') || state.operations.includes(`core-update-${String(target.coreType).toLowerCase()}`)" @click="actions.checkCoreUpdate(target.coreType)">{{ t('maintenance.checkOnly') }}</button>
                  <button class="button primary" :disabled="!target.canInstall || !target.selected || state.operations.includes('core-update-batch') || state.operations.includes(`core-update-${String(target.coreType).toLowerCase()}`)" @click="actions.updateCore(target.coreType)">{{ t('maintenance.checkAndUpdate') }}</button>
                </div>
              </td>
            </tr>

            <tr class="update-component-row" role="row">
              <th class="update-component-cell" role="rowheader" scope="row" :data-label="t('maintenance.updateComponent')">
                <strong>{{ t('maintenance.geoFiles') }}</strong>
                <small>{{ t('polish.targetGeo') }}</small>
                <small>{{ t('maintenance.geoUpdateHint') }}</small>
              </th>
              <td class="update-selection-cell" role="cell" :data-label="t('maintenance.updateSelection')">
                <div class="update-selection-list"><label class="check-inline"><UiCheckbox v-model="state.updateSettings.geoFilesSelected" />{{ t('maintenance.includeGeoFiles') }}</label></div>
              </td>
              <td class="update-status-cell" role="cell" :data-label="t('maintenance.updateStatus')">
                <span v-if="state.updateProgress.GeoFiles && !state.updateProgress.GeoFiles.isComplete" class="update-state">{{ t(`maintenance.phase.${state.updateProgress.GeoFiles.phase}`) }}</span>
                <span v-else class="muted">—</span>
              </td>
              <td class="update-actions-cell" role="cell" :data-label="t('maintenance.updateActions')">
                <button class="button" :disabled="state.geoUpdateSubmitting || !state.updateSettings.geoFilesSelected || state.operations.includes('core-update-batch') || state.operations.includes('geo-update')" :aria-busy="state.geoUpdateSubmitting || state.operations.includes('geo-update')" @click="actions.updateGeo">{{ t('maintenance.updateGeo') }}</button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
      <div class="form-section settings-subsection"><div class="section-heading"><div><h2>{{ t('maintenance.statistics') }}</h2><small>{{ t('maintenance.statistics') }} · {{ state.status?.statisticsEnabled ? t('common.enabled') : t('status.statisticsOff') }}</small></div><ActionDropdown class="mobile-statistics-menu" :label="t('common.more')" icon-only><button class="action-menu-item danger" role="menuitem" @click="actions.clearStatistics">{{ t('maintenance.clearStatistics') }}</button></ActionDropdown></div><button class="button danger desktop-statistics-action" @click="actions.clearStatistics">{{ t('maintenance.clearStatistics') }}</button></div>
      <div class="form-section settings-subsection"><div class="section-heading"><h2>{{ t('maintenance.operationList') }}</h2><button class="tool-button" :aria-label="t('common.refresh')" :title="t('common.refresh')" @click="actions.loadOperations"><UiIcon name="refresh" /></button></div><div v-if="state.operations.length" class="operation-list"><span v-for="operation in state.operations" :key="operation" class="operation-pill"><i class="status-led on"></i>{{ operation }}</span></div><p v-else class="muted">{{ t('maintenance.noOperations') }}</p></div>

      <div class="panel update-preferences">
        <div class="section-heading"><h2>{{ t('maintenance.updateSettings') }}</h2></div>
        <div class="settings-checks">
          <label class="check-inline"><UiCheckbox v-model="state.updateSettings.useProxy" />{{ t('maintenance.useProxy') }}</label>
          <div class="update-global-actions">
            <button class="button primary" :disabled="state.operations.includes('core-update-batch')" @click="actions.runSelectedUpdateBatch(true)">{{ t('maintenance.batchUpdate') }}</button>
            <ActionDropdown :label="t('common.more')">
              <button class="action-menu-item" role="menuitem" @click="actions.saveUpdateSettings">{{ t('maintenance.saveUpdateSettings') }}</button>
              <button class="action-menu-item" role="menuitem" :disabled="state.operations.includes('core-update-batch')" @click="actions.runSelectedUpdateBatch(false)">{{ t('maintenance.batchCheck') }}</button>
            </ActionDropdown>
          </div>
        </div>
      </div>
    </section>

    <section v-else class="settings-section backup-section">
      <div class="form-section settings-subsection backup-card"><h2>{{ t('maintenance.localBackup') }}</h2><div class="button-row backup-actions local-backup-actions"><button class="button primary" @click="actions.downloadBackup">{{ t('maintenance.downloadBackup') }}</button><label class="button danger file-button">{{ t('maintenance.restoreUpload') }}<input type="file" accept=".zip,application/zip" aria-describedby="maintenance-local-restore-warning" @change="actions.uploadRestore" /></label></div><p id="maintenance-local-restore-warning" class="field-hint danger-note">{{ t('maintenance.restoreWarning') }}</p></div>
      <div class="settings-subsection backup-card"><div class="section-heading"><h2>{{ t('maintenance.webdav') }}</h2><span v-if="state.webdavForm.hasPassword" class="muted">{{ t('maintenance.passwordStored') }}</span></div><div class="form-grid two-col backup-form"><label>{{ t('maintenance.webdavUrl') }}<input v-model="state.webdavForm.url" /></label><label>{{ t('maintenance.webdavDir') }}<input v-model="state.webdavForm.dirName" /></label><label>{{ t('maintenance.webdavUser') }}<input v-model="state.webdavForm.userName" /></label><label>{{ t('maintenance.webdavPassword') }}<input v-model="state.webdavForm.password" type="password" /></label></div><div class="button-row backup-actions webdav-actions"><span class="desktop-webdav-actions"><button class="button primary" @click="actions.saveWebdav">{{ t('maintenance.webdavSettings') }}</button><button class="button" @click="actions.webdavAction('check')">{{ t('maintenance.checkWebdav') }}</button><button class="button" @click="actions.webdavAction('backup')">{{ t('maintenance.backupWebdav') }}</button><button class="button danger" @click="actions.webdavAction('restore')">{{ t('maintenance.restoreWebdav') }}</button></span><div class="mobile-webdav-actions"><SaveBar :label="t('maintenance.webdavSettings')" @save="actions.saveWebdav"><ActionDropdown :label="t('common.more')"><button class="action-menu-item" role="menuitem" @click="actions.webdavAction('check')">{{ t('maintenance.checkWebdav') }}</button><button class="action-menu-item" role="menuitem" @click="actions.webdavAction('backup')">{{ t('maintenance.backupWebdav') }}</button><button class="action-menu-item danger" role="menuitem" @click="actions.webdavAction('restore')">{{ t('maintenance.restoreWebdav') }}</button></ActionDropdown></SaveBar></div></div><p class="field-hint danger-note">{{ t('maintenance.webdavRestoreWarning') }}</p></div>
    </section>
  </section>
</template>
