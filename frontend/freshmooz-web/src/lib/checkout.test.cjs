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
  }).outputText, { exports, AbortController, AbortSignal, ...globals })
  return exports
}

test('storefront preserves approved product disclosures, pack status and bulk navigation', () => {
  const { normalizeStorefrontProducts, footerGroups } = load('storefront')
  const product = { id: '1', name: 'Sample', description: 'Fixture', quantity: 0, packLabel: 'Test pack',
    ingredients: 'Approved ingredient text', allergens: 'Approved warning', storageInstructions: 'Approved instructions' }
  const [item] = normalizeStorefrontProducts([product])
  assert.equal(item.size, product.packLabel)
  assert.equal(item.allergens, product.allergens)
  assert.equal(item.storageInstructions, product.storageInstructions)
  assert.equal(item.availability, 'sold_out')
  for (const path of ['/bulk-orders', '/shipping-and-delivery-policy', '/cancellation-and-refund-policy', '/contact', '/privacy-policy', '/terms-and-conditions']) {
    assert.ok(footerGroups.help.some(link => link.href === path))
  }
})

test('guest business enquiries use the anonymous support route and return a reference', async () => {
  let call
  const { support } = load('support', {
    require: () => ({ getToken: () => assert.fail('must not read account token'), resolveUrl: path => path }),
    fetch: async (url, options) => { call = { url, options }; return { ok: true, status: 200, json: async () => ({ reference: 'FM-SUP-000001' }) } }
  })
  const result = await support('/enquiries', { category: 12, requestId: 'sample' }, true)
  assert.equal(call.url, '/api/support/enquiries')
  assert.equal(call.options.headers.Authorization, undefined)
  assert.equal(call.options.method, 'POST')
  assert.equal(result.reference, 'FM-SUP-000001')
})

test('authenticated order downloads distinguish original and receipt', async () => {
  const calls = []
  const api = load('api', {
    process: { env: { NEXT_PUBLIC_API_BASE: 'https://fixture.invalid' } },
    require: () => ({ isJwtExpired: () => false }),
    fetch: async (url, init) => { calls.push({ url, init }); return { ok: true, blob: () => ({}) } }
  })
  await api.apiDownloadOrderInvoice(8, 'owner')
  await api.apiDownloadOrderInvoice(8, 'owner', 15)
  assert.equal(calls[0].url, 'https://fixture.invalid/api/Orders/8/invoice/pdf')
  assert.equal(calls[1].url, calls[0].url + '?receiptId=15')
  for (const { init } of calls) {
    assert.equal(init.cache, 'no-store')
    assert.equal(init.headers.Authorization, 'Bearer owner')
  }
})

test('unconfirmed attempts block fresh checkout until the provider-backed release', () => {
  const { checkoutPaymentIsOpen, paymentMessage } = load('payment-recovery')
  for (const state of ['failed', 'pending', 'authorized', 'resumable', 'captured', 'verifying', 'financialReview', 'refundRequested', 'refundPending', 'assistance']) {
    assert.ok(paymentMessage[state])
    assert.equal(checkoutPaymentIsOpen(state), true)
  }
  for (const state of ['failedReleased', 'released', 'refunded', 'completed']) assert.equal(checkoutPaymentIsOpen(state), false)
})

test('a confirmed purchase removes only purchased quantities from an edited cart', () => {
  const { remainingAfterPurchase } = load('cart')
  const current = [{ id: '1', qty: 3 }, { id: '2', qty: 1 }, { id: '3', qty: 2 }]
  const purchased = [{ id: '1', qty: 2 }, { id: '2', qty: 1 }]
  assert.deepEqual(JSON.parse(JSON.stringify(remainingAfterPurchase(current, purchased))), [{ id: '1', qty: 1 }, { id: '3', qty: 2 }])
  assert.equal(current[0].qty, 3)
})

test('delivery windows normalize existing hour labels without changing a configured range', () => {
  const { formatDeliveryWindow } = load('delivery')
  assert.equal(formatDeliveryWindow('24 Hr'), 'Within 24 hours')
  assert.equal(formatDeliveryWindow('1 h'), 'Within 1 hour')
  assert.equal(formatDeliveryWindow('30–90 minutes'), '30–90 minutes')
  assert.equal(formatDeliveryWindow(), undefined)
})

