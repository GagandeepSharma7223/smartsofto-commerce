import Link from 'next/link'
import StorefrontInfoPage from '@/components/StorefrontInfoPage'
import SupportEnquiry from '@/components/SupportEnquiry'

export const metadata = {
  title: 'Contact Us',
  description: 'Find FreshMooz customer support and business information for its Indian operator, Standard Paneer Gurugram.',
  alternates: { canonical: '/contact' }
}

export default function Page() {
  return (
    <StorefrontInfoPage title={metadata.title}>
      <section aria-labelledby="business-information" className="storefront-surface space-y-3 p-4">
        <h2 id="business-information" className="font-bold text-[var(--color-primary-strong)]">Business information</h2>
        <dl className="space-y-2">
          <div><dt className="font-semibold">Brand</dt><dd>FreshMooz</dd></div>
          <div><dt className="font-semibold">Indian operator</dt><dd>Standard Paneer Gurugram</dd></div>
          <div><dt className="font-semibold">Proprietor</dt><dd>Bhupinder Singh Bali</dd></div>
          <div><dt className="font-semibold">GSTIN</dt><dd>06DBRPS5510N1ZZ</dd></div>
          <div><dt className="font-semibold">Registered business address</dt><dd>House No. 3, Mohyal Colony, Sector 40, Gurugram, Haryana – 122001, India</dd></div>
          <div><dt className="font-semibold">Official website</dt><dd><a href="https://freshmooz.com" className="underline">https://freshmooz.com</a></dd></div>
          <div><dt className="font-semibold">Customer support</dt><dd><a href="#enquiry" className="underline">Send a customer support enquiry</a></dd></div>
        </dl>
      </section>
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
