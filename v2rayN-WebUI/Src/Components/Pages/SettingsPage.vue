<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import type { UiProps } from '../types'
import UiCheckbox from '../UiCheckbox.vue'
import GeneratedCredentialInput from '../UI/GeneratedCredentialInput.vue'
import FieldHelpHint from '../UI/FieldHelpHint.vue'
import SaveBar from '../SaveBar.vue'
import PageFeedback from '../UI/PageFeedback.vue'
import InboundShareDialog from '../Modals/InboundShareDialog.vue'
import { useDraftState } from '../../UI/useDraftState'
import { generateShadowsocksKey, shadowsocksPasswordError } from '../../Composables/shadowsocksKey'
import { additionalMixedError, localMixedError } from '../../Composables/mixedInbound'
import { vmessInboundPortError } from '../../Composables/vmessInbound'

const { t } = useI18n()
const props = defineProps<UiProps>()
const state = props.state
const actions = props.actions
const activeTab = ref('core')
const shareKind = ref<'shadowsocks' | 'vmess' | 'local' | 'additional-mixed' | null>(null)
const localAuthError = computed(() => localMixedError(state.inboundForm))
const mixedError = computed(() => additionalMixedError(state.inboundForm, state.settings.inbound))
const mixedListener = computed(() => state.runtimeStatus?.coreRunning ? state.runtimeStatus.listeners?.find((listener: any) => listener.name === 'additional-mixed' && listener.listening) : null)
const ssPasswordError = computed(() => shadowsocksPasswordError(state.inboundForm.shadowsocks || {}, state.settings.inbound?.shadowsocks))
const ssListener = computed(() => state.runtimeStatus?.coreRunning
  ? state.runtimeStatus.listeners?.find((listener: any) => listener.name === 'shadowsocks' && listener.listening) : null)
const vmessListener = computed(() => state.runtimeStatus?.coreRunning
  ? state.runtimeStatus.listeners?.find((listener: any) => listener.name === 'vmess' && listener.listening) : null)
const vmessError = computed(() => vmessInboundPortError(state.inboundForm.vmess || {}))
const ssMethods = computed(() => {
  const core = String(state.runtimeStatus?.coreType || '').toLowerCase()
  const capabilities = state.settings.options?.shadowsocksMethodsByCore || {}
  const match = Object.keys(capabilities).find(key => key.toLowerCase() === core)
  return match ? capabilities[match] : state.settings.options?.shadowsocksMethods || []
})
const { dirty, status } = useDraftState('settings', () => ({ settings: { inbound: state.inboundForm, core: state.coreForm, app: state.appForm, speed: state.speedForm, mappings: state.settings.coreTypes } }), () => [state.inboundForm, state.coreForm, state.appForm, state.speedForm, state.settings], () => [])
watch(dirty, value => { if (value) shareKind.value = null })
const tabs = [
  { id: 'core', key: 'settings.coreTab' },
  { id: 'application', key: 'settings.application' },
  { id: 'speedtest', key: 'settings.speedtest' },
  { id: 'coreTypes', key: 'settings.coreTypes' },
  { id: 'security', key: 'settings.securityTab' },
]
</script>