test('Razorpay opens only for a matching new quote or a freshly authorized original checkout', () => {
  const { canOpenPayment } = load('payment-recovery')
  const first = { status: 'pending', checkoutId: 'original', razorpayOrderId: 'order_mock',
    currency: 'INR', keyId: 'rzp_test_mock', amountPaise: 500 }
  const resume = { ...first, status: 'payable' }
  assert.equal(canOpenPayment(first, 500), true)
  assert.equal(canOpenPayment(resume, 500, 'original'), true)
  assert.equal(canOpenPayment(first, 500, 'original'), false)
  assert.equal(canOpenPayment(resume, 500), false)
  assert.equal(canOpenPayment(resume, 500, 'different'), false)
  for (const invalid of [{ amountPaise: 501 }, { orderId: 1 }, { keyId: '' },
    { currency: 'USD' }, { razorpayOrderId: null }, { checkoutId: '' }]) {
    assert.equal(canOpenPayment({ ...first, ...invalid }, 500), false)
    assert.equal(canOpenPayment({ ...resume, ...invalid }, 500, 'original'), false)
  }
  for (const status of ['resumable', 'authorized', 'captured', 'verifying', 'failed', 'assistance', 'refundPending', 'refunded', 'completed', 'unknown']) {
    assert.equal(canOpenPayment({ ...first, status }, 500), false)
    assert.equal(canOpenPayment({ ...first, status }, 500, 'original'), false)
  }
})

test('Razorpay modal dismissal and failure are local outcomes and resume verifies the original order', async () => {
  let outcome = 'dismiss'
  let modalOptions
  const proof = { razorpay_order_id: 'order_original', razorpay_payment_id: 'pay_test', razorpay_signature: 'fixture' }
  const verified = { checkoutId: 'original', status: 'completed', orderId: 7 }
  let verifications = 0
  class MockRazorpay {
    constructor(options) { modalOptions = options }
    on(event, callback) { assert.equal(event, 'payment.failed'); this.failed = callback }
    open() {
      if (outcome === 'success') return modalOptions.handler(proof)
      if (outcome === 'fail') this.failed()
      modalOptions.modal.ondismiss()
    }
  }
  const { payRazorpayOrder } = load('razorpay', {
    window: { Razorpay: MockRazorpay },
    require: name => name === './auth' ? { getToken: () => 'fixture-owner' } : {
      verifyRazorpayCheckout: async (id, payment, token) => {
        assert.equal(id, 'original')
        assert.equal(token, 'fixture-owner')
        assert.equal(payment, proof)
        verifications++
        return verified
      }
    }
  })
  const order = { checkoutId: 'original', razorpayOrderId: 'order_original',
    keyId: 'rzp_test_mock', currency: 'INR', amountPaise: 500 }
  const prefill = { name: '', email: '' }
  assert.equal(await payRazorpayOrder(order, 'fixture-owner', prefill), 'cancelled')
  outcome = 'fail'
  assert.equal(await payRazorpayOrder(order, 'fixture-owner', prefill), 'failed')
  assert.equal(verifications, 0)
  outcome = 'success'
  assert.equal(await payRazorpayOrder(order, 'fixture-owner', prefill), verified)
  assert.equal(modalOptions.order_id, order.razorpayOrderId)
  assert.equal(modalOptions.amount, 500)
  assert.equal(verifications, 1)
})

test('optional session association is scoped and discards old shipping details and payment proofs', () => {
  const values = new Map()
  const sessionStorage = { getItem: key => values.get(key), setItem: (k, v) => values.set(k, v), removeItem: k => values.delete(k) }
  const { previousCheckout, rememberCheckout } = load('payment-recovery', { sessionStorage })
  const checkoutId = '00000000-0000-4000-8000-000000000013'
  const cart = [{ id: '1', qty: 1 }]
  values.set('freshmooz:razorpay:buyer', JSON.stringify({ verification: { checkoutId, proof: 'private' },
    request: { shippingPhone: 'private', shippingAddress: { line1: 'private' }, couponCode: 'TEST' }, cart }))
  assert.equal(previousCheckout('neighbor'), undefined)
  assert.equal(previousCheckout('buyer').checkoutId, checkoutId)
  assert.deepEqual(JSON.parse(values.get('freshmooz:razorpay:buyer')), { checkoutId, cart, couponCode: 'TEST' })
  rememberCheckout('buyer')
  assert.equal(previousCheckout('buyer'), undefined)
  assert.equal(load('payment-recovery').previousCheckout('buyer'), undefined)
})

