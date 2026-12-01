import Link from 'next/link'

export default function ProductNotFound() {
  return (
    <main id="main-content" className="storefront-shell storefront-section space-y-3">
      <h1 className="storefront-heading">Product not found</h1>
      <p className="storefront-copy">This product may have been removed from the catalogue.</p>
      <Link href="/products" className="storefront-button-secondary">Back to products</Link>
    </main>
  )
}
