<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import type { UiActions } from '../types'
import type { ApiError } from '../../Composables/types'
import ShareDialog from './ShareDialog.vue'

const props = defineProps<{ actions: UiActions; kind: 'shadowsocks' | 'vmess' | 'local' | 'additional-mixed' }>()
const emit = defineEmits<{ close: [] }>()
const { t } = useI18n()
const title = computed(() => t(props.kind === 'shadowsocks' ? 'settings.shadowsocksShareTitle' : props.kind === 'vmess' ? 'settings.vmessShareTitle' : props.kind === 'local' ? 'settings.localMixedShareTitle' : 'settings.additionalMixedShareTitle'))
const address = ref('')
const remarks = ref('')
const addresses = ref<{ interfaceName: string; address: string }[]>([])
const listenAddress = ref('')
const port = ref<number | null>(null)
const busy = ref(false)
const fetchingIp = ref(false)
const url = ref('')
const errorMessage = ref('')

function showError(error: unknown) {
  const failure = error as ApiError
  errorMessage.value = failure.messageKey ? t(failure.messageKey) : t('errors.internal')
}

onMounted(async () => {
  try {
    const options = await props.actions.getInboundShareOptions(props.kind)
    addresses.value = options.addresses
    listenAddress.value = options.listenAddress
    port.value = options.port
  } catch (error) { showError(error) }
})

watch([address, remarks], () => { url.value = ''; errorMessage.value = '' })

async function generate() {
  if (busy.value || !address.value.trim()) return
  busy.value = true
  url.value = ''
  errorMessage.value = ''
  try {
    const result = await props.actions.generateInboundShare(props.kind, address.value.trim(), remarks.value.trim())
    if (result) url.value = result.url
  } catch (error) { showError(error) }
  finally { busy.value = false }
}

async function fetchPublicIp() {
  if (busy.value) return
  busy.value = true
  fetchingIp.value = true
  errorMessage.value = ''
  try {
    const result = await props.actions.getPublicIp()
    address.value = result.address
    url.value = ''
  } catch (error) { showError(error) }
  finally { busy.value = false; fetchingIp.value = false }
}

</script>

<template>
  <ShareDialog :title="title" :url="url" :output-label="t('settings.inboundShareLink')" :generate-label="t('settings.inboundShareGenerate')" :busy="busy" :can-generate="Boolean(address.trim())" :error-message="errorMessage" @generate="generate" @close="emit('close')">
          <div class="form-grid">
            <small v-if="listenAddress">{{ t('settings.shadowsocksShareListener', { address: listenAddress, port }) }}</small>
            <label>{{ t('settings.shadowsocksShareAddress') }}
              <input v-model="address" :disabled="busy" required maxlength="253" placeholder="192.168.1.20" autocomplete="off" spellcheck="false" aria-describedby="inbound-share-address-hint" />
            </label>
            <div class="share-address-options" role="group" :aria-label="t('settings.shadowsocksShareAddress')">
              <button class="button compact" type="button" :disabled="busy" :aria-busy="fetchingIp" @click="fetchPublicIp">{{ t(fetchingIp ? 'settings.publicIpLoading' : 'settings.getPublicIp') }}</button>
              <button v-for="item in addresses" :key="item.address" class="button compact" type="button" :disabled="busy" :aria-pressed="address === item.address" @click="address = item.address">{{ item.interfaceName }} · {{ item.address }}</button>
            </div>
            <small id="inbound-share-address-hint">{{ t('settings.shadowsocksShareAddressHint') }}</small>
            <label>{{ t('settings.shadowsocksShareRemarks') }}<input v-model="remarks" :disabled="busy" maxlength="200" autocomplete="off" /></label>
          </div>
  </ShareDialog>
</template>

<style scoped>
.share-address-options { display: flex; flex-wrap: wrap; gap: var(--space-2); min-width: 0; }
.share-address-options button { max-width: 100%; overflow-wrap: anywhere; white-space: normal; }
</style>
