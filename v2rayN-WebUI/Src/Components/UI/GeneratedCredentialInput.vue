<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { generateMixedUsername, generateMixedPassword } from '../../Composables/mixedCredentials'

const props = defineProps<{ id: string; kind: 'username' | 'password'; disabled?: boolean; configured?: boolean }>()
const value = defineModel<string>({ default: '' })
const { t } = useI18n()

function generate() {
  value.value = props.kind === 'username' ? generateMixedUsername() : generateMixedPassword()
}
</script>

<template>
  <div class="credential-input">
    <input :id="id" v-model="value" :type="kind === 'password' ? 'password' : 'text'" :disabled="disabled"
      :autocomplete="kind === 'password' ? 'new-password' : 'off'" spellcheck="false"
      :placeholder="kind === 'password' && configured ? '••••••••' : ''"
      :title="kind === 'password' ? t('settings.mixedPasswordRetained') : undefined" />
    <button class="button" type="button" :disabled="disabled"
      :aria-label="t(kind === 'username' ? 'settings.randomUsername' : 'settings.randomPassword')" @click="generate">{{ t('settings.randomGenerate') }}</button>
  </div>
</template>

<style scoped>
.credential-input { display: flex; align-items: center; gap: var(--space-2); min-width: 0; }
.credential-input input { flex: 1; min-width: 0; }
.credential-input button { flex-shrink: 0; white-space: nowrap; }
</style>
