import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
import { cp, mkdtemp, rm } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { basename, dirname, resolve } from 'node:path'
import { spawn } from 'node:child_process'
import { createServer } from 'node:net'

const executable = process.env.WEBAPI_EXECUTABLE
if (!executable) throw new Error('Set WEBAPI_EXECUTABLE to a published v2rayN.WebAPI executable.')
const publishedExecutable = resolve(executable)
const basicAuthEnabled = process.env.SINGLE_MACHINE_BASIC_AUTH !== 'false'
const { chromium } = await import(process.env.PLAYWRIGHT_MODULE || 'playwright')

async function getFreePort() {
  const server = createServer()
  await new Promise((resolveListen, reject) => {
    server.once('error', reject)
    server.listen(0, '127.0.0.1', resolveListen)
  })
  const port = server.address().port
  await new Promise((resolveClose, reject) => server.close(error => error ? reject(error) : resolveClose()))
  return port
}

async function waitForHealth(url, child, getOutput) {
  const deadline = Date.now() + 90000
  while (Date.now() < deadline) {
    if (child.spawnError) throw child.spawnError
    if (child.exitCode !== null) throw new Error('WebAPI exited with ' + child.exitCode + '.\n' + getOutput())
    try {
      const response = await fetch(url + '/api/health')
      if (response.ok) return
    } catch {}
    await new Promise(resolveWait => setTimeout(resolveWait, 500))
  }
  throw new Error('WebAPI did not become healthy within 90 seconds.\n' + getOutput())
}

