<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'

const props = defineProps<{
  id: string
  label: string
  text: string
}>()

const root = ref<HTMLElement | null>(null)
const trigger = ref<HTMLButtonElement | null>(null)
const tooltip = ref<HTMLElement | null>(null)
const hovered = ref(false)
const focused = ref(false)
const touchOpen = ref(false)
const position = ref({ top: -10000, left: 12 })
const visible = computed(() => hovered.value || focused.value || touchOpen.value)
let lastPointerType = ''
let hoverCloseTimer: ReturnType<typeof setTimeout> | undefined

function updatePosition() {
  const anchor = trigger.value?.getBoundingClientRect()
  const bubble = tooltip.value
  if (!anchor || !bubble || !visible.value) return

  const margin = 12
  const bubbleWidth = bubble.offsetWidth
  const bubbleHeight = bubble.offsetHeight
  const left = Math.max(margin, Math.min(anchor.left, window.innerWidth - bubbleWidth - margin))
  let top = anchor.bottom + 4
  if (top + bubbleHeight > window.innerHeight - margin) {
    top = anchor.top - bubbleHeight - 4
  }
  top = Math.max(margin, Math.min(top, window.innerHeight - bubbleHeight - margin))
  position.value = { top, left }
}

function schedulePositionUpdate() {
  if (!visible.value) return
  void nextTick(updatePosition)
}

function cancelHoverClose() {
  if (hoverCloseTimer) {
    clearTimeout(hoverCloseTimer)
    hoverCloseTimer = undefined
  }
}

function scheduleHoverClose() {
  cancelHoverClose()
  hoverCloseTimer = setTimeout(() => {
    hovered.value = false
    hoverCloseTimer = undefined
  }, 150)
}

function onPointerEnter(event: PointerEvent) {
  if (event.pointerType !== 'mouse') return
  cancelHoverClose()
  hovered.value = true
  schedulePositionUpdate()
}

function onPointerLeave(event: PointerEvent) {
  if (event.pointerType === 'mouse') scheduleHoverClose()
}

function onFocus() {
  focused.value = trigger.value?.matches(':focus-visible') ?? false
  if (focused.value) schedulePositionUpdate()
}

function onBlur() {
  focused.value = false
  touchOpen.value = false
}

function rememberPointer(event: PointerEvent) {
  lastPointerType = event.pointerType
}

function toggleForTouch() {
  if (lastPointerType === 'touch') {
    focused.value = false
    touchOpen.value = !touchOpen.value
  }
  lastPointerType = ''
}

function onOutsidePointer(event: PointerEvent) {
  const target = event.target as Node
  if (root.value?.contains(target) || tooltip.value?.contains(target)) {
    if (tooltip.value?.contains(target) && event.pointerType === 'touch') {
      focused.value = false
      touchOpen.value = false
    }
    return
  }
  touchOpen.value = false
}

function onEscape(event: KeyboardEvent) {
  if (event.key !== 'Escape' || !visible.value) return
  hovered.value = false
  focused.value = false
  touchOpen.value = false
  trigger.value?.blur()
}

function onTooltipPointerEnter(event: PointerEvent) {
  if (event.pointerType !== 'mouse') return
  cancelHoverClose()
  hovered.value = true
}

function onTooltipPointerLeave(event: PointerEvent) {
  if (event.pointerType === 'mouse') scheduleHoverClose()
}

watch(visible, isVisible => {
  if (isVisible) schedulePositionUpdate()
})
watch(() => props.text, schedulePositionUpdate)

onMounted(() => {
  document.addEventListener('pointerdown', onOutsidePointer)
  document.addEventListener('keydown', onEscape)
  window.addEventListener('resize', schedulePositionUpdate)
  window.addEventListener('scroll', schedulePositionUpdate, true)
})

onBeforeUnmount(() => {
  cancelHoverClose()
  document.removeEventListener('pointerdown', onOutsidePointer)
  document.removeEventListener('keydown', onEscape)
  window.removeEventListener('resize', schedulePositionUpdate)
  window.removeEventListener('scroll', schedulePositionUpdate, true)
})
</script>

<template>
  <span ref="root" class="field-help">
    <button
      ref="trigger"
      type="button"
      class="field-help-trigger"
      :aria-label="label"
      :aria-describedby="id"
      @pointerenter="onPointerEnter"
      @pointerleave="onPointerLeave"
      @focus="onFocus"
      @blur="onBlur"
      @pointerdown="rememberPointer"
      @click="toggleForTouch"
    ><span aria-hidden="true">?</span></button>
  </span>
  <Teleport to="body">
    <span
      :id="id"
      ref="tooltip"
      class="field-help-tooltip"
      role="tooltip"
      :style="{ top: `${position.top}px`, left: `${position.left}px` }"
      :data-visible="visible"
      @pointerenter="onTooltipPointerEnter"
      @pointerleave="onTooltipPointerLeave"
    >{{ text }}</span>
  </Teleport>
</template>

<style scoped>
.field-help {
  position: relative;
  z-index: 1;
  display: inline-flex;
  flex: 0 0 28px;
  align-items: center;
  justify-content: center;
  width: 28px;
  height: 28px;
}
.field-help-trigger {
  display: inline-grid;
  place-items: center;
  width: 28px;
  height: 28px;
  padding: 0;
  color: var(--text-muted);
  border: 0;
  border-radius: 50%;
  background: transparent;
  cursor: help;
}
.field-help-trigger > span {
  display: inline-grid;
  place-items: center;
  width: 14px;
  height: 14px;
  border: 1px solid currentColor;
  border-radius: 50%;
  font-size: 10px;
  font-weight: var(--weight-heading);
  line-height: 1;
}
.field-help-trigger:hover,
.field-help-trigger:focus-visible {
  color: var(--accent-text);
  background: var(--accent-soft);
}
.field-help-trigger:focus-visible {
  outline: var(--focus-width) solid var(--focus);
  outline-offset: 1px;
}
.field-help-tooltip {
  position: fixed;
  z-index: 10000;
  width: max-content;
  min-width: min(180px, calc(100vw - 24px));
  max-width: min(320px, calc(100vw - 24px));
  max-height: calc(100vh - 24px);
  overflow: auto;
  padding: var(--space-2) var(--space-3);
  color: var(--text-primary);
  border: 1px solid var(--border-strong);
  border-radius: var(--radius-control);
  background: var(--surface-raised);
  box-shadow: var(--shadow-menu);
  font-size: var(--font-label);
  line-height: var(--line-height);
  overflow-wrap: anywhere;
  white-space: normal;
  visibility: hidden;
  opacity: 0;
  pointer-events: none;
}
.field-help-tooltip[data-visible="true"] {
  visibility: visible;
  opacity: 1;
  pointer-events: auto;
}
@media (prefers-reduced-motion: no-preference) {
  .field-help-tooltip {
    transition: opacity 120ms ease;
  }
}
</style>
