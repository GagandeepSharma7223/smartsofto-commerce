import StorefrontInfoPage from '@/components/StorefrontInfoPage'

export const metadata = {
  title: 'Privacy Policy',
  alternates: { canonical: '/privacy-policy' }
}

export default function Page() {
  return (
    <StorefrontInfoPage title={metadata.title}>
      <section aria-labelledby="privacy-information" className="space-y-2">
        <h2 id="privacy-information" className="font-semibold text-slate-900">Information used by the storefront</h2>
        <p>FreshMooz uses the account, contact, and shipping details you provide to sign you in, prepare your order, and show your order history.</p>
        <p>The storefront uses browser storage to keep your cart and sign-in session and to resume checkout in the same tab.</p>
        <p>When you send a support enquiry, FreshMooz uses the information you submit to respond and keep track of the request.</p>
      </section>
      <section aria-labelledby="privacy-payments" className="space-y-2">
        <h2 id="privacy-payments" className="font-semibold text-slate-900">Payment information</h2>
        <p>When you pay through Razorpay Checkout, you enter your payment details in Razorpay’s payment window. FreshMooz receives payment references to verify the transaction and confirm your order.</p>
      </section>
      <p>Further details about data retention, sharing, and how to make a privacy request are awaiting confirmation.</p>
    </StorefrontInfoPage>
  )
}
