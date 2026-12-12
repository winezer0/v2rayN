import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import test from 'node:test'

test('session UI stays same-origin and exposes one field for each Management Key form', async () => {
  const screen = await readFile(new URL('../Src/Features/Session/SessionScreen.vue', import.meta.url), 'utf8')
  assert.doesNotMatch(screen, /BackendAddressFields|backendDraft|backendHistory|connectOther|testConnection|loginToBackend/)
  assert.doesNotMatch(screen, /setupConfirmKey|setup\.confirmKey/)
  assert.match(screen, /@submit\.prevent="actions\.login"/)
  assert.match(screen, /@click="actions\.testHealth"/)
  assert.match(screen, /state\.healthCheckPending/)
  assert.match(screen, /state\.healthCheckMessage/)
  assert.match(screen, /class="auth-actions"/)
  assert.match(screen, /@click="actions\.retryConnection"/)
  assert.match(screen, /v-model="state\.setupKey"[^>]*type="password"/)
  assert.match(screen, /v-model="state\.managementKeyDraft"[^>]*type="password"/)

  const settings = await readFile(new URL('../Src/Components/Pages/SettingsPage.vue', import.meta.url), 'utf8')
  assert.match(settings, /v-model="state\.setupKey"[^>]*type="password"/)
  assert.doesNotMatch(settings, /setupConfirmKey|setup\.confirmKey/)
})

test('the app uses only relative API requests and has no runtime Backend address configuration', async () => {
  const app = await readFile(new URL('../Src/App.vue', import.meta.url), 'utf8')
  const endpoint = await readFile(new URL('../Src/Composables/apiEndpoint.ts', import.meta.url), 'utf8')
  const html = await readFile(new URL('../index.html', import.meta.url), 'utf8')
  assert.doesNotMatch(app, /useBackend|applyBackend|testConnection|backendHistory|apiBaseUrl/)
  assert.doesNotMatch(endpoint, /normalizeApiBase|apiBaseUrl|getBase/)
  assert.match(endpoint, /return url\.pathname \+ url\.search/)
  assert.doesNotMatch(html, /webui-config/)
})
