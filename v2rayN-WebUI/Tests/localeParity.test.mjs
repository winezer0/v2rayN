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
  'zh-CN': '监听全部网络接口',
  'zh-TW': '監聽所有網路介面',
  'en-US': 'Listen on all network interfaces',
}
const localServiceAccessLabels = {
  'zh-CN': '允许访问本机服务',
  'zh-TW': '允許存取本機服務',
  'en-US': 'Allow access to services on this device',
}

// Desktop wording snapshots keep this parity check standalone, without loading ServiceLib resources.
const desktopLabelsPath = path.join(testRoot, 'fixtures/desktop-labels.json')

function createLocalizer(name, messages) {
  return createI18n({ legacy: false, locale: name, messages: { [name]: messages }, missingWarn: false, fallbackWarn: false })
}

test('Desktop-parity labels stay identical except for WebAPI-specific inbound labels', async () => {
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
    assert.equal(i18n.global.t('settings.allowLocalAccess'), localServiceAccessLabels[name], `${name}: settings.allowLocalAccess`)
  }
})
