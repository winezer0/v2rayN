import assert from 'node:assert/strict'
import test from 'node:test'
import { readFile } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import path from 'node:path'
import { createI18n } from 'vue-i18n'

const testRoot = path.dirname(fileURLToPath(import.meta.url))
const localeRoot = path.resolve(testRoot, '../Src/Locales')
const localeNames = ['zh-CN', 'zh-TW', 'en-US']
const inboundNetworkLabels = {
  'zh-CN': '允许任意网络来源接入（监听所有网卡，需入站认证）',
  'zh-TW': '允許任意網路來源接入（監聽所有網卡，需入站認證）',
  'en-US': 'Allow connections from any network (all interfaces; inbound authentication required)',
}

// Desktop wording snapshots keep this parity check standalone, without loading ServiceLib resources.
const desktopLabelsPath = path.join(testRoot, 'fixtures/desktop-labels.json')

function createLocalizer(name, messages) {
  return createI18n({ legacy: false, locale: name, messages: { [name]: messages }, missingWarn: false, fallbackWarn: false })
}

test('Desktop-parity labels stay identical except for the WebAPI-specific inbound network policy', async () => {
  const desktopLabels = JSON.parse(await readFile(desktopLabelsPath, 'utf8'))
  for (const name of localeNames) {
    const messages = JSON.parse(await readFile(path.join(localeRoot, `${name}.json`), 'utf8'))
    const i18n = createLocalizer(name, messages)
    for (const [keyPath, expected] of Object.entries(desktopLabels[name])) {
      if (keyPath === 'settings.allowLan') {
        assert.equal(i18n.global.t(keyPath), inboundNetworkLabels[name], `${name}: ${keyPath}`)
        continue
      }
      // Compare rendered messages so escaped literals match the Desktop wording snapshots.
      assert.equal(i18n.global.t(keyPath), expected, `${name}: ${keyPath}`)
    }
  }
})
