import Link from 'next/link'
import StorefrontInfoPage from '@/components/StorefrontInfoPage'
import SupportEnquiry from '@/components/SupportEnquiry'

export const metadata = {
  title: 'Help Centre',
  alternates: { canonical: '/contact' }
}

export default function Page() {
  return (
    <StorefrontInfoPage title={metadata.title}>
      <div className="not-prose grid gap-3 sm:grid-cols-2">
        {[
          ['Orders and delivery', 'Find your order and get help with a delivery.', '/orders'],
          ['Payments and refunds', 'Get help with a payment or a refund.', '/account-support?new=1&category=6'],
          ['Product quality', 'Tell us about a product quality concern.', '/account-support?new=1&category=5'],
          ['Account and login', 'Get help if you cannot access your account.', '#enquiry'],
          ['Bulk orders & B2B', 'Tell our team what you need without signing in.', '/bulk-orders'],
          ['General enquiries', 'Send a question without signing in.', '#enquiry'],
          ['My support requests', 'Read replies and track your requests.', '/account-support']
        ].map(([label, detail, href]) => <Link key={label} href={href} className="storefront-surface block p-4 hover:border-[var(--color-primary)]">
          <h2 className="font-bold text-[var(--color-primary-strong)]">{label}</h2><p className="mt-1 text-sm text-[var(--color-text-muted)]">{detail}</p>
        </Link>)}
      </div>
      <p><Link href="/shipping-and-delivery-policy">Shipping and delivery policy</Link> · <Link href="/cancellation-and-refund-policy">Cancellation and refund policy</Link> · <Link href="/forgot-password">Reset password</Link></p>
      <SupportEnquiry />
    </StorefrontInfoPage>
  )
}
