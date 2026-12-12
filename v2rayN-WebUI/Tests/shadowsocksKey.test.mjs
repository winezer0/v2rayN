import assert from 'node:assert/strict'
import test from 'node:test'
import { generateShadowsocksKey, shadowsocksPasswordError } from '../Src/Composables/shadowsocksKey.ts'
import { createSourceHarness } from './helpers/loadSource.mjs'

for (const [method, length] of [
  ['aes-128-gcm', 32], ['aes-256-gcm', 32], ['chacha20-ietf-poly1305', 32],
  ['2022-blake3-aes-128-gcm', 16], ['2022-blake3-aes-256-gcm', 32],
  ['2022-blake3-chacha20-poly1305', 32],
]) {
  test(`${method} generates independent, correctly sized Base64 credentials`, () => {
    const key = generateShadowsocksKey(method)
    const decoded = Buffer.from(key, 'base64')
    assert.equal(decoded.length, length)
    assert.equal(decoded.toString('base64'), key)
    assert.notEqual(key, generateShadowsocksKey(method))
  })
}

test('unsupported methods cannot silently generate an incompatible key', () => {
  assert.throws(() => generateShadowsocksKey('none'), /Unsupported/)
})

test('changing the algorithm retains the draft key and reports incompatible lengths until manually regenerated', () => {
  const draft = { enabled: true, method: '2022-blake3-aes-128-gcm', password: generateShadowsocksKey('2022-blake3-aes-128-gcm') }
  const original = draft.password
  assert.equal(shadowsocksPasswordError(draft), '')
  draft.method = '2022-blake3-aes-256-gcm'
  assert.equal(shadowsocksPasswordError(draft), 'settings.invalidShadowsocksPassword')
  assert.equal(draft.password, original)
  draft.password = generateShadowsocksKey(draft.method)
  assert.equal(shadowsocksPasswordError(draft), '')
  draft.method = '2022-blake3-chacha20-poly1305'
  assert.equal(shadowsocksPasswordError(draft), '')
  assert.equal(shadowsocksPasswordError({ ...draft, password: draft.password + '\n' }), 'settings.invalidShadowsocksPassword')
})

test('retained credentials use backend compatibility metadata without exposing or replacing the saved password', () => {
  const saved = { passwordConfigured: true, method: 'aes-256-gcm', passwordCompatibleMethods: ['aes-256-gcm', '2022-blake3-aes-128-gcm'] }
  const draft = { enabled: true, method: '2022-blake3-aes-128-gcm', password: '' }
  assert.equal(shadowsocksPasswordError(draft, saved), '')
  draft.method = '2022-blake3-aes-256-gcm'
  assert.equal(shadowsocksPasswordError(draft, saved), 'settings.invalidShadowsocksPassword')
  assert.equal(shadowsocksPasswordError({ ...draft, enabled: false }, saved), '')
  assert.equal(shadowsocksPasswordError({ ...draft, clearPassword: true }, saved), 'settings.shadowsocksPasswordRequired')
  assert.equal(shadowsocksPasswordError({ enabled: true, method: saved.method }, { ...saved, passwordCompatibleMethods: undefined }), '')
})

test('both save paths block incompatible keys before sending a request', async () => {
  const harness = createSourceHarness()
  const { useSettings } = harness.loadSource('Src/Composables/useSettings.ts')
  let requests = 0
  const errors = []
  const model = harness.setup(() => useSettings({
    t: key => key, showNotice() {}, showError: e => errors.push(e.message),
    request: async () => { requests++; return { success: true } },
    data: async () => ({}), loadStatus: async () => {},
    coreTypes: harness.vue.ref([]), runtimeStatus: harness.vue.ref(null),
    routingForm: harness.vue.ref({}), routingOptions: harness.vue.ref({}),
  }))
  model.inboundForm.value = { shadowsocks: { enabled: true, method: '2022-blake3-aes-128-gcm', password: 'old-password' } }
  await model.settingsPageActions.saveInbound()
  await model.settingsPageActions.saveAllSettings()
  assert.equal(requests, 0)
  assert.deepEqual(errors, ['settings.invalidShadowsocksPassword', 'settings.invalidShadowsocksPassword'])
  assert.equal(model.settingsPageState.saving, false)
  await harness.dispose()
})
