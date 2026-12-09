'use client'

import Link from 'next/link'
import Layout, { AuthError } from '@/components/CustomerAuthLayout'
import ContactVerification, { useContactVerification } from '@/components/ContactVerification'
import { useClientUser } from '@/lib/auth'

export default function VerifyAccountPage() {
  const user = useClientUser()
  const verification = useContactVerification(user?.id)

  return <Layout title="Account verification" description="Verify the email address and mobile number on your account.">
    {user === null ? <Link href="/login" className="storefront-button-primary w-full">Sign in</Link>
      : verification.status ? <>
        <ContactVerification status={verification.status} channels={['email', 'mobile']} onVerified={verification.update} allowChanges standalone />
        <Link href="/profile" className="text-sm font-semibold underline">Back to My Profile</Link>
      </> : verification.error ? <>
        <AuthError message={verification.error} />
        <button type="button" className="storefront-button-secondary" onClick={verification.reload}>Try again</button>
      </> : <p role="status">Loading account verification…</p>}
  </Layout>
}
