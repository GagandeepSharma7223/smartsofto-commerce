import type { ReactNode } from 'react'
import { businessOperatorStatement } from '@/lib/storefront'

export default function StorefrontInfoPage({ title, children, showOperator = true }: { title: string; children: ReactNode; showOperator?: boolean }) {
  return (
    <main id="main-content" className="storefront-section">
      <div className="storefront-shell">
        <article className="max-w-2xl space-y-5">
          <h1 className="storefront-heading">{title}</h1>
          <div className="storefront-copy space-y-4">
            {showOperator && <p>{businessOperatorStatement}</p>}
            {children}
          </div>
        </article>
      </div>
    </main>
  )
}
