const assert = require('node:assert/strict')
const { randomUUID } = require('node:crypto')
const fs = require('node:fs')
const https = require('node:https')
const path = require('node:path')
const { test } = require('node:test')

const storefront = 'qa.freshmooz.com'
const admin = 'qa-admin.freshmooz.com'
const api = 'qa-api.smartsofto.com'
const port = Number(process.env.FRESHMOOZ_QA_TUNNEL_PORT)
assert(Number.isInteger(port) && port > 1024 && port < 65536, 'Use the authorized local QA tunnel')
const evidence = path.resolve('.artifacts/v1-qa/screenshots')
const fixtureEmail = 'v1-qa-' + randomUUID() + '@example.invalid'
const fixturePassword = 'Qa!7-' + randomUUID()
let fixtureSession

async function request(route, { method = 'GET', body, authorization, origin } = {}) {
  assert(route.startsWith('/api/') || route === '/health/ready')
  return new Promise((resolve, reject) => {
    const req = https.request({
      hostname: '127.0.0.1', port, servername: api, path: route, method,
      headers: {
        Host: api,
        ...(body ? { 'Content-Type': 'application/json' } : {}),
        ...(authorization ? { Authorization: 'Bearer ' + authorization } : {}),
        ...(origin ? { Origin: origin } : {}),
      },
    }, res => {
      let data = ''
      res.setEncoding('utf8')
      res.on('data', chunk => { data += chunk })
      res.on('error', reject)
      res.on('end', () => {
        let value
        try { value = JSON.parse(data) } catch {}
        resolve({ status: res.statusCode, headers: res.headers, value })
      })
    })
    req.on('error', reject)
    req.setTimeout(12000, () => req.destroy(new Error('QA request timed out')))
    req.end(body ? JSON.stringify(body) : undefined)
  })
}

test('Hosted API readiness, public catalogue, PIN boundaries and anonymous access', async () => {
  assert.equal((await request('/health/ready')).status, 200)
  assert.equal((await request('/api/storefront/categories')).status, 200)
  for (const [pin, status, serviceable] of [['122001', 200, true], ['999999', 200, false], ['12345', 400, false]]) {
    const result = await request('/api/delivery/serviceability?pin=' + pin)
    assert.equal(result.status, status)
    assert.equal(result.value.serviceable, serviceable)
  }
  assert.equal((await request('/api/Orders')).status, 401)
  assert.equal((await request('/api/checkout/razorpay/recovery')).status, 401)
  const accepted = await request('/api/storefront/categories', { origin: 'https://' + storefront })
  const rejected = await request('/api/storefront/categories', { origin: 'https://example.invalid' })
  assert.equal(accepted.headers['access-control-allow-origin'], 'https://' + storefront)
  assert.equal(rejected.headers['access-control-allow-origin'], undefined)
})

test('Public quote for a fictional QA pack reconciles independently', async () => {
  const result = await request('/api/Products')
  assert.equal(result.status, 200)
  const fixture = result.value.find(item => (item.sku ?? item.SKU) === 'QA-SAMPLE')
  assert.ok(fixture, 'QA-SAMPLE must be independently seeded')
  const quote = await request('/api/Orders/price', {
    method: 'POST', body: { items: [{ productId: fixture.id, quantity: 2 }], deliveryPin: '122001' },
  })
  assert.equal(quote.status, 200)
  assert.equal(quote.value.subtotal, 20)
  assert.equal(quote.value.discountTotal, 0)
  assert.equal(quote.value.taxes, 0)
  assert.equal(quote.value.total, 20)
  assert.equal(quote.value.items[0].lineTotal, 20)
})

test('A fictional bulk enquiry returns the same reference on retry', async () => {
  const body = {
    requestId: randomUUID(), category: 12, email: fixtureEmail,
    description: 'Fictional V1 QA bulk enquiry. No follow-up required.',
    bulk: { contact: 'QA Fixture', business: 'Fictional QA business', phone: '9000000013',
      quantities: 'Two QA sample packs', location: 'Gurugram QA fixture' },
  }
  const submit = () => request('/api/support/enquiries', { method: 'POST', body })
  const initial = await submit()
  assert.equal(initial.status, 200)
  assert.match(initial.value.reference, /^FM-SUP-\d{6,}$/)
  const retry = await submit()
  assert.equal(retry.status, 200)
  assert.equal(retry.value.id, initial.value.id)
  assert.equal(retry.value.reference, initial.value.reference)
})

function registerFixture() {
  fixtureSession ??= (async () => {
    assert.equal((await request('/api/auth/customer/register', {
      method: 'POST', body: { email: fixtureEmail, password: fixturePassword,
        confirmPassword: fixturePassword, firstName: 'QA', lastName: 'Fixture' },
    })).status, 200)
    const session = await request('/api/auth/customer/login', {
      method: 'POST', body: { email: fixtureEmail, password: fixturePassword },
    })
    assert.equal(session.status, 200)
    const token = session.value?.token ?? session.value?.accessToken
    assert(typeof token === 'string' && token.length > 0, 'Expected a fictional QA session')
    return token
  })()
  return fixtureSession
}

