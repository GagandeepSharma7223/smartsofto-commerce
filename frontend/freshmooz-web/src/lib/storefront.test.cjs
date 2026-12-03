const assert = require('node:assert/strict')
const { readFileSync } = require('node:fs')
const test = require('node:test')
const { runInNewContext } = require('node:vm')
const ts = require('typescript')

const exported = {}
const source = readFileSync(`${__dirname}/storefront.ts`, 'utf8')
runInNewContext(ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020 } }).outputText, { exports: exported, URL })
const { normalizeStorefrontProducts, groupStorefrontProducts, getPopularProducts, storefrontGroupKey } = exported
const sku = (id, groupId, overrides = {}) => ({ id, name: 'Paneer', description: 'Shared public description', slug: id,
  price: 100, currency: 'INR', quantity: 5, categoryId: 10, categorySlug: 'fresh-dairy', categoryName: 'Fresh dairy', storefrontProductGroupId: groupId,
  packLabel: '200 g', primaryImageUrl: '/photos/default.webp', ...overrides })

test('explicit group IDs distinguish identical names and preserve each SKU variant', () => {
  const items = normalizeStorefrontProducts([sku('1', 7), sku('2', 7, {
    name: 'Different label', packLabel: '1 kg', price: 430, quantity: 0, primaryImageUrl: '/photos/large.webp'
  }), sku('3', 8), sku('4', null), sku('5', null)])
  const groups = groupStorefrontProducts(items)
  assert.equal(groups.length, 4)
  assert.equal(groups[0].length, 2)
  assert.equal(storefrontGroupKey(items[0]), storefrontGroupKey(items[1]))
  assert.equal(items[1].slug, '2')
  assert.equal(items[1].size, '1 kg')
  assert.equal(items[1].price, 430)
  assert.equal(items[1].availability, 'sold_out')
  assert.equal(items[1].primaryImageUrl, '/photos/large.webp')
})

test('featured groups follow admin rank and prefer available photographed variants', () => {
  const items = normalizeStorefrontProducts([sku('1', 7, { featuredRank: 2, quantity: 0 }), sku('2', 7, { featuredRank: 2 }),
    sku('3', 8, { featuredRank: 1 }), sku('4', 9)])
  const featured = getPopularProducts(items)
  assert.equal(Array.from(featured, product => product.id).join(','), '3,2')
})

test('category names and links come from catalogue data, not SKU names', () => {
  const [variant] = normalizeStorefrontProducts([sku('1', 7, { name: 'Completely different name' })])
  assert.equal(variant.category, 'Fresh dairy')
  assert.equal(exported.categoryHref(variant.categorySlug), '/products?category=fresh-dairy')
})
