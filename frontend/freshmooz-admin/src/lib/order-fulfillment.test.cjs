const assert = require('node:assert/strict')
const { readFileSync } = require('node:fs')
const test = require('node:test')
const { runInNewContext } = require('node:vm')
const ts = require('typescript')

const exportsUnderTest = {}
runInNewContext(ts.transpileModule(readFileSync(`${__dirname}/order-fulfillment.ts`, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020 }
}).outputText, { exports: exportsUnderTest })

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