const temporary = await mkdtemp(resolve(tmpdir(), 'v2rayn-local-auth-'))
const output = []
let serverProcess
let browser
try {
  const installDirectory = resolve(temporary, 'install')
  await cp(dirname(publishedExecutable), installDirectory, {
    recursive: true,
    filter: source => basename(source) !== '.env',
  })
  const executablePath = resolve(installDirectory, basename(publishedExecutable))
  const port = await getFreePort()
  const url = 'http://127.0.0.1:' + port
  const environment = { ...process.env }
  Object.assign(environment, {
    ASPNETCORE_URLS: 'http://0.0.0.0:' + port,
    V2RAYN_DATA_HOME: process.platform === 'win32' ? '' : resolve(temporary, 'data'),
    V2RAYN_LOCAL_APPLICATION_DATA_V2: '0',
    V2RAYN_WEB_API_KEY: '',
    V2RAYN_WEB_ALLOWED_ORIGINS: '',
    V2RAYN_WEB_LOCAL_AUTH_BYPASS: 'true',
    BASIC_AUTH_ENABLE: basicAuthEnabled ? 'true' : 'false',
    BASIC_AUTH_USERNAME: 'acceptance-user',
    BASIC_AUTH_PASSWORD: 'x',
    V2RAYN_WEB_AUTOSTART: 'false',
    DOTNET_BUNDLE_EXTRACT_BASE_DIR: resolve(temporary, 'dotnet-bundle'),
  })
  delete environment.ASPNETCORE_HTTP_PORTS
  delete environment.ASPNETCORE_HTTPS_PORTS
  serverProcess = spawn(executablePath, ['--foreground'], { cwd: installDirectory, env: environment, stdio: ['ignore', 'pipe', 'pipe'] })
  serverProcess.spawnError = null
  serverProcess.on('error', error => { serverProcess.spawnError = error })
  serverProcess.stdout.on('data', data => output.push(data.toString()))
  serverProcess.stderr.on('data', data => output.push(data.toString()))
  const getOutput = () => output.join('')
  await waitForHealth(url, serverProcess, getOutput)
  assert.ok(
    getOutput().includes('listeners were rebound from [http://0.0.0.0:' + port + '] to [http://127.0.0.1:' + port + ']'),
    'local passwordless sign-in rebinds a wildcard listener to IPv4 loopback',
  )
  assert.ok(
    getOutput().includes('WebAPI listening on http://127.0.0.1:' + port),
    'startup reports the actual IPv4 loopback listener',
  )

  const forwardedHeaders = { 'X-Forwarded-For': '198.51.100.24' }
  const basicHeader = 'Basic ' + Buffer.from('acceptance-user:x').toString('base64')
  if (basicAuthEnabled) {
    const unauthenticatedUi = await fetch(url + '/', { headers: forwardedHeaders, redirect: 'manual' })
    assert.equal(unauthenticatedUi.status, 401, 'remote UI navigation requires the outer Basic gate')
    assert.match(unauthenticatedUi.headers.get('www-authenticate') || '', /^Basic /i, 'the UI response requests HTTP Basic authentication')
    const unauthenticatedLocalUi = await fetch(url + '/', { redirect: 'manual' })
    assert.equal(unauthenticatedLocalUi.status, 401, 'loopback UI navigation also requires Basic credentials when the gate is enabled')
    assert.match(unauthenticatedLocalUi.headers.get('www-authenticate') || '', /^Basic /i, 'loopback UI receives the same HTTP Basic challenge')
    const unauthenticatedLocalApi = await fetch(url + '/api/setup/status')
    assert.equal(unauthenticatedLocalApi.status, 401, 'loopback API requests also require the Basic gate')
    const authenticatedUi = await fetch(url + '/', { headers: { ...forwardedHeaders, Authorization: basicHeader }, redirect: 'manual' })
    assert.equal(authenticatedUi.status, 200, 'valid Basic credentials unlock the bundled UI')
    const unauthenticatedApi = await fetch(url + '/api/setup/status', { headers: forwardedHeaders })
    assert.equal(unauthenticatedApi.status, 401, 'remote API requests require the outer Basic gate')
    const authenticatedApi = await fetch(url + '/api/setup/status', { headers: { ...forwardedHeaders, Authorization: basicHeader } })
    assert.equal(authenticatedApi.status, 200, 'valid Basic credentials unlock the remote API')
  } else {
    const localUi = await fetch(url + '/', { redirect: 'manual' })
    assert.equal(localUi.status, 200, 'disabling Basic Auth lets the local WebUI load without a challenge')
    const localApi = await fetch(url + '/api/setup/status')
    assert.equal(localApi.status, 200, 'disabling Basic Auth lets local-session setup proceed')
    assert.equal(localUi.headers.get('www-authenticate'), null, 'no Basic challenge is sent when the gate is disabled')
  }
  const publicHealth = await fetch(url + '/api/health', { headers: forwardedHeaders })
  assert.equal(publicHealth.status, 200, 'health probes remain available without Basic credentials')

  const launchOptions = { headless: true }
  if (process.env.CHROME_EXECUTABLE) launchOptions.executablePath = resolve(process.env.CHROME_EXECUTABLE)
  browser = await chromium.launch(launchOptions)
  const context = await browser.newContext(basicAuthEnabled ? {
    httpCredentials: { username: 'acceptance-user', password: 'x', origin: url },
  } : {})
  await context.addInitScript(() => {
    localStorage.setItem('v2rayn-web-locale', 'en-US')
    localStorage.setItem('v2rayn-api-endpoint', 'https://old-backend.invalid')
    localStorage.setItem('v2rayn-api-endpoint-history', '[\"https://old-backend.invalid\"]')
    localStorage.setItem('v2rayn-web-token', 'old-unscoped-token')
    localStorage.setItem('v2rayn-api-session:' + encodeURIComponent('https://old-backend.invalid'), 'old-host-token')
  })
  const page = await context.newPage()
  const apiRequests = []
  page.on('request', request => {
    const requestUrl = new URL(request.url())
    if (requestUrl.pathname.startsWith('/api/')) {
      apiRequests.push({
        url: requestUrl.href,
        path: requestUrl.pathname,
        method: request.method(),
        type: request.resourceType(),
        headers: request.headers(),
        body: request.postData() ? request.postDataJSON() : null,
      })
    }
  })

  const sseTicketRequest = page.waitForRequest(request => {
    const requestUrl = new URL(request.url())
    return requestUrl.pathname === '/api/auth/sse-ticket' && request.method() === 'POST'
  }, { timeout: 30000 })
  const eventStreamRequest = page.waitForRequest(request => {
    const requestUrl = new URL(request.url())
    return requestUrl.pathname === '/api/events' && request.resourceType() === 'eventsource'
  }, { timeout: 30000 })
  const uiResponse = await page.goto(url + '/', { waitUntil: 'domcontentloaded' })
  if (basicAuthEnabled) {
    assert.equal(uiResponse.status(), 200, 'the browser completes the Basic challenge and loads the UI')
  }
  await page.locator('.main-nav').waitFor({ state: 'visible', timeout: 30000 })
  await page.waitForFunction(() => document.querySelector('.auth-mode-tag')?.textContent.includes('Local sign-in'))
  await Promise.all([sseTicketRequest, eventStreamRequest])
  assert.ok(apiRequests.some(request => request.path === '/api/auth/local-session' && request.method === 'POST'), 'the browser issued a session through local passwordless sign-in')
  assert.ok(apiRequests.some(request => request.path === '/api/status'), 'authenticated REST calls work')
  const authenticatedStatusRequests = apiRequests.filter(request => request.path === '/api/status' && request.headers['x-session-token'])
  assert.ok(authenticatedStatusRequests.length, 'WebUI REST requests carry the separate session header')
  assert.ok(
    authenticatedStatusRequests.some(request => !request.headers.authorization),
    'the WebUI leaves Authorization to browser-managed Basic authentication',
  )
  assert.ok(apiRequests.some(request => request.path === '/api/auth/sse-ticket' && request.method === 'POST'), 'SSE ticket issuance works')
  assert.ok(apiRequests.some(request => request.path === '/api/events' && request.type === 'eventsource'), 'the event stream connects')
  assert.ok(apiRequests.every(request => new URL(request.url).origin === url), 'all API calls stay on the UI origin')

  const currentSessionKey = 'v2rayn-api-session:' + encodeURIComponent(url)
  const migratedStorage = await page.evaluate(() => Object.fromEntries(Object.entries(localStorage)))
  assert.equal(migratedStorage['v2rayn-api-endpoint'], undefined)
  assert.equal(migratedStorage['v2rayn-api-endpoint-history'], undefined)
  assert.equal(migratedStorage['v2rayn-web-token'], undefined)
  assert.equal(migratedStorage['v2rayn-api-session:' + encodeURIComponent('https://old-backend.invalid')], undefined)
  assert.ok(migratedStorage[currentSessionKey], 'the current-origin session is stored')

  await page.getByRole('button', { name: 'Sign out' }).click()
  await page.locator('.auth-extra').waitFor({ state: 'visible' })
  await page.waitForTimeout(300)
  assert.equal(apiRequests.filter(request => request.path === '/api/auth/local-session').length, 1, 'logout does not silently reconnect')
  await page.getByRole('button', { name: 'Reconnect' }).click()
  await page.locator('.main-nav').waitFor({ state: 'visible' })
  await page.waitForFunction(() => document.querySelector('.auth-mode-tag')?.textContent.includes('Local sign-in'))
  assert.equal(apiRequests.filter(request => request.path === '/api/auth/local-session').length, 2, 'manual reconnect creates a new local session')

  await page.getByRole('button', { name: 'Sign out' }).click()
  const extra = page.locator('.auth-extra')
  await extra.waitFor({ state: 'visible' })
  await extra.locator('summary').click()
  const setupForm = extra.locator('.auth-extra-content')
  const keyInput = setupForm.locator('input[type=\"password\"]')
  assert.equal(await keyInput.count(), 1, 'Management Key setup presents exactly one input')
  const managementKey = 'browser-acceptance-' + randomUUID()
  const setupRequest = page.waitForRequest(request => {
    const requestUrl = new URL(request.url())
    return requestUrl.pathname === '/api/setup' && request.method() === 'POST'
  })
  await keyInput.fill(managementKey)
  await setupForm.locator('button[type=\"submit\"]').click()
  const setupCall = await setupRequest
  assert.deepEqual(setupCall.postDataJSON(), { key: managementKey, confirmKey: managementKey }, 'the UI supplies the API confirmation value from its single key field')
  await page.locator('.main-nav').waitFor({ state: 'visible' })
  assert.ok(apiRequests.some(request => request.path === '/api/setup' && request.method === 'POST'))
  assert.equal(await page.evaluate(key => Object.values(localStorage).some(value => value.includes(key)), managementKey), false, 'the Management Key is not saved in browser storage')

  await page.getByRole('button', { name: 'Sign out' }).click()
  const managementKeyDetails = page.locator('.auth-extra')
  await managementKeyDetails.waitFor({ state: 'visible' })
  await managementKeyDetails.locator('summary').click()
  const keyLoginForm = managementKeyDetails.locator('.auth-extra-content')
  const managementInput = keyLoginForm.locator('input[type="password"]')
  const actionRow = keyLoginForm.locator('.auth-actions')
  assert.equal(await managementInput.count(), 1, 'management-key login keeps one key input')
  const inputBounds = await managementInput.boundingBox()
  const actionBounds = await actionRow.boundingBox()
  assert.ok(inputBounds && actionBounds && inputBounds.y + inputBounds.height <= actionBounds.y, 'login and test actions render below the key input')
  const actionButtons = await actionRow.locator('button').evaluateAll(buttons => buttons.map(button => button.getBoundingClientRect().top))
  assert.equal(actionButtons.length, 2, 'the action row contains login and test')
  assert.ok(Math.abs(actionButtons[0] - actionButtons[1]) < 1, 'login and test buttons share one row')
  const healthResponse = page.waitForResponse(response => new URL(response.url()).pathname === '/api/health' && response.request().method() === 'GET')
  await keyLoginForm.getByRole('button', { name: 'Test' }).click()
  assert.equal((await healthResponse).status(), 200, 'the health button checks the current same-origin service')
  await page.getByRole('status').filter({ hasText: 'Health check passed' }).waitFor({ state: 'visible' })
  assert.ok(apiRequests.some(request => request.path === '/api/health' && request.method === 'GET'))

  await context.close()
  console.log(`Single-machine browser acceptance passed (Basic Auth ${basicAuthEnabled ? 'enabled' : 'disabled'}): local login, session header, REST, SSE, legacy storage cleanup, explicit logout/reconnect, one-field key setup, and the connection-page health check.`)
} catch (error) {
  throw new Error(error.stack + '\nWebAPI output:\n' + output.join(''))
} finally {
  await browser?.close().catch(() => {})
  if (serverProcess && serverProcess.exitCode === null) {
    serverProcess.kill('SIGTERM')
    await new Promise(resolveExit => {
      const timeout = setTimeout(resolveExit, 5000)
      serverProcess.once('exit', () => {
        clearTimeout(timeout)
        resolveExit()
      })
    })
    if (serverProcess.exitCode === null) serverProcess.kill('SIGKILL')
  }
  await rm(temporary, { recursive: true, force: true })
}
