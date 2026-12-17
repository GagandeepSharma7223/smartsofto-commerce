'use client'

import Link from 'next/link'
import { useSearchParams } from 'next/navigation'
import { Suspense } from 'react'
import Layout, { AuthError, useCheckoutReturn } from '@/components/CustomerAuthLayout'
import ContactVerification, { useContactVerification } from '@/components/ContactVerification'
import { useClientUser } from '@/lib/auth'

function VerifyAccount() {
  const user = useClientUser()
  const verification = useContactVerification(user?.id)
  const registration = useSearchParams().get('registered')
  const { destination } = useCheckoutReturn()
  const afterRegistration = registration === 'sent' || registration === 'retry'
  const verified = verification.status?.email.verifiedAtUtc

  return <Layout title={afterRegistration ? 'Verify your email' : 'Account verification'}
    description={afterRegistration ? 'Confirm the email address on your new account.' : 'Verify the email address and mobile number on your account.'}>
    {user === null ? <Link href="/login" className="storefront-button-primary w-full">Sign in</Link>
      : <>
        {registration === 'retry' && !verified && <AuthError message="Your account was created. We couldn't send the code. Use the send control to try again, or verify from My Profile later." />}
        {verification.status ? <ContactVerification status={verification.status} channels={afterRegistration ? ['email'] : ['email', 'mobile']}
          onVerified={verification.update} allowChanges standalone /> : verification.error ? <>
        <AuthError message={verification.error} />
        <button type="button" className="storefront-button-secondary" onClick={verification.reload}>Try again</button>
        </> : <p role="status">Loading account verification…</p>}
        <Link href={afterRegistration ? destination : '/profile'} className="text-sm font-semibold underline">
          {afterRegistration ? verified ? 'Continue' : 'Verify Later' : 'Back to My Profile'}
        </Link>
      </>}
  </Layout>
}

export default function VerifyAccountPage() {
  return <Suspense fallback={<Layout title="Account verification"><p role="status">Loading account verification…</p></Layout>}>
    <VerifyAccount />
  </Suspense>
}
