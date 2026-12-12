<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import type { UiProps } from '../../Components/types'
import UiCheckbox from '../../Components/UiCheckbox.vue'
const { t } = useI18n()
const props = defineProps<UiProps>()
const state = props.state
const actions = props.actions
const webTargetType = computed(() => state.updateSettings.webTarget?.name === 'v2rayN.Web' ? 'v2rayN.Web' : 'v2rayN.WebAPI')
</script>

<template>
  <tr class="update-component-row" role="row">
    <th class="update-component-cell" role="rowheader" scope="row" :data-label="t('maintenance.updateComponent')">
      <strong>{{ state.updateSettings.webTarget?.name || t('maintenance.webApp') }}</strong>
      <small>{{ t('polish.targetWeb') }}</small>
      <div v-if="state.updateSettings.webTarget" class="update-version-details">
        <small>{{ t('maintenance.webCurrentVersion', { version: state.updateSettings.webTarget.version }) }}</small>
        <small v-if="state.updateSettings.webTarget.latestVersion">{{ t('maintenance.webLatestVersion', { version: state.updateSettings.webTarget.latestVersion }) }}</small>
        <div class="update-build-details">
          <span class="update-build-label">{{ t('maintenance.buildDetails') }}</span>
          <small>{{ t('maintenance.webBuildIdentity', {
            commit: state.updateSettings.webTarget.commit,
            buildDate: state.updateSettings.webTarget.buildDate,
            rid: state.updateSettings.webTarget.rid,
            deployment: state.updateSettings.webTarget.deployment,
          }) }}</small>
        </div>
        <small v-if="state.updateSettings.webTarget.installReasonKey" class="field-hint">{{ t(state.updateSettings.webTarget.installReasonKey) }}</small>
      </div>
    </th>
    <td class="update-selection-cell" role="cell" :data-label="t('maintenance.updateSelection')">
      <div class="update-selection-list">
        <label class="check-inline"><UiCheckbox v-model="state.updateSettings.webSelected" :disabled="!state.updateSettings.webTarget?.isSupported" />{{ t('maintenance.includeWebUpdate') }}</label>
        <label v-if="state.updateSettings.webTarget" class="check-inline"><UiCheckbox :model-value="state.updateSettings.checkPreReleaseCoreTypes.includes(webTargetType)" @change="actions.setPreReleaseTarget(webTargetType, $event)" />{{ t('maintenance.preRelease') }}</label>
      </div>
    </td>
    <td class="update-status-cell" role="cell" :data-label="t('maintenance.updateStatus')">
      <span v-if="state.updateProgress[webTargetType] && !state.updateProgress[webTargetType].isComplete" class="update-state">{{ t(`maintenance.phase.${state.updateProgress[webTargetType].phase}`) }}</span>
      <span v-else class="muted">—</span>
    </td>
    <td class="update-actions-cell" role="cell" :data-label="t('maintenance.updateActions')">
      <div class="update-row-actions">
        <button class="button" :disabled="!state.updateSettings.webTarget?.canCheck || state.operations.includes('core-update-batch') || state.operations.includes('web-update')" @click="actions.checkWebUpdate">{{ t('maintenance.checkWebUpdate') }}</button>
        <button class="button primary" :disabled="!state.updateSettings.webSelected || !state.updateSettings.webTarget?.canInstall || state.operations.includes('core-update-batch') || state.operations.includes('web-update')" @click="actions.updateWeb">{{ t('maintenance.installWebUpdate') }}</button>
      </div>
    </td>
  </tr>
</template>