test('New fictional customer sees only owned orders and is denied staff access', async () => {
  const evidenceOrderId = Number(process.env.FRESHMOOZ_QA_EVIDENCE_ORDER_ID)
  assert(Number.isInteger(evidenceOrderId) && evidenceOrderId > 0, 'Use the verified fictional O0001 identity')
  const authorization = { authorization: await registerFixture() }
  const orders = await request('/api/Orders', authorization)
  assert.equal(orders.status, 200)
  assert(Array.isArray(orders.value), 'Expected an order list')
  assert.equal(orders.value.length, 0, 'The fresh account must have no orders')
  assert.equal((await request('/api/Orders/' + evidenceOrderId, authorization)).status, 404)
  assert.equal((await request('/api/Orders/' + evidenceOrderId + '/invoice/pdf', authorization)).status, 404)
  assert.equal((await request('/api/admin/payment-exceptions', authorization)).status, 403)
  assert.equal((await request('/api/Clients/me', {
    ...authorization, method: 'POST', body: { name: 'QA Fixture', email: fixtureEmail },
  })).status, 200)
  for (const [label, phone] of [['QA Address A', '9000000011'], ['QA Address B', '9000000012']]) {
    const added = await request('/api/Clients/addresses', {
      ...authorization, method: 'POST',
      body: { label, phone, addressLine1: 'Fictional QA address', city: 'Gurugram',
        state: 'Haryana', postalCode: '122001', country: 'India' },
    })
    assert.equal(added.status, 200)
  }
  const addresses = await request('/api/Clients/addresses', authorization)
  assert.equal(addresses.status, 200)
  assert.deepEqual(addresses.value.map(address => address.phone).sort(), ['9000000011', '9000000012'])
})

async function launchBrowser() {
  const { chromium } = require(path.resolve(process.env.FRESHMOOZ_QA_PLAYWRIGHT))
  return chromium.launch({
    executablePath: process.env.FRESHMOOZ_QA_CHROME,
    // The three TLS names share a certificate. Keep each redirected QA connection on the tunnel.
    args: ['--no-proxy-server', '--disable-http2', '--disable-quic', '--host-resolver-rules=' + [storefront, admin, api].map(
      host => 'MAP ' + host + ':443 127.0.0.1:' + port).join(', ')],
  })
}

test('Hosted storefront and admin render on desktop and mobile', async t => {
  const browser = await launchBrowser()
  t.after(() => browser.close())
  fs.mkdirSync(evidence, { recursive: true })
  for (const viewport of [{ name: 'desktop', width: 1440, height: 900 }, { name: 'mobile', width: 390, height: 844 }]) {
    const page = await browser.newPage({ viewport })
    for (const [host, route, name] of [
      [storefront, '/', 'home'], [storefront, '/products', 'catalogue'],
      [storefront, '/cart', 'cart'], [storefront, '/bulk-orders', 'bulk'],
      [storefront, '/shipping-and-delivery-policy', 'shipping'],
      [storefront, '/privacy-policy', 'privacy'], [storefront, '/terms-and-conditions', 'terms'],
      [storefront, '/cancellation-and-refund-policy', 'cancellation'],
      [admin, '/login', 'admin-sign-in'],
    ]) {
      const response = await page.goto('https://' + host + route, { waitUntil: 'domcontentloaded' })
      assert.equal(response.status(), 200, name)
      assert.equal(new URL(page.url()).hostname, host)
      await page.locator('h1').first().waitFor({ state: 'visible', timeout: 10000 })
      const dimensions = await page.evaluate(() => [document.documentElement.scrollWidth, innerWidth])
      assert(dimensions[0] <= dimensions[1] + 1, name + ' overflows at ' + viewport.name)
      await page.screenshot({ path: path.join(evidence, viewport.name + '-' + name + '.png') })
    }
    await page.close()
  }
  await registerFixture()
  const page = await browser.newPage({ viewport: { width: 390, height: 844 } })
  await page.goto('https://' + storefront + '/login', { waitUntil: 'domcontentloaded' })
  await page.getByLabel('Email address').fill(fixtureEmail)
  await page.getByLabel('Password', { exact: true }).fill(fixturePassword)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await page.waitForURL(url => url.pathname !== '/login', { timeout: 10000 })
  await page.goto('https://' + storefront + '/orders', { waitUntil: 'domcontentloaded' })
  await page.getByRole('heading', { name: /orders/i }).first().waitFor({ timeout: 10000 })
  await page.screenshot({ path: path.join(evidence, 'mobile-fictional-orders.png') })
  await page.close()
})

test('Hosted mobile cart keeps a changed quantity through reload and supports removal', async t => {
  const products = await request('/api/Products')
  assert.equal(products.status, 200)
  const fixture = products.value.find(item => (item.sku ?? item.SKU) === 'QA-SAMPLE')
  assert(fixture, 'QA catalogue fixture required')
  const browser = await launchBrowser()
  t.after(() => browser.close())
  fs.mkdirSync(evidence, { recursive: true })
  const page = await browser.newPage({ viewport: { width: 390, height: 844 } })
  const detail = await page.goto('https://' + storefront + '/product/' + fixture.id)
  assert.equal(detail.status(), 200)
  await page.getByRole('button', { name: /^Add to cart/i }).first().click({ timeout: 12000 })
  await page.goto('https://' + storefront + '/cart')
  const quantity = page.getByRole('group', { name: /quantity for/i })
  await quantity.waitFor()
  assert.match(await quantity.innerText(), /1/)
  assert.equal(await quantity.getByRole('button', { name: /decrease quantity/i }).isDisabled(), true)
  await quantity.getByRole('button', { name: /increase quantity/i }).click()
  await page.reload()
  await quantity.waitFor()
  assert.match(await quantity.innerText(), /2/)
  await page.getByText(fixture.name, { exact: true }).first().waitFor({ timeout: 10000 })
  await page.screenshot({ path: path.join(evidence, 'mobile-cart-two-units.png') })
  await page.getByRole('button', { name: /^remove /i }).click()
  await page.getByRole('link', { name: 'Explore products' }).waitFor()
})
