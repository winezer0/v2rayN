import assert from 'node:assert/strict'
import test from 'node:test'
import { additionalMixedError, localMixedError, initialAdditionalMixedPort } from '../Src/Composables/mixedInbound.ts'
import { buildInboundSettingsBody } from '../Src/Composables/settingsPayloads.ts'
import { generateMixedUsername, generateMixedPassword } from '../Src/Composables/mixedCredentials.ts'

test('generated credentials fit both SOCKS5 and HTTP authentication and sharing', () => {
  for (let i = 0; i < 8; i++) {
    const user = generateMixedUsername(), password = generateMixedPassword()
    assert.match(user, /^user_[A-Za-z0-9_-]{12}$/)
    assert.match(password, /^[A-Za-z0-9_-]{32}$/)
    assert.equal(localMixedError({ localAuthentication: { enabled: true, user, password } }), null)
    assert.equal(additionalMixedError({ localPort: 2080, additionalMixed: { enabled: true, port: 2081, user, password } }), null)
  }
})

test('extra mixed settings have an explicit port, independent switches and write-only credentials', () => {
  const body = buildInboundSettingsBody({ localPort: 2080, allowLANConn: false, allowLocalAccess: true, secondLocalPortEnabled: true, newPort4LAN: true, user: 'old', pass: 'old-secret', mixedMigrationChoices: [],
    additionalMixed: { enabled: true, port: '2081', allowLANConn: true, allowLocalAccess: false, udpEnabled: false, authenticationEnabled: false, user: 'admin', password: '', passwordConfigured: true } })
  assert.equal(body.allowLANConn, false)
  assert.equal(body.allowLocalAccess, true)
  assert.deepEqual(body.additionalMixed, { enabled: true, port: 2081, allowLANConn: true, allowLocalAccess: false, udpEnabled: false, user: 'admin', password: null, clearPassword: false })
  for (const key of ['secondLocalPortEnabled', 'newPort4LAN', 'user', 'pass', 'mixedMigrationChoices']) assert.equal(key in body, false)
})

test('migration choices and port/authentication errors prevent saving', () => {
  const form = { localPort: 2080, additionalMixed: { enabled: true, port: 2081, authenticationEnabled: false, user: 'admin', passwordConfigured: true } }
  assert.equal(additionalMixedError(form), null)
  assert.equal(additionalMixedError(form, { mixedMigrationChoices: [{}] }), 'settings.mixedMigrationRequired')
  assert.equal(additionalMixedError({ ...form, additionalMixed: { ...form.additionalMixed, clearPassword: true } }), 'settings.mixedCredentialsRequired')
  assert.equal(additionalMixedError({ ...form, additionalMixed: { enabled: true, port: 2081, authenticationEnabled: false } }), 'settings.mixedCredentialsRequired')
  for (const port of [null, 0, 1.5, 65536]) assert.equal(additionalMixedError({ ...form, additionalMixed: { enabled: true, port } }), 'settings.mixedPortRequired')
  for (const port of [2080, 2083, 2084, 2085]) assert.equal(additionalMixedError({ ...form, additionalMixed: { enabled: true, port } }), 'settings.inboundPortConflict')
  assert.equal(additionalMixedError({ ...form, shadowsocks: { enabled: true, port: 2081 } }), 'settings.inboundPortConflict')
  assert.equal(additionalMixedError({ additionalMixed: { enabled: false } }), null)
})


test('local authentication is optional on loopback but required for network access', () => {
  assert.equal(localMixedError({ allowLANConn: false, localAuthentication: { enabled: false } }), null)
  assert.equal(localMixedError({ allowLANConn: true, localAuthentication: { enabled: false } }), 'settings.localMixedCredentialsRequired')
  assert.equal(localMixedError({ localAuthentication: { enabled: true, user: 'admin' } }), 'settings.localMixedCredentialsRequired')
  assert.equal(localMixedError({ localAuthentication: { enabled: true, user: 'admin', passwordConfigured: true } }), null)
  assert.equal(localMixedError({ allowLANConn: true, localAuthentication: { enabled: true, user: 'admin', passwordConfigured: true } }), null)
  assert.equal(localMixedError({ localAuthentication: { enabled: true, user: 'bad:name', password: 'secret' } }), 'settings.localMixedCredentialsRequired')
  const body = buildInboundSettingsBody({ localPort: 2080, localAuthentication: { enabled: true, user: 'admin', password: '', passwordConfigured: true } })
  assert.deepEqual(body.localAuthentication, { enabled: true, user: 'admin', password: null, clearPassword: false })
})

test('initial extra port suggests local plus one without replacing an existing port or wrapping', () => {
  assert.equal(initialAdditionalMixedPort(0, 2080), 2081)
  assert.equal(initialAdditionalMixedPort(undefined, 10808), 10809)
  assert.equal(initialAdditionalMixedPort(2081, 3080), 2081)
  assert.equal(initialAdditionalMixedPort(0, 65535), null)
})