test('welcome preview and application send only the address, cart and selected code to pricing', async () => {
  const bodies = []
  const api = load('api', {
    process: { env: { NEXT_PUBLIC_STORE_API_BASE: 'https://fixture.invalid' } }, AbortSignal,
    require: () => ({ isJwtExpired: () => false }),
    fetch: async (_, init) => {
      assert.equal(init.headers.Authorization, 'Bearer signed-in')
      bodies.push(JSON.parse(init.body))
      return { ok: true, json: async () => ({ welcomeOffer: { applied: true, code: 'TEST' } }) }
    }
  })
  const items = [{ productId: '1', qty: 2 }]
  const delivery = { token: 'signed-in', shippingAddressId: 3 }
  const preview = await api.priceCart(items, undefined, delivery)
  await api.priceCart(items, undefined, delivery, preview.welcomeOffer.code)
  assert.deepEqual(bodies[0], { items: [{ productId: 1, quantity: 2 }], shippingAddressId: 3 })
  assert.deepEqual(bodies[1], { ...bodies[0], couponCode: 'TEST' })
})

test('new sessions retrieve owned payments without browser storage or client payment conclusions', async () => {
  const calls = []
  const api = load('api', {
    process: { env: { NEXT_PUBLIC_STORE_API_BASE: 'https://fixture.invalid' } },
    require: () => ({ isJwtExpired: () => false }),
    fetch: async (url, init) => {
      calls.push({ url, init })
      return { ok: true, json: async () => [] }
    }
  })
  const controller = new AbortController()
  await api.pendingCheckouts('new-session', controller.signal)
  await api.recoverPayment('attempt', 'check', 'new-session')
  assert.equal(calls[0].init.cache, 'no-store')
  assert.equal(calls[0].init.headers.Authorization, 'Bearer new-session')
  assert.equal(calls[1].url, 'https://fixture.invalid/api/checkout/razorpay/recovery/attempt/check')
  assert.equal(calls[1].init.body, '{}')
  await api.startRazorpayCheckout({ expectedAmountPaise: 29900, deliveryMethod: 'Flexible' }, 'same-checkout', 'new-session')
  assert.equal(calls[2].init.headers['Idempotency-Key'], 'same-checkout')
  assert.equal(calls[2].url, 'https://fixture.invalid/api/checkout/razorpay/orders')
  assert.deepEqual(JSON.parse(calls[2].init.body), { expectedAmountPaise: 29900, deliveryMethod: 'Flexible' })
  await api.recoverPayment('attempt', 'resume', 'new-session')
  assert.equal(calls[3].url, 'https://fixture.invalid/api/checkout/razorpay/recovery/attempt/resume')
  controller.abort()
  assert.equal(calls[0].init.signal.aborted, true)
})

test('order progress keeps historical states and separates confirmation from payment', () => {
  const { fulfillmentProgress } = load('order-fulfillment')
  const active = (status, invoiceStatus) => fulfillmentProgress(status, invoiceStatus).steps.find(step => step.current)?.label
  assert.equal(active(1, 2), 'Confirmed')
  assert.equal(active(1, 1), 'Pending')
  assert.equal(active(4, 2), 'Preparing')
  assert.equal(active(5, 2), 'Out for Delivery')
  assert.equal(fulfillmentProgress(5, 2).steps.filter(step => step.completed).length, 3)
  assert.equal(active(2, 1), 'Delivered')
  assert.equal(fulfillmentProgress(3, 2).cancelled, true)
  assert.equal(active(99, 2), undefined)
})

test('delivery phones normalize saved and overridden Indian mobile numbers', () => {
  const { normalizeDeliveryPhone, maskDeliveryPhone, savedCheckoutPhone } = load('delivery-phone')
  assert.equal(savedCheckoutPhone('9876543210', '9123456789'), '9876543210')
  assert.equal(savedCheckoutPhone('', '9123456789'), '9123456789')
  assert.equal(maskDeliveryPhone('9876543210'), '+91 •••••• 3210')
  assert.equal(normalizeDeliveryPhone('+91 •••••• 3210'), undefined)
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

test('rejected coupons leave checkout eligible when delivery is ready', () => {
  const { checkoutEligibility, deliveryCheckoutMessage } = load('delivery')
  assert.equal(checkoutEligibility(null), 'unpriced')
  assert.equal(checkoutEligibility({}), 'address')
  assert.equal(checkoutEligibility({ delivery: { canCheckout: false } }), 'delivery')
  assert.equal(checkoutEligibility({ delivery: { canCheckout: true }, promotion: { applied: false } }), 'ready')
  assert.match(deliveryCheckoutMessage({ delivery: { serviceable: false } }), /unavailable/)
  assert.match(deliveryCheckoutMessage({ delivery: { serviceable: true, minimumOrderShortfall: 25 } }), /minimum/)
  assert.match(deliveryCheckoutMessage({ delivery: { serviceable: true, canCheckout: false } }), /available delivery option/)
  assert.equal(checkoutEligibility({
    delivery: { canCheckout: true },
    promotion: { applied: true }
  }), 'ready')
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
