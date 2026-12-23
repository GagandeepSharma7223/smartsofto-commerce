const assert = require('node:assert/strict')
const { readFileSync } = require('node:fs')
const test = require('node:test')
const { runInNewContext } = require('node:vm')
const ts = require('typescript')

const exportsUnderTest = {}
runInNewContext(ts.transpileModule(readFileSync(`${__dirname}/order-fulfillment.ts`, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020 }
}).outputText, { exports: exportsUnderTest })

test('the active cancellation, refund and ordinary fulfillment states stay separate', () => {
  const { orderPresentation, orderDateTime, orderItemCount, orderMoney } = exportsUnderTest
  const held = orderPresentation('OutForDelivery', 'Paid', 1, 0)
  assert.equal(held.status, 'Cancellation Approved')
  assert.equal(held.refund, 'Refund Queued')
  assert.equal(held.action, 'View Refund')
  assert.equal(orderPresentation('Preparing', 'Paid', 0).action, 'Review Request')
  assert.equal(orderPresentation('Delivered', 'Paid', null, null, 2).refund, 'Refund Completed')
  assert.equal(orderPresentation('Pending', 'Paid').status, 'Confirmed')
  assert.equal(orderDateTime('2026-12-23T07:53:00Z'), '23 Dec 2026, 1:23 PM IST')
  assert.equal(orderMoney.format(219), '₹219')
  assert.equal(orderMoney.format(10.9), '₹10.90')
  assert.equal(orderItemCount(1), '1 item')
  assert.equal(orderItemCount(2), '2 items')
})

test('payment exceptions use authenticated uncached queries and submit no financial amounts', async () => {
  const calls = []
  const api = {}
  runInNewContext(ts.transpileModule(readFileSync(__dirname + '/api.ts', 'utf8'), {
    compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020 }
  }).outputText, {
    exports: api, URLSearchParams, process: { env: { NEXT_PUBLIC_API_BASE: 'https://fixture.invalid' } },
    require: () => ({ getValidTokenOrLogout: () => 'staff' }),
    fetch: async (url, init) => { calls.push({ url, init }); return { ok: true, json: async () => [] } }
  })
  assert.equal(api.paymentMethodLabel(4), 'Razorpay')
  assert.equal(api.paymentMethodLabel('4'), 'Razorpay')
  assert.equal(api.paymentMethodLabel('razorpay'), 'Razorpay')
  assert.equal(api.paymentMethodLabel(1), 'Cash')
  assert.equal(api.paymentMethodLabel(99), undefined)
  assert.equal(api.paymentMethodLabel(undefined), undefined)
  await api.paymentExceptions('pay_sample', false, 0)
  await api.resolvePayment('abc', 'retry')
  assert.equal(calls[0].init.cache, 'no-store')
  assert.equal(calls[0].init.headers.Authorization, 'Bearer staff')
  assert.equal(calls[1].url, 'https://fixture.invalid/api/admin/payment-exceptions/abc/retry')
  assert.equal(calls[1].init.method, 'POST')
  assert.equal(calls[1].init.body, undefined)
  await api.resolvePayment('abc', 'requestRefund')
  assert.equal(calls[2].url, 'https://fixture.invalid/api/admin/payment-exceptions/abc/requestRefund')
  assert.equal(calls[2].init.body, undefined)
  const refund = { requestId: 'sample', paymentInvoiceId: 5, amount: 12.15, confirmed: true }
  await api.recordManualRefund(8, refund)
  assert.equal(calls[3].url, 'https://fixture.invalid/api/admin/orders/8/manual-refunds')
  assert.deepEqual(JSON.parse(calls[3].init.body), refund)
  await api.recordOperation(8, { requestId: 'fixture', lastId: 9, kind: 1 })
  assert.equal(calls[4].url, 'https://fixture.invalid/api/admin/orders/8/operations')
  assert.equal(JSON.parse(calls[4].init.body).lastId, 9)
  for (const call of calls.slice(2)) {
    assert.equal(call.init.method, 'POST')
    assert.equal(call.init.headers.Authorization, 'Bearer staff')
  }
})

test('packing totals retain distinct product and pack identities without floating point drift', () => {
  const { packingTotals } = exportsUnderTest
  const item = { productId: 1, unit: 'Kg', quantity: 0.1, pack: 'loose' }
  const rows = packingTotals([item, { ...item, quantity: 0.2 }, { ...item, productId: 2 }, { ...item, pack: 'box' }])
  assert.equal(rows.length, 3)
  assert.equal(rows[0].quantity, 0.3)
  assert.equal(item.quantity, 0.1)
})

test('admin actions follow persisted fulfillment states and retain historical ordinals', () => {
  const { fulfillmentLabel, fulfillmentStatusLabels, nextFulfillmentAction } = exportsUnderTest
  assert.equal(fulfillmentStatusLabels[2], 'Delivered')
  assert.equal(fulfillmentStatusLabels[3], 'Cancelled')
  assert.equal(fulfillmentLabel('Pending', 'Paid'), 'Confirmed')
  assert.equal(fulfillmentLabel('Pending', 'Unpaid'), 'Pending')
  assert.equal(nextFulfillmentAction('Pending').target, 'Preparing')
  assert.equal(nextFulfillmentAction('Preparing').target, 'OutForDelivery')
  assert.equal(nextFulfillmentAction('OutForDelivery').target, 'Delivered')
  assert.equal(nextFulfillmentAction('Delivered'), null)
  assert.equal(nextFulfillmentAction('Cancelled'), null)
})