<template>
  <section class="page settings-page">
    <div class="page-header page-toolbar"><div class="page-title"><h1>{{ t('settings.title') }}</h1></div></div>
    <PageFeedback scope="settings" />
    <nav class="section-tabs" :aria-label="t('settings.title')"><button v-for="tab in tabs" :key="tab.id" :aria-pressed="activeTab === tab.id" :class="{ selected: activeTab === tab.id }" @click="activeTab = tab.id">{{ t(tab.key) }}</button></nav>

    <section v-if="activeTab === 'core'" class="settings-section">
      <h2 class="inbound-title">{{ t('settings.inbound') }}</h2>
      <div class="form-section settings-subsection">
        <h2>{{ t('settings.commonInboundOptions') }}</h2>
        <p class="muted">{{ t('settings.commonInboundScope') }}</p>
        <div class="inbound-options">
          <div class="inbound-option-help">
            <label class="check-inline"><UiCheckbox aria-describedby="inbound-help-sniffing" v-model="state.inboundForm.sniffingEnabled" />{{ t('settings.sniffing') }}</label>
            <FieldHelpHint id="inbound-help-sniffing" :label="t('settings.helpButton')" :text="t('settings.help.inboundSniffing')" />
          </div>
          <div class="check-inline-group">
            <span class="inbound-option-label"><span>{{ t('settings.destOverride') }}</span><FieldHelpHint id="inbound-help-destOverride" :label="t('settings.helpButton')" :text="t('settings.help.destOverride')" /></span>
            <label v-for="protocol in state.settings.options?.destOverrideProtocols || []" :key="protocol" class="check-inline"><UiCheckbox aria-describedby="inbound-help-destOverride" :model-value="state.inboundForm.destOverride?.includes(protocol)" @change="actions.toggleDestOverride(protocol, $event)" />{{ protocol }}</label>
          </div>
          <div class="inbound-option-help">
            <label class="check-inline"><UiCheckbox aria-describedby="inbound-help-routeOnly" v-model="state.inboundForm.routeOnly" />{{ t('settings.routeOnly') }}</label>
            <FieldHelpHint id="inbound-help-routeOnly" :label="t('settings.helpButton')" :text="t('settings.help.routeOnly')" />
          </div>
        </div>
      </div>
      <div class="form-section settings-subsection">
        <div class="section-heading inbound-heading">
          <h2>{{ t('settings.localMixedInbound') }}</h2>
          <button class="button compact" type="button" :disabled="dirty || !state.settings.inbound?.localPort || Boolean(state.settings.inbound?.mixedMigrationChoices?.length)" :title="dirty ? t('settings.shadowsocksShareSaveFirst') : t('settings.localMixedShareTitle')" @click="shareKind = 'local'">{{ t('settings.shadowsocksShare') }}</button>
        </div>
        <div class="form-grid three-col">
          <label class="inbound-field">{{ t('settings.localPort') }}<input v-model.number="state.inboundForm.localPort" type="number" min="1" max="65535" /></label>
          <div class="inbound-field"><label for="local-mixed-user">{{ t('settings.user') }}</label><GeneratedCredentialInput id="local-mixed-user" v-model="state.inboundForm.localAuthentication.user" kind="username" :disabled="!state.inboundForm.localAuthentication.enabled" /></div>
          <div class="inbound-field"><label for="local-mixed-password">{{ t('settings.pass') }}</label><GeneratedCredentialInput id="local-mixed-password" v-model="state.inboundForm.localAuthentication.password" kind="password" :disabled="!state.inboundForm.localAuthentication.enabled" :configured="state.inboundForm.localAuthentication.passwordConfigured" /></div>
        </div>
        <div class="inbound-options">
          <span aria-live="polite">{{ t('settings.mixedListenAddress', { address: state.inboundForm.allowLANConn ? '0.0.0.0' : '127.0.0.1' }) }}</span>
          <label class="check-inline"><UiCheckbox v-model="state.inboundForm.allowLANConn" />{{ t('settings.allowLan') }}</label>
          <label class="check-inline"><UiCheckbox v-model="state.inboundForm.allowLocalAccess" />{{ t('settings.allowLocalAccess') }}</label>
          <label class="check-inline"><UiCheckbox v-model="state.inboundForm.udpEnabled" />{{ t('settings.udp') }}</label>
          <label class="check-inline"><UiCheckbox v-model="state.inboundForm.localAuthentication.enabled" />{{ t('settings.mixedAuthentication') }}</label>
        </div>
        <p v-if="localAuthError" class="shadowsocks-password-error" role="alert">{{ t(localAuthError) }}</p>
      </div>
      <div class="form-section settings-subsection">
        <div class="section-heading inbound-heading">
          <h2>{{ t('settings.additionalMixedInbound') }}</h2>
          <button class="button compact" type="button" :disabled="dirty || !state.settings.inbound?.additionalMixed?.enabled" :title="dirty ? t('settings.shadowsocksShareSaveFirst') : t('settings.additionalMixedShareTitle')" @click="shareKind = 'additional-mixed'">{{ t('settings.shadowsocksShare') }}</button>
        </div>
        <label v-if="state.settings.inbound?.mixedMigrationChoices?.length" class="migration-choice">
          {{ t('settings.mixedMigrationRequired') }}
          <select :value="state.inboundForm.mixedMigrationChoice" @change="actions.selectMixedMigrationChoice(($event.target as HTMLSelectElement).value)">
            <option value="">{{ t('settings.mixedChooseLegacy') }}</option>
            <option v-for="choice in state.settings.inbound.mixedMigrationChoices" :key="choice.id" :value="choice.id">{{ t(choice.id === 'lan' ? 'settings.mixedLegacyLan' : 'settings.mixedLegacyLocal') }} · {{ choice.inbound.allowLANConn ? '0.0.0.0' : '127.0.0.1' }}:{{ choice.inbound.port }}</option>
          </select>
        </label>
        <div class="inbound-options">
          <label class="check-inline"><UiCheckbox v-model="state.inboundForm.additionalMixed.enabled" />{{ t('settings.enableAdditionalMixed') }}</label>
          <span aria-live="polite">{{ t('settings.mixedListenAddress', { address: state.inboundForm.additionalMixed.allowLANConn ? '0.0.0.0' : '127.0.0.1' }) }}</span>
          <span role="status">{{ mixedListener ? t('settings.shadowsocksRunning', { core: state.runtimeStatus.coreType, address: mixedListener.listenAddress, port: mixedListener.port }) : t('settings.mixedNotRunning') }}</span>
        </div>
        <fieldset class="inbound-fields" :disabled="!state.inboundForm.additionalMixed.enabled">
          <div class="form-grid three-col">
            <label class="inbound-field">{{ t('settings.mixedPort') }}<input v-model.number="state.inboundForm.additionalMixed.port" type="number" min="1" max="65535" /></label>
            <div class="inbound-field"><label for="additional-mixed-user">{{ t('settings.user') }}</label><GeneratedCredentialInput id="additional-mixed-user" v-model="state.inboundForm.additionalMixed.user" kind="username" /></div>
            <div class="inbound-field"><label for="additional-mixed-password">{{ t('settings.pass') }}</label><GeneratedCredentialInput id="additional-mixed-password" v-model="state.inboundForm.additionalMixed.password" kind="password" :configured="state.inboundForm.additionalMixed.passwordConfigured" /></div>
          </div>
          <div class="inbound-options">
            <label class="check-inline"><UiCheckbox v-model="state.inboundForm.additionalMixed.allowLANConn" />{{ t('settings.allowLan') }}</label>
            <label class="check-inline"><UiCheckbox v-model="state.inboundForm.additionalMixed.allowLocalAccess" />{{ t('settings.allowLocalAccess') }}</label>
            <label class="check-inline"><UiCheckbox v-model="state.inboundForm.additionalMixed.udpEnabled" />{{ t('settings.udp') }}</label>
          </div>
        </fieldset>
        <p v-if="mixedError" class="shadowsocks-password-error" role="alert">{{ t(mixedError) }}</p>
      </div>
      <div class="form-section settings-subsection">
        <div class="section-heading inbound-heading">
          <h2>{{ t('settings.shadowsocksInbound') }}</h2>
          <button class="button compact" type="button" :disabled="dirty || !state.settings.inbound?.shadowsocks?.enabled" :title="dirty ? t('settings.shadowsocksShareSaveFirst') : t('settings.shadowsocksShareTitle')" @click="shareKind = 'shadowsocks'">{{ t('settings.shadowsocksShare') }}</button>
        </div>
        <div class="shadowsocks-form">
          <div class="shadowsocks-options">
            <label class="check-inline"><UiCheckbox v-model="state.inboundForm.shadowsocks.enabled" />{{ t('settings.enableShadowsocksInbound') }}</label>
            <span aria-live="polite">{{ t('settings.shadowsocksListenAddress', { address: state.inboundForm.shadowsocks.allowLANConn ? '0.0.0.0' : '127.0.0.1' }) }}</span>
            <span role="status">{{ ssListener ? t('settings.shadowsocksRunning', { core: state.runtimeStatus.coreType, address: ssListener.listenAddress, port: ssListener.port }) : t('settings.shadowsocksNotRunning') }}</span>
          </div>
          <fieldset class="inbound-fields" :disabled="!state.inboundForm.shadowsocks.enabled">
          <div class="form-grid three-col">
            <label class="inbound-field"><span>{{ t('settings.shadowsocksPort') }}</span><input v-model.number="state.inboundForm.shadowsocks.port" type="number" min="1" max="65535" /></label>
            <label class="inbound-field"><span>{{ t('settings.shadowsocksMethod') }}</span><select v-model="state.inboundForm.shadowsocks.method"><option v-if="!ssMethods.includes(state.inboundForm.shadowsocks.method)" :value="state.inboundForm.shadowsocks.method" disabled>{{ state.inboundForm.shadowsocks.method }}</option><option v-for="method in ssMethods" :key="method" :value="method">{{ method }}</option></select></label>
            <div class="inbound-field">
              <label for="shadowsocks-password">{{ t('settings.shadowsocksPassword') }}</label>
              <div class="shadowsocks-key-input">
              <input id="shadowsocks-password" v-model="state.inboundForm.shadowsocks.password" type="password" autocomplete="new-password"
                :aria-invalid="Boolean(ssPasswordError)" :aria-describedby="ssPasswordError ? 'shadowsocks-password-error' : undefined"
                :placeholder="state.inboundForm.shadowsocks.passwordConfigured ? '••••••••' : t('settings.shadowsocksPasswordPlaceholder')"
                :title="state.inboundForm.shadowsocks.passwordConfigured ? t('settings.shadowsocksPasswordConfigured') : t('settings.shadowsocksPasswordRequired')"
                :aria-description="state.inboundForm.shadowsocks.passwordConfigured ? t('settings.shadowsocksPasswordConfigured') : t('settings.shadowsocksPasswordRequired')" />
              <button class="button" type="button" :disabled="!ssMethods.includes(state.inboundForm.shadowsocks.method)" @click="state.inboundForm.shadowsocks.password = generateShadowsocksKey(state.inboundForm.shadowsocks.method)">{{ t('settings.generateShadowsocksKey') }}</button>
              </div>
              <span v-if="ssPasswordError" id="shadowsocks-password-error" class="shadowsocks-password-error" role="alert">{{ t(ssPasswordError) }}</span>
            </div>
          </div>
          <div class="shadowsocks-options">
            <label class="check-inline"><UiCheckbox v-model="state.inboundForm.shadowsocks.allowLANConn" />{{ t('settings.shadowsocksAllowLan') }}</label>
            <label class="check-inline"><UiCheckbox v-model="state.inboundForm.shadowsocks.allowLocalAccess" />{{ t('settings.allowLocalAccess') }}</label>
            <label class="check-inline"><UiCheckbox v-model="state.inboundForm.shadowsocks.udpEnabled" />{{ t('settings.shadowsocksUdp') }}</label>
          </div>
          </fieldset>
        </div>
      </div>
      <div class="form-section settings-subsection">
        <div class="section-heading inbound-heading">
          <h2>{{ t('settings.vmessInbound') }}</h2>
          <button class="button compact" type="button" :disabled="dirty || !state.settings.inbound?.vmess?.enabled || !state.settings.inbound?.vmess?.clientIdConfigured" :title="dirty || !state.settings.inbound?.vmess?.clientIdConfigured ? t('settings.inboundShareSaveFirst') : t('settings.vmessShareTitle')" @click="shareKind = 'vmess'">{{ t('settings.shadowsocksShare') }}</button>
        </div>
        <div class="shadowsocks-form">
          <div class="shadowsocks-options">
            <label class="check-inline"><UiCheckbox v-model="state.inboundForm.vmess.enabled" />{{ t('settings.enableVmessInbound') }}</label>
            <span aria-live="polite">{{ t('settings.vmessListenAddress', { address: state.inboundForm.vmess.allowLANConn ? '0.0.0.0' : '127.0.0.1' }) }}</span>
            <span role="status">{{ vmessListener ? t('settings.vmessRunning', { core: state.runtimeStatus.coreType, address: vmessListener.listenAddress, port: vmessListener.port }) : t('settings.vmessNotRunning') }}</span>
            <span role="status">{{ state.inboundForm.vmess.clientIdConfigured ? t('settings.vmessClientIdConfigured') : t('settings.vmessClientIdGeneratedOnSave') }}</span>
          </div>
          <fieldset class="inbound-fields" :disabled="!state.inboundForm.vmess.enabled">
            <div class="form-grid three-col">
              <label class="inbound-field"><span>{{ t('settings.vmessPort') }}</span><input v-model.number="state.inboundForm.vmess.port" type="number" min="1" max="65535" :aria-invalid="Boolean(vmessError)" /></label>
            </div>
            <div class="shadowsocks-options">
              <label class="check-inline"><UiCheckbox v-model="state.inboundForm.vmess.allowLANConn" />{{ t('settings.allowLan') }}</label>
              <label class="check-inline"><UiCheckbox v-model="state.inboundForm.vmess.allowLocalAccess" />{{ t('settings.allowLocalAccess') }}</label>
            </div>
          </fieldset>
          <p v-if="vmessError" class="shadowsocks-password-error" role="alert">{{ t(vmessError) }}</p>
        </div>
      </div>
      <div class="form-section settings-subsection core-settings"><h2>{{ t('settings.core') }}</h2>
        <section class="core-settings-group">
          <h3>{{ t('settings.loggingGroup') }}</h3>
          <div class="form-grid three-col">
            <div class="core-setting-field">
              <div class="core-setting-label-row core-setting-check-row">
                <label class="check-inline" for="core-setting-logEnabled"><UiCheckbox id="core-setting-logEnabled" aria-describedby="core-help-logEnabled" v-model="state.coreForm.logEnabled" />{{ t('settings.logEnabled') }}</label>
                <FieldHelpHint id="core-help-logEnabled" :label="t('settings.helpButton')" :text="t('settings.help.logEnabled')" />
              </div>
            </div>
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-loglevel">{{ t('settings.loglevel') }}</label>
                <FieldHelpHint id="core-help-loglevel" :label="t('settings.helpButton')" :text="t('settings.help.loglevel')" />
              </div>
              <select id="core-setting-loglevel" aria-describedby="core-help-loglevel" v-model="state.coreForm.loglevel"><option v-for="level in state.settings.options?.logLevels || []" :key="level">{{ level }}</option></select>
            </div>
          </div>
        </section>
        <section class="core-settings-group">
          <h3>{{ t('settings.generalGroup') }}</h3>
          <div class="form-grid three-col">
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-defFingerprint">{{ t('settings.fingerprint') }}</label>
                <FieldHelpHint id="core-help-defFingerprint" :label="t('settings.helpButton')" :text="t('settings.help.defFingerprint')" />
              </div>
              <select id="core-setting-defFingerprint" aria-describedby="core-help-defFingerprint" v-model="state.coreForm.defFingerprint"><option v-for="value in state.settings.options?.fingerprints || []" :key="value || 'none'" :value="value">{{ value || t('common.none') }}</option></select>
            </div>
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-defUserAgent">{{ t('settings.userAgent') }}</label>
                <FieldHelpHint id="core-help-defUserAgent" :label="t('settings.helpButton')" :text="t('settings.help.defUserAgent')" />
              </div>
              <select id="core-setting-defUserAgent" aria-describedby="core-help-defUserAgent" v-model="state.coreForm.defUserAgent"><option value="">{{ t('common.none') }}</option><option v-for="value in state.settings.options?.userAgents || []" :key="value" :value="value">{{ value }}</option></select>
            </div>
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-sendThrough">{{ t('settings.sendThrough') }}</label>
                <FieldHelpHint id="core-help-sendThrough" :label="t('settings.helpButton')" :text="t('settings.help.sendThrough')" />
              </div>
              <input id="core-setting-sendThrough" aria-describedby="core-help-sendThrough" v-model="state.coreForm.sendThrough" />
            </div>
          </div>
          <div class="form-grid three-col">
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-bindInterface">{{ t('settings.bindInterface') }}</label>
                <FieldHelpHint id="core-help-bindInterface" :label="t('settings.helpButton')" :text="t('settings.help.bindInterface')" />
              </div>
              <input id="core-setting-bindInterface" aria-describedby="core-help-bindInterface" v-model="state.coreForm.bindInterface" />
            </div>
          </div>
          <div class="form-grid three-col">
            <div class="core-setting-field">
              <div class="core-setting-label-row core-setting-check-row">
                <label class="check-inline" for="core-setting-enableFragment"><UiCheckbox id="core-setting-enableFragment" aria-describedby="core-help-enableFragment" v-model="state.coreForm.enableFragment" />{{ t('settings.fragment') }}</label>
                <FieldHelpHint id="core-help-enableFragment" :label="t('settings.helpButton')" :text="t('settings.help.enableFragment')" />
              </div>
            </div>
            <div class="core-setting-field">
              <div class="core-setting-label-row core-setting-check-row">
                <label class="check-inline" for="core-setting-enableFinalFragment"><UiCheckbox id="core-setting-enableFinalFragment" aria-describedby="core-help-enableFinalFragment" v-model="state.coreForm.enableFinalFragment" />{{ t('settings.finalFragment') }}</label>
                <FieldHelpHint id="core-help-enableFinalFragment" :label="t('settings.helpButton')" :text="t('settings.help.enableFinalFragment')" />
              </div>
            </div>
          </div>
        </section>
        <section class="core-settings-group">
          <h3>Hysteria</h3>
          <div class="form-grid three-col">
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-hy2UpMbps">{{ t('settings.hy2Up') }}</label>
                <FieldHelpHint id="core-help-hy2UpMbps" :label="t('settings.helpButton')" :text="t('settings.help.hy2UpMbps')" />
              </div>
              <input id="core-setting-hy2UpMbps" aria-describedby="core-help-hy2UpMbps" v-model.number="state.coreForm.hy2UpMbps" type="number" min="0" />
            </div>
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-hy2DownMbps">{{ t('settings.hy2Down') }}</label>
                <FieldHelpHint id="core-help-hy2DownMbps" :label="t('settings.helpButton')" :text="t('settings.help.hy2DownMbps')" />
              </div>
              <input id="core-setting-hy2DownMbps" aria-describedby="core-help-hy2DownMbps" v-model.number="state.coreForm.hy2DownMbps" type="number" min="0" />
            </div>
          </div>
        </section>
        <section class="core-settings-group">
          <h3>Xray</h3>
          <div class="form-grid three-col">
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-mux4RayConcurrency">{{ t('settings.muxRay') }}</label>
                <FieldHelpHint id="core-help-mux4RayConcurrency" :label="t('settings.helpButton')" :text="t('settings.help.mux4RayConcurrency')" />
              </div>
              <input id="core-setting-mux4RayConcurrency" aria-describedby="core-help-mux4RayConcurrency" v-model.number="state.coreForm.mux4RayConcurrency" type="number" min="0" />
            </div>
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-mux4RayXudpConcurrency">{{ t('settings.muxXudp') }}</label>
                <FieldHelpHint id="core-help-mux4RayXudpConcurrency" :label="t('settings.helpButton')" :text="t('settings.help.mux4RayXudpConcurrency')" />
              </div>
              <input id="core-setting-mux4RayXudpConcurrency" aria-describedby="core-help-mux4RayXudpConcurrency" v-model.number="state.coreForm.mux4RayXudpConcurrency" type="number" min="0" />
            </div>
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-mux4RayXudpProxyUDP443">{{ t('settings.muxXudp443') }}</label>
                <FieldHelpHint id="core-help-mux4RayXudpProxyUDP443" :label="t('settings.helpButton')" :text="t('settings.help.mux4RayXudpProxyUDP443')" />
              </div>
              <select id="core-setting-mux4RayXudpProxyUDP443" aria-describedby="core-help-mux4RayXudpProxyUDP443" v-model="state.coreForm.mux4RayXudpProxyUDP443"><option value="">{{ t('common.none') }}</option><option v-for="value in state.settings.options?.mux4RayXudpProxyUDP443Options || []" :key="value" :value="value">{{ value }}</option></select>
            </div>
          </div>
          <div class="form-grid three-col">
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-fragmentPackets">{{ t('settings.fragmentPackets') }}</label>
                <FieldHelpHint id="core-help-fragmentPackets" :label="t('settings.helpButton')" :text="t('settings.help.fragmentPackets')" />
              </div>
              <select id="core-setting-fragmentPackets" aria-describedby="core-help-fragmentPackets" v-model="state.coreForm.fragmentPackets"><option value="">{{ t('common.none') }}</option><option v-for="value in state.settings.options?.fragmentPacketsOptions || []" :key="value" :value="value">{{ value }}</option></select>
            </div>
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-fragmentMaxSplit">{{ t('settings.fragmentMaxSplit') }}</label>
                <FieldHelpHint id="core-help-fragmentMaxSplit" :label="t('settings.helpButton')" :text="t('settings.help.fragmentMaxSplit')" />
              </div>
              <input id="core-setting-fragmentMaxSplit" aria-describedby="core-help-fragmentMaxSplit" v-model="state.coreForm.fragmentMaxSplit" />
            </div>
          </div>
          <div class="form-grid three-col">
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-fragmentLengthsText">{{ t('settings.fragmentLengths') }}</label>
                <FieldHelpHint id="core-help-fragmentLengthsText" :label="t('settings.helpButton')" :text="t('settings.help.fragmentLengthsText')" />
              </div>
              <textarea id="core-setting-fragmentLengthsText" aria-describedby="core-help-fragmentLengthsText" v-model="state.coreForm.fragmentLengthsText" />
            </div>
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-fragmentDelaysText">{{ t('settings.fragmentDelays') }}</label>
                <FieldHelpHint id="core-help-fragmentDelaysText" :label="t('settings.helpButton')" :text="t('settings.help.fragmentDelaysText')" />
              </div>
              <textarea id="core-setting-fragmentDelaysText" aria-describedby="core-help-fragmentDelaysText" v-model="state.coreForm.fragmentDelaysText" />
            </div>
          </div>
        </section>
        <section class="core-settings-group">
          <h3>sing-box</h3>
          <div class="form-grid three-col">
            <div class="core-setting-field">
              <div class="core-setting-label-row">
                <label for="core-setting-mux4SboxProtocol">{{ t('settings.muxSboxProtocol') }}</label>
                <FieldHelpHint id="core-help-mux4SboxProtocol" :label="t('settings.helpButton')" :text="t('settings.help.mux4SboxProtocol')" />
              </div>
              <select id="core-setting-mux4SboxProtocol" aria-describedby="core-help-mux4SboxProtocol" v-model="state.coreForm.mux4SboxProtocol"><option v-for="value in state.settings.options?.mux4SboxProtocols || []" :key="value || 'none'" :value="value">{{ value || t('common.none') }}</option></select>
            </div>
            <div class="core-setting-field">
              <div class="core-setting-label-row core-setting-check-row">
                <label class="check-inline" for="core-setting-mux4SboxPadding"><UiCheckbox id="core-setting-mux4SboxPadding" aria-describedby="core-help-mux4SboxPadding" v-model="state.coreForm.mux4SboxPadding" />{{ t('settings.muxSboxPadding') }}</label>
                <FieldHelpHint id="core-help-mux4SboxPadding" :label="t('settings.helpButton')" :text="t('settings.help.mux4SboxPadding')" />
              </div>
            </div>
            <div class="core-setting-field">
              <div class="core-setting-label-row core-setting-check-row">
                <label class="check-inline" for="core-setting-enableCacheFile4Sbox"><UiCheckbox id="core-setting-enableCacheFile4Sbox" aria-describedby="core-help-enableCacheFile4Sbox" v-model="state.coreForm.enableCacheFile4Sbox" />{{ t('settings.cacheSbox') }}</label>
                <FieldHelpHint id="core-help-enableCacheFile4Sbox" :label="t('settings.helpButton')" :text="t('settings.help.enableCacheFile4Sbox')" />
              </div>
            </div>
          </div>
        </section>
      </div>
    </section>

    <section v-else-if="activeTab === 'application'" class="settings-section form-section"><div class="form-grid three-col">
       <label class="check-inline"><UiCheckbox v-model="state.appForm.enableStatistics" />{{ t('settings.statistics') }}</label><label class="check-inline"><UiCheckbox v-model="state.appForm.displayRealTimeSpeed" />{{ t('settings.realtimeSpeed') }}</label><label class="check-inline"><UiCheckbox v-model="state.appForm.keepOlderDedupl" />{{ t('settings.keepOlderDedupl') }}</label><label>{{ t('settings.geoAutoUpdate') }}<input v-model.number="state.appForm.geoAutoUpdateInterval" type="number" min="0" /></label><label>{{ t('settings.rootCertProvider') }}<select v-model="state.appForm.rootCertProvider"><option :value="null">{{ t('common.none') }}</option><option v-for="provider in state.settings.options?.rootCertProviders || []" :key="provider" :value="provider">{{ provider }}</option></select></label><label>{{ t('settings.geoSourceUrl') }}<input v-model="state.appForm.geoSourceUrl" list="settings-geo-sources" /><datalist id="settings-geo-sources"><option v-for="value in state.settings.options?.geoFilesSources || []" :key="value" :value="value" /></datalist></label><label>{{ t('settings.srsSourceUrl') }}<input v-model="state.appForm.srsSourceUrl" list="settings-srs-sources" /><datalist id="settings-srs-sources"><option v-for="value in state.settings.options?.singboxRulesetSources || []" :key="value" :value="value" /></datalist></label><label>{{ t('settings.routeRulesSourceUrl') }}<input v-model="state.appForm.routeRulesTemplateSourceUrl" list="settings-routing-sources" /><datalist id="settings-routing-sources"><option v-for="value in state.settings.options?.routingRulesSources || []" :key="value" :value="value" /></datalist></label><label>{{ t('settings.subConvertUrl') }}<input v-model="state.appForm.subConvertUrl" list="settings-subconvert-sources" /><datalist id="settings-subconvert-sources"><option v-for="value in state.settings.options?.subConvertUrls || []" :key="value" :value="value" /></datalist></label>
    </div></section>

    <section v-else-if="activeTab === 'speedtest'" class="settings-section form-section"><div class="form-grid three-col">
      <label>{{ t('settings.speedTimeout') }}<select v-model.number="state.speedForm.speedTestTimeout"><option v-if="!state.settings.options?.speedTestTimeouts?.includes(state.speedForm.speedTestTimeout)" :value="state.speedForm.speedTestTimeout">{{ state.speedForm.speedTestTimeout }}</option><option v-for="value in state.settings.options?.speedTestTimeouts || []" :key="value" :value="value">{{ value }}</option></select></label><label>{{ t('settings.mixedConcurrency') }}<select v-model.number="state.speedForm.mixedConcurrencyCount"><option v-if="!state.settings.options?.mixedConcurrencyCounts?.includes(state.speedForm.mixedConcurrencyCount)" :value="state.speedForm.mixedConcurrencyCount">{{ state.speedForm.mixedConcurrencyCount }}</option><option v-for="value in state.settings.options?.mixedConcurrencyCounts || []" :key="value" :value="value">{{ value }}</option></select></label><label>{{ t('settings.speedUrl') }}<input v-model="state.speedForm.speedTestUrl" list="speed-test-urls" /><datalist id="speed-test-urls"><option v-for="value in state.settings.options?.speedTestUrls || []" :key="value" :value="value" /></datalist></label><label>{{ t('settings.pingUrl') }}<input v-model="state.speedForm.speedPingTestUrl" list="speed-ping-urls" /><datalist id="speed-ping-urls"><option v-for="value in state.settings.options?.speedPingTestUrls || []" :key="value" :value="value" /></datalist></label><label>{{ t('settings.ipApiUrl') }}<input v-model="state.speedForm.ipapiUrl" list="speed-ipapi-urls" /><datalist id="speed-ipapi-urls"><option v-for="value in state.settings.options?.ipapiUrls || []" :key="value" :value="value" /></datalist></label><label>{{ t('settings.udpTarget') }}<input v-model="state.speedForm.udpTestTarget" list="speed-udp-targets" /><datalist id="speed-udp-targets"><option v-for="value in state.settings.options?.udpTestTargets || []" :key="value" :value="value" /></datalist></label>
    </div></section>

    <section v-else-if="activeTab === 'coreTypes'" class="settings-section form-section"><div class="settings-subsection"><div class="section-heading"><div><h2>{{ t('settings.coreTypes') }}</h2><small>{{ t('settings.coreTypesHint') }}</small></div></div><div class="mapping-list"><div v-for="mapping in state.settings.coreTypes || []" :key="mapping.configType" class="mapping-row"><span>{{ mapping.configType }}</span><select v-model="mapping.coreType"><option v-for="core in state.coreTypes" :key="core" :value="core">{{ core === 'sing_box' ? 'sing-box' : core }}</option></select></div></div></div></section>

    <section v-else class="settings-section">
      <h2 class="inbound-title">{{ t('settings.securityTab') }}</h2>
      <div class="form-section settings-subsection">
        <h2>{{ t('settings.managementKey') }}</h2>
        <p v-if="state.managementKeyConfigured && state.environmentKeyConfigured" role="status">{{ t('settings.managementKeyFromEnvironment') }}</p>
        <p v-else-if="state.managementKeyConfigured" role="status">{{ t('settings.managementKeyConfigured') }}</p>
        <template v-else>
          <p>{{ t('settings.managementKeyOptional') }}</p>
          <form v-if="state.setupAllowedFromRequest" class="security-auth-form" @submit.prevent="actions.configureManagementKey">
              <label>{{ t('setup.managementKey') }}<input v-model="state.setupKey" type="password" autocomplete="new-password" minlength="12" maxlength="4096" required /></label>
            <p v-if="state.setupError" class="setup-error" role="alert">{{ state.setupError }}</p>
            <button class="button primary" type="submit" :disabled="state.setupSubmitting">{{ state.setupSubmitting ? t('common.working') : t('settings.setManagementKey') }}</button>
          </form>
          <p v-else>{{ t('settings.managementKeySetLocally') }}</p>
        </template>
      </div>
      <div class="form-section settings-subsection">
        <h2>{{ t('settings.localAuth') }}</h2>
        <p role="status">{{ state.localAuthEnabled ? t('settings.localAuthEnabled') : t('settings.localAuthDisabled') }}</p>
        <p>{{ state.localAuthAvailable ? t('settings.localAuthAvailable') : t('settings.localAuthUnavailable') }}</p>
      </div>
    </section>

    <SaveBar v-if="activeTab !== 'security'" :label="t('settings.saveAll')" :busy="state.saving || Boolean(status.writes)" :disabled="Boolean(ssPasswordError || mixedError || localAuthError || vmessError)" :dirty="dirty" @save="actions.saveAllSettings" />
    <InboundShareDialog v-if="shareKind" :kind="shareKind" :actions="actions" @close="shareKind = null" />
  </section>
</template>
