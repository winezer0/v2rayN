<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import type { UiProps } from '../../Components/types'
import UiButton from '../../Components/UI/UiButton.vue'
const { t } = useI18n()
const props = defineProps<UiProps>()
const state = props.state
const actions = props.actions
const brandLogoSrc = './v2rayN.png'
</script>

<template>
  <section v-if="!state.setupStatusReady || state.localSessionPending" class="auth-wrap">
    <div class="auth-box" role="status">
      <p class="loading-state">{{ state.localSessionPending ? t('auth.localConnecting') : t('common.loading') }}</p>
      <p class="muted">{{ t('backend.currentService') }}: {{ state.currentService }}</p>
    </div>
  </section>
  <section v-else-if="state.localAuthAvailable" class="auth-wrap">
    <div class="auth-box setup-box">
      <div class="auth-title"><img class="brand-glyph" :src="brandLogoSrc" alt="" /><div><strong>{{ t('auth.localTitle') }}</strong><small>{{ t('brand') }}</small></div></div>
      <p>{{ t('backend.currentService') }}: {{ state.currentService }}</p>
      <p>{{ t('auth.localHint') }}</p>
      <p v-if="state.localSessionError" class="setup-error" role="alert">{{ state.localSessionError }}</p>
      <UiButton class="primary" type="button" :disabled="state.localSessionPending" @click="actions.connectLocally">{{ t('auth.reconnectLocal') }}</UiButton>

      <details class="auth-extra">
        <summary>{{ state.setupRequired ? t('auth.configureOptionalKey') : t('auth.useManagementKey') }}</summary>
        <form v-if="state.setupRequired" class="auth-extra-content" @submit.prevent="actions.configureManagementKey">
          <p>{{ t('setup.description') }}</p>
          <label>{{ t('setup.managementKey') }}<input v-model="state.setupKey" type="password" autocomplete="new-password" minlength="12" maxlength="4096" required /></label>
          <p v-if="state.setupError" class="setup-error" role="alert">{{ state.setupError }}</p>
          <UiButton class="primary" type="submit" :disabled="state.setupSubmitting">{{ state.setupSubmitting ? t('common.working') : t('setup.submit') }}</UiButton>
        </form>
        <form v-else class="auth-extra-content" @submit.prevent="actions.login">
          <label class="field-label" for="management-key-local">{{ t('auth.token') }}</label>
          <input id="management-key-local" v-model="state.managementKeyDraft" type="password" autocomplete="current-password" :placeholder="t('auth.placeholder')" />
          <div class="auth-actions">
            <UiButton class="primary" type="submit">{{ t('auth.connect') }}</UiButton>
            <UiButton type="button" :disabled="state.healthCheckPending" @click="actions.testHealth">{{ state.healthCheckPending ? t('auth.healthChecking') : t('auth.healthCheck') }}</UiButton>
          </div>
          <p v-if="state.healthCheckMessage" class="auth-health-result" :class="`is-${state.healthCheckState}`" :role="state.healthCheckState === 'error' ? 'alert' : 'status'">{{ state.healthCheckMessage }}</p>
        </form>
      </details>
    </div>
  </section>
  <section v-else-if="state.setupStatusError" class="auth-wrap">
    <div class="auth-box setup-box">
      <div class="auth-title"><img class="brand-glyph" :src="brandLogoSrc" alt="" /><div><strong>{{ t('backend.unavailableTitle') }}</strong><small>{{ t('brand') }}</small></div></div>
      <p>{{ t('backend.unavailableHint') }}</p>
      <p class="muted">{{ t('backend.currentService') }}: {{ state.currentService }}</p>
      <UiButton class="primary" type="button" :disabled="state.retrying" @click="actions.retryConnection">{{ state.retrying ? t('common.working') : t('backend.retry') }}</UiButton>
    </div>
  </section>
  <section v-else-if="state.setupRequired && !state.setupAllowedFromRequest" class="auth-wrap">
    <div class="auth-box setup-box">
      <div class="auth-title"><img class="brand-glyph" :src="brandLogoSrc" alt="" /><div><strong>{{ t('setup.title') }}</strong><small>{{ t('brand') }}</small></div></div>
      <p>{{ t('setup.localOnly') }}</p>
    </div>
  </section>
  <section v-else-if="state.setupRequired" class="auth-wrap">
    <form class="auth-box setup-box" @submit.prevent="actions.configureManagementKey">
      <div class="auth-title"><img class="brand-glyph" :src="brandLogoSrc" alt="" /><div><strong>{{ t('setup.title') }}</strong><small>{{ t('brand') }}</small></div></div>
      <p>{{ t('backend.currentService') }}: {{ state.currentService }}</p>
      <p>{{ t('setup.description') }}</p>
      <label>{{ t('setup.managementKey') }}<input v-model="state.setupKey" type="password" autocomplete="new-password" minlength="12" maxlength="4096" required /></label>
      <p v-if="state.setupError" class="setup-error" role="alert">{{ state.setupError }}</p>
      <UiButton class="primary" type="submit" :disabled="state.setupSubmitting">{{ state.setupSubmitting ? t('common.working') : t('setup.submit') }}</UiButton>
    </form>
  </section>
  <section v-else class="auth-wrap">
    <div class="auth-content">
      <form class="auth-box" @submit.prevent="actions.login">
        <div class="auth-title"><img class="brand-glyph" :src="brandLogoSrc" alt="" /><div><strong>{{ t('auth.title') }}</strong><small>{{ t('brand') }}</small></div></div>
        <p>{{ t('backend.currentService') }}: {{ state.currentService }}</p>
        <p>{{ t('auth.hint') }}</p>
        <label class="field-label" for="management-key">{{ t('auth.token') }}</label>
        <input id="management-key" v-model="state.managementKeyDraft" type="password" autocomplete="current-password" :placeholder="t('auth.placeholder')" />
        <div class="auth-actions">
          <UiButton class="primary" type="submit">{{ t('auth.connect') }}</UiButton>
          <UiButton type="button" :disabled="state.healthCheckPending" @click="actions.testHealth">{{ state.healthCheckPending ? t('auth.healthChecking') : t('auth.healthCheck') }}</UiButton>
        </div>
        <p v-if="state.healthCheckMessage" class="auth-health-result" :class="`is-${state.healthCheckState}`" :role="state.healthCheckState === 'error' ? 'alert' : 'status'">{{ state.healthCheckMessage }}</p>
      </form>
    </div>
  </section>
</template>
