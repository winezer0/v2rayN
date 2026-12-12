<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import type { UiState, UiActions } from './types'
import CorePanel from './CorePanel.vue'
import RuntimeStrip from './RuntimeStrip.vue'
import ConnectionStrip from './ConnectionStrip.vue'
import UiIcon from './UiIcon.vue'

const { t } = useI18n()
const props = defineProps<{
  runtimeState: UiState
  runtimeActions: UiActions
  connectionState: UiState
  connectionActions: UiActions
  open: boolean
}>()
const emit = defineEmits<{ close: [] }>()
const query = window.matchMedia('(max-width: 760px)')
const mobile = ref(query.matches)
const summaryExpanded = ref(false)
const nodeName = computed(() => props.runtimeState.currentProfile?.remarks || props.runtimeState.status?.currentProfileName || t('nodes.noneCurrent'))
const runtimeStatus = computed(() => props.runtimeState.status?.runtimeFailure ? 'faulted' : props.runtimeState.status?.runtimeState || (props.runtimeState.status?.coreRunning ? 'running' : 'stopped'))

function updateViewport() {
  const nextMobile = query.matches
  if (mobile.value !== nextMobile) summaryExpanded.value = false
  mobile.value = nextMobile
  if (!mobile.value) emit('close')
}
onMounted(() => query.addEventListener('change', updateViewport))
onUnmounted(() => query.removeEventListener('change', updateViewport))
</script>

<template>
  <section v-if="mobile" class="mobile-core-summary" :class="{ expanded: summaryExpanded }">
    <button type="button" class="mobile-core-identity" :aria-expanded="summaryExpanded" aria-controls="mobile-core-details" @click="summaryExpanded = !summaryExpanded">
      <span :class="['status-led', { on: runtimeState.status?.coreRunning }]" aria-hidden="true"></span>
      <strong role="status" aria-live="polite" :class="{ 'danger-text': runtimeStatus === 'faulted' }">{{ t(`core.runtime.${runtimeStatus}`) }}</strong>
      <span class="mobile-core-node" :title="nodeName" :aria-label="`${t('nodes.current')}: ${nodeName}`">{{ nodeName }}</span>
      <UiIcon class="mobile-core-disclosure" name="chevron-down" :size="14" />
    </button>
    <div id="mobile-core-details" class="mobile-core-details" v-show="summaryExpanded">
    <div class="mobile-core-listeners">
      <span v-for="listener in connectionState.listeners" :key="listener.name" class="listener-item">
        <i :class="['status-led', { on: runtimeState.status?.coreRunning && listener.listening }]" aria-hidden="true"></i><span>{{ t('nodes.listener') }} {{ listener.name === 'shadowsocks' ? 'SS' : listener.name === 'additional-mixed' ? t('nodes.additional') : listener.name === 'lan' ? t('nodes.lan') : t('nodes.local') }} {{ connectionActions.listenerDescription(listener) }}</span>
      </span>
      <span v-if="!connectionState.listeners.length" class="muted">{{ t('nodes.listener') }} {{ t('coreToolbar.noListener') }}</span>
    </div>
    <span v-if="connectionState.runtimeVersion" class="mobile-core-version">{{ connectionState.runtimeVersion }}</span>
    </div>
  </section>
  <component v-if="!mobile || open" :is="mobile ? CorePanel : 'div'" v-bind="mobile ? {} : { class: 'core-status-host' }" @close="emit('close')">
    <RuntimeStrip :state="runtimeState" :actions="runtimeActions" />
    <ConnectionStrip :state="connectionState" :actions="connectionActions" />
  </component>
</template>
