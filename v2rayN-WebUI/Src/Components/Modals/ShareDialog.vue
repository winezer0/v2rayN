<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useModalFocus } from '../../Composables/useModalFocus'
import UiIcon from '../UiIcon.vue'
import ShareQrCode from '../UI/ShareQrCode.vue'

const props = defineProps<{
  title: string
  url: string
  outputLabel: string
  generateLabel: string
  busy: boolean
  canGenerate: boolean
  errorMessage?: string
}>()
const emit = defineEmits<{ close: []; generate: [] }>()
const { t } = useI18n()
const dialog = ref<HTMLElement | null>(null)
const { onModalKeydown } = useModalFocus(dialog)
const copyStatus = ref('')
watch(() => props.url, () => { copyStatus.value = '' })

async function copy() {
  if (!props.url || props.busy) return
  try {
    await navigator.clipboard.writeText(props.url)
    copyStatus.value = t('common.copySuccess')
  } catch { copyStatus.value = t('common.clipboardUnavailable') }
}
</script>

<template>
  <Teleport to="body">
    <div class="modal-shade" @click.self="emit('close')">
      <section ref="dialog" class="modal-panel modal-form" role="dialog" aria-modal="true" :aria-label="title" tabindex="-1" @keydown="onModalKeydown" @keydown.esc.stop.prevent="emit('close')">
        <header class="modal-head">
          <h2>{{ title }}</h2>
          <button class="tool-button" type="button" :aria-label="t('common.close')" @click="emit('close')"><UiIcon name="close" /></button>
        </header>
        <form class="modal-content" @submit.prevent="!busy && canGenerate && emit('generate')">
          <p v-if="errorMessage" role="alert">{{ errorMessage }}</p>
          <slot />
          <div class="form-grid">
            <button class="button primary" type="submit" :disabled="busy || !canGenerate" :aria-busy="busy">{{ generateLabel }}</button>
            <label>{{ outputLabel }}<textarea :value="url" readonly rows="3" spellcheck="false" autocomplete="off" /></label>
            <ShareQrCode :value="url" />
          </div>
        </form>
        <footer class="modal-actions">
          <span class="share-copy-status" role="status">{{ copyStatus }}</span>
          <button class="button" type="button" :disabled="!url || busy" @click="copy">{{ t('common.copy') }}</button>
          <button class="button" type="button" @click="emit('close')">{{ t('common.close') }}</button>
        </footer>
      </section>
    </div>
  </Teleport>
</template>

<style scoped>
.share-copy-status { flex: 1; min-width: 0; }
</style>
