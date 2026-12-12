<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { createShareQrCode } from '../../Composables/shareQrCode'

const props = defineProps<{ value: string }>()
const { t } = useI18n()
const code = computed(() => {
  try { return { image: createShareQrCode(props.value), failed: false } }
  catch { return { image: null, failed: true } }
})
</script>

<template>
  <div class="share-qr">
    <span>{{ t('shareQr.title') }}</span>
    <div class="share-qr-code">
      <svg v-if="code.image" :viewBox="`0 0 ${code.image.size} ${code.image.size}`" role="img" :aria-label="t('shareQr.title')" shape-rendering="crispEdges">
        <rect width="100%" height="100%" fill="#fff" />
        <path :d="code.image.path" fill="#000" />
      </svg>
      <span v-else :role="code.failed ? 'alert' : 'status'">{{ t(code.failed ? 'shareQr.failed' : 'shareQr.placeholder') }}</span>
    </div>
  </div>
</template>

<style scoped>
.share-qr { display: grid; justify-items: center; gap: var(--space-2); }
.share-qr-code {
  display: grid;
  place-items: center;
  width: 240px;
  height: 240px;
  max-width: 100%;
  border: var(--border-width) solid var(--border-strong);
  border-radius: var(--radius-control);
  overflow: hidden;
}
.share-qr-code svg { display: block; width: 100%; height: 100%; }
.share-qr-code > span { padding: var(--space-3); text-align: center; }
</style>
