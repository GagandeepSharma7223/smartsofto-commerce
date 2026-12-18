const assert = require('node:assert/strict')
const test = require('node:test')
const { readFileSync } = require('node:fs')
const { runInNewContext } = require('node:vm')
const ts = require('typescript')

function load(name, globals = {}) {
  const source = readFileSync(`${__dirname}/${name}.ts`, 'utf8')
  const exports = {}
  runInNewContext(ts.transpileModule(source, {
    compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020 }
  }).outputText, { exports, ...globals })
  return exports
}

test('order progress keeps historical states and separates confirmation from payment', () => {
  const { fulfillmentProgress } = load('order-fulfillment')
  const active = (status, invoiceStatus) => fulfillmentProgress(status, invoiceStatus).steps.find(step => step.current)?.label
  assert.equal(active(1, 2), 'Confirmed')
  assert.equal(active(1, 1), 'Pending')
  assert.equal(active(4, 2), 'Preparing')
  assert.equal(active(5, 2), 'Out for Delivery')
  assert.equal(active(2, 1), 'Delivered')
  assert.equal(fulfillmentProgress(3, 2).cancelled, true)
  assert.equal(active(99, 2), undefined)
})

test('delivery phones normalize saved and overridden Indian mobile numbers', () => {
  const { normalizeDeliveryPhone } = load('delivery-phone')
  assert.equal(normalizeDeliveryPhone('(+91) 98765-43210'), '9876543210')
  assert.equal(normalizeDeliveryPhone('09123456789'), '9123456789')
  assert.equal(normalizeDeliveryPhone('919123456789'), '9123456789')
  for (const value of ['', '1234567890', '+44 9876543210', '9876543210x', '९८७६५४३२१०']) {
    assert.equal(normalizeDeliveryPhone(value), undefined)
  }
})

test('support requests require account authorization and keep guest enquiries anonymous', async () => {
  let token = null
  let responseStatus = 200
  const calls = []
  const { support, reference } = load('support', {
    require: name => name === './auth' ? { getToken: () => token } : { resolveUrl: path => 'https://fixture.invalid' + path },
    fetch: async (url, init) => {
      calls.push({ url, init })
      return { status: responseStatus, ok: responseStatus < 400, json: async () => ({ id: 42 }) }
    }
  })
  await assert.rejects(support('/tickets/42'), /Sign in/)
  assert.equal(calls.length, 0)
  token = 'fictional-token'
  await support('/tickets/42')
  assert.equal(calls[0].init.headers.Authorization, 'Bearer fictional-token')
  assert.equal(calls[0].init.cache, 'no-store')
  await support('/enquiries', { requestId: 'fictional-operation' }, true)
  assert.equal(calls[1].init.headers.Authorization, undefined)
  assert.equal(JSON.parse(calls[1].init.body).requestId, 'fictional-operation')
  responseStatus = 429
  await assert.rejects(support('/enquiries', {}, true), /Too many requests/)
  assert.equal(reference(42), 'FM-SUP-000042')
})

test('checkout eligibility follows the current backend delivery and coupon quote', () => {
  const { checkoutEligibility } = load('delivery')
  assert.equal(checkoutEligibility(null), 'unpriced')
  assert.equal(checkoutEligibility({}), 'address')
  assert.equal(checkoutEligibility({ delivery: { canCheckout: false } }), 'delivery')
  assert.equal(checkoutEligibility({ delivery: { canCheckout: true } }, 'EXPIRED'), 'coupon')
  assert.equal(checkoutEligibility({
    delivery: { canCheckout: true },
    promotion: { applied: true }
  }, 'SAVE'), 'ready')
})

test('cart and checkout reject stale, incomplete or invalid price quotes', () => {
  const { matchesCartQuote } = load('cart')
  const cart = [{ id: '10', qty: 2 }]
  const line = { productId: 10, quantity: 2, unitPrice: 12, lineTotal: 24 }
  const quote = { items: [line], subtotal: 24, total: 24 }
  assert.equal(matchesCartQuote(cart, quote), true)
  assert.equal(matchesCartQuote([{ id: '10', qty: 1 }], quote), false)
  assert.equal(matchesCartQuote([{ id: '11', qty: 2 }], quote), false)
  assert.equal(matchesCartQuote(cart, { ...quote, items: [] }), false)
  assert.equal(matchesCartQuote(cart, { ...quote, total: NaN }), false)
  assert.equal(matchesCartQuote(cart, { ...quote, items: [{ ...line, lineTotal: null }] }), false)
})

test('quantity changes and cross-tab writes update cart subscribers', () => {
  const store = new Map()
  const window = new EventTarget()
  const { addToCart, readCart, removeFromCart, sameCart, setQty, subscribeToCart } =
    load('cart', { CustomEvent, window, localStorage: {
      getItem: key => store.get(key) ?? null,
      setItem: (key, value) => store.set(key, value)
    } })
  const changes = []
  const unsubscribe = subscribeToCart(() => changes.push(readCart()))

  addToCart(10, 2)
  setQty(10, 3)
  store.set('cart', JSON.stringify([{ id: '10', qty: 4 }]))
  window.dispatchEvent(Object.assign(new Event('storage'), { key: 'cart' }))
  removeFromCart(10)
  unsubscribe()
  addToCart(10, 1)

  assert.deepEqual(changes.map(items => items[0]?.qty ?? 0), [0, 2, 3, 4, 0])
  assert.equal(sameCart(changes[3], [{ id: '10', qty: 4 }]), true)
  assert.equal(sameCart(changes[3], readCart()), false)
})
