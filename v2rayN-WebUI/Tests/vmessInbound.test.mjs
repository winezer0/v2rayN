import assert from 'node:assert/strict'
import test from 'node:test'
import { vmessInboundPortError } from '../Src/Composables/vmessInbound.ts'
import { createSourceHarness } from './helpers/loadSource.mjs'

test('VMess inbound requires an integer listen port only when enabled', () => {
  assert.equal(vmessInboundPortError({ enabled: false, port: null }), '')
  assert.equal(vmessInboundPortError({ enabled: true, port: 20809 }), '')
  for (const port of [null, 0, 65536, 1.5, '']) {
    assert.equal(vmessInboundPortError({ enabled: true, port }), 'settings.vmessPortRequired')
  }
})

test('inbound share actions request and generate a VMess share through the backend', async () => {
  const harness = createSourceHarness()
  const { useSettings } = harness.loadSource('Src/Composables/useSettings.ts')
  const calls = []
  const vue = harness.vue
  const settings = useSettings({
    t: key => key, showNotice() {}, showError() {}, loadStatus: async () => {},
    coreTypes: vue.ref([]), runtimeStatus: vue.ref(null), routingForm: vue.ref({}), routingOptions: vue.ref({}),
    request: async () => ({}), download: async () => ({}), data: async (path, init) => { calls.push({ path, init }); return {} },
    operationMessage: () => '', queryPath: path => path, canonicalCode: value => value, coreTypeRoute: value => value,
  })

  await settings.settingsPageActions.getInboundShareOptions('vmess')
  await settings.settingsPageActions.generateInboundShare('vmess', '203.0.113.10', 'home')
  assert.equal(calls[0].path, '/api/settings/inbound/vmess/share-options')
  assert.equal(calls[1].path, '/api/settings/inbound/vmess/share')
  assert.deepEqual(calls[1].init.body, { address: '203.0.113.10', remarks: 'home' })
  await harness.dispose()
})

test('VMess share dialog is wired into settings and uses the common share controls', async () => {
  const { readFile } = await import('node:fs/promises')
  const page = await readFile(new URL('../Src/Components/Pages/SettingsPage.vue', import.meta.url), 'utf8')
  const dialog = await readFile(new URL('../Src/Components/Modals/InboundShareDialog.vue', import.meta.url), 'utf8')
  assert.match(page, /shareKind = 'vmess'/)
  assert.match(dialog, /'vmess' \| 'local'/)
  assert.match(dialog, /settings\.inboundShareLink/)
})
