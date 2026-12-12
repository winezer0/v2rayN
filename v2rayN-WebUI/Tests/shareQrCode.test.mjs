import assert from 'node:assert/strict'
import test from 'node:test'
import jsQR from 'jsqr'
import { createShareQrCode } from '../Src/Composables/shareQrCode.ts'
import { createSourceHarness } from './helpers/loadSource.mjs'

function decode(code) {
  const scale = 5
  const width = code.size * scale
  const pixels = new Uint8ClampedArray(width * width * 4).fill(255)
  for (const match of code.path.matchAll(/M(\d+) (\d+)h1v1h-1z/g)) {
    const x = Number(match[1]), y = Number(match[2])
    for (let dy = 0; dy < scale; dy++) for (let dx = 0; dx < scale; dx++) {
      const offset = ((y * scale + dy) * width + x * scale + dx) * 4
      pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = 0
    }
  }
  return jsQR(pixels, width, width)?.data
}

test('QR SVG paths decode to the complete share link, including credentials, IPv6 and Unicode remarks', () => {
  for (const link of [
    'ss://YWVzLTI1Ni1nY206c2VjcmV0@192.168.1.20:20808#LAN',
    'ss://2022-blake3-aes-128-gcm:AAECAwQFBgcICQoLDA0ODw%3D%3D@[2001:db8::1]:20808#' + encodeURIComponent('额外 SS 入站'),
    'ss://YWVzLTI1Ni1nY206c2VjcmV0@proxy.example.com:20808#' + encodeURIComponent('多网卡测试'.repeat(30)),
  ]) {
    assert.equal(decode(createShareQrCode(link)), link)
  }
})

test('clearing or replacing a share link cannot reuse a stale QR code', () => {
  const first = createShareQrCode('ss://first')
  assert.equal(createShareQrCode(''), null)
  const second = createShareQrCode('ss://second')
  assert.notEqual(first.path, second.path)
  assert.equal(decode(second), 'ss://second')
  assert.throws(() => createShareQrCode('x'.repeat(10000)))
})

test('SS status uses transport names without repeating the long protocol name', async () => {
  const harness = createSourceHarness()
  const { useRuntime } = harness.loadSource('Src/Composables/useRuntime.ts')
  const runtime = harness.setup(() => useRuntime({}))
  const listener = { name: 'shadowsocks', protocols: ['shadowsocks', 'udp'], listenAddress: '0.0.0.0', port: 20808 }
  assert.equal(runtime.listenerDescription(listener), '· TCP/UDP · 0.0.0.0:20808')
  assert.equal(runtime.listenerDescription({ ...listener, protocols: ['shadowsocks'] }), '· TCP · 0.0.0.0:20808')
  assert.equal(runtime.listenerDescription({ ...listener, name: 'local', protocols: ['http', 'socks'] }), 'http/socks 0.0.0.0:20808')
  await harness.dispose()
})
