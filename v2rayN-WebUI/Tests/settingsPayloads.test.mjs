import assert from 'node:assert/strict'
import test from 'node:test'
import {
  buildInboundSettingsBody,
  buildSettingsApplyBody,
  buildSpeedSettingsBody,
  nullableNumber,
  normalizeNullableNumbers,
} from '../Src/Composables/settingsPayloads.ts'

test('inbound payload keeps Shadowsocks secrets write-only and preserves an explicitly empty port', () => {
  const body = buildInboundSettingsBody({
    localPort: '10808',
    destOverride: ['http'],
    allowLANConn: false,
    allowLocalAccess: true,
    shadowsocks: {
      enabled: true,
      port: '',
      allowLANConn: true,
      allowLocalAccess: false,
      udpEnabled: true,
      method: 'aes-256-gcm',
      password: '',
      passwordConfigured: true,
      clearPassword: false,
    },
  })

  assert.equal(body.localPort, 10808)
  assert.equal(body.allowLANConn, false)
  assert.equal(body.allowLocalAccess, true)
  assert.deepEqual(body.shadowsocks, {
    enabled: true,
    port: null,
    allowLANConn: true,
    allowLocalAccess: false,
    udpEnabled: true,
    method: 'aes-256-gcm',
    password: null,
    clearPassword: false,
  })
})

test('inbound payload sends new passwords and explicit clear requests', () => {
  const replaced = buildInboundSettingsBody({
    localPort: 10808,
    shadowsocks: { enabled: true, port: '8389', allowLANConn: true, allowLocalAccess: true, udpEnabled: false, method: 'chacha20-ietf-poly1305', password: 'new secret' },
  })
  assert.equal(replaced.shadowsocks.password, 'new secret')
  assert.equal(replaced.shadowsocks.port, 8389)
  assert.equal(replaced.shadowsocks.allowLANConn, true)
  assert.equal(replaced.shadowsocks.allowLocalAccess, true)

  const cleared = buildInboundSettingsBody({
    localPort: 10808,
    shadowsocks: { enabled: false, port: null, allowLANConn: false, udpEnabled: false, method: 'aes-256-gcm', clearPassword: true },
  })
  assert.equal(cleared.shadowsocks.clearPassword, true)
  assert.equal(cleared.shadowsocks.password, null)
  assert.equal(cleared.shadowsocks.allowLANConn, false)
})

test('inbound payload includes VMess listener settings without a client UUID', () => {
  const body = buildInboundSettingsBody({
    localPort: 10808,
    vmess: { enabled: true, port: '20809', allowLANConn: true, allowLocalAccess: false, clientIdConfigured: true },
  })

  assert.deepEqual(body.vmess, {
    enabled: true,
    port: 20809,
    allowLANConn: true,
    allowLocalAccess: false,
  })
  assert.equal(JSON.stringify(body).includes('clientIdConfigured'), false)
})

test('nullableNumber preserves null and empty values as null', () => {
  assert.equal(nullableNumber(null), null)
  assert.equal(nullableNumber(undefined), null)
  assert.equal(nullableNumber(''), null)
  assert.equal(nullableNumber('   '), null)
})

test('nullableNumber accepts valid numbers and does not coerce zero to null', () => {
  assert.equal(nullableNumber(25), 25)
  assert.equal(nullableNumber('25'), 25)
  assert.equal(nullableNumber(0), 0)
  assert.equal(nullableNumber('0'), 0)
})

test('nullableNumber rejects invalid and non-finite values', () => {
  for (const value of ['invalid', Number.NaN, Number.POSITIVE_INFINITY, true, {}]) {
    assert.throws(() => nullableNumber(value), TypeError)
  }
})

test('nullable protocol and transport numeric fields preserve empty/null and real zero', () => {
  assert.deepEqual(
    normalizeNullableNumbers(
      { upMbps: null, downMbps: '', wgMtu: 0, insecureConcurrency: '8' },
      ['upMbps', 'downMbps', 'wgMtu', 'insecureConcurrency'],
    ),
    { upMbps: null, downMbps: null, wgMtu: 0, insecureConcurrency: 8 },
  )
  assert.deepEqual(normalizeNullableNumbers({ kcpMtu: undefined }, ['kcpMtu']), { kcpMtu: null })
  assert.throws(() => normalizeNullableNumbers({ kcpMtu: 'invalid' }, ['kcpMtu']), TypeError)
})

test('speed-test save matches Desktop editor fields and does not add non-Desktop settings', () => {
  const unchanged = {
    speedTestTimeout: 10000,
    mixedConcurrencyCount: 4,
    speedTestUrl: 'https://speed.example/file',
    speedPingTestUrl: 'https://ping.example/check',
    ipapiUrl: '',
    udpTestTarget: '',
  }
  assert.deepEqual(buildSpeedSettingsBody(unchanged), unchanged)
  const withLegacyExtras = buildSpeedSettingsBody({ ...unchanged, speedTestPageSize: 20, speedTestDelayInterval: 0 })
  assert.equal('speedTestPageSize' in withLegacyExtras, false)
  assert.equal('speedTestDelayInterval' in withLegacyExtras, false)
  assert.throws(() => buildSpeedSettingsBody({ ...unchanged, speedTestTimeout: 'invalid' }), TypeError)
})

test('atomic settings apply carries all sections and preserves nullable fields', () => {
  const body = buildSettingsApplyBody({
    inbound: { localPort: '10808', destOverride: ['http'] },
    core: { mux4RayConcurrency: null, mux4RayXudpConcurrency: '', fragmentLengthsText: '', fragmentDelaysText: '' },
    app: { geoAutoUpdateInterval: 0 },
    speed: { speedTestTimeout: 10000, mixedConcurrencyCount: 4, speedTestUrl: 'https://speed.example/file' },
    coreTypes: [{ configType: 0, coreType: 'Xray' }],
    routing: { domainStrategy: 'AsIs', domainStrategy4Singbox: 'prefer_ipv4' },
  })

  assert.equal(body.inbound.localPort, 10808)
  assert.equal(body.speedTest.speedTestUrl, 'https://speed.example/file')
  assert.equal(body.core.mux4RayConcurrency, null)
  assert.deepEqual(body.coreTypes, [{ configType: 0, coreType: 'Xray' }])
  assert.equal(body.domainStrategy, 'AsIs')
})
