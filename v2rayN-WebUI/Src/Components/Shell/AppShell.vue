<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
const { t } = useI18n()
defineProps<{ ready: boolean; authenticated: boolean }>()
const emit = defineEmits<{ dismissContext: [] }>()
const topbar = ref<HTMLElement | null>(null)

// Keep keyboard focus and anchor navigation below the actual, responsive header height.
watch(topbar, (element, _, onCleanup) => {
  if (!element) return
  const updateHeight = () => document.documentElement.style.setProperty('--app-topbar-height', `${element.getBoundingClientRect().height}px`)
  const observer = new ResizeObserver(updateHeight)
  observer.observe(element)
  updateHeight()
  onCleanup(() => {
    observer.disconnect()
    document.documentElement.style.removeProperty('--app-topbar-height')
  })
}, { flush: 'post' })
</script>

<template>
  <div class="app-shell" @click="emit('dismissContext')">
    <a v-if="ready && authenticated" class="skip-link" href="#workspace">{{ t('polish.skipContent') }}</a>
    <slot v-if="!ready" name="setup" />
    <template v-else>
      <div ref="topbar" class="app-topbar">
        <slot name="header" />
        <slot v-if="authenticated" name="status" />
      </div>
      <slot v-if="!authenticated" name="login" />
      <template v-else>
        <main id="workspace" class="workspace" tabindex="-1"><slot /></main>
      </template>
      <slot name="overlays" />
    </template>
    <slot name="feedback" />
  </div>
</template>
