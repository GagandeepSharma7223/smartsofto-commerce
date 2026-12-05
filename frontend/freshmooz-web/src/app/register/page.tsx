"use client"
import { useEffect, useState } from 'react'
import { apiRegister } from '@/lib/api'
import { saveAuth } from '@/lib/auth'
import Link from 'next/link'
import ContactVerification, { useContactVerification } from '@/components/ContactVerification'

export default function RegisterPage() {
  const [form, setForm] = useState({ username: '', email: '', password: '', firstName: '', lastName: '' })
  const [err, setErr] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)
  const [registeredId, setRegisteredId] = useState<string>()
  const verification = useContactVerification(registeredId)
  const emailStatus = verification.status?.email
  useEffect(() => {
    if (emailStatus && (!emailStatus.required || emailStatus.verifiedAtUtc)) window.location.href = '/products'
  }, [emailStatus])

  const onSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    setErr(null)
    setLoading(true)
    try {
      const res = await apiRegister(form)
      const user = res.user || res.User
      saveAuth(res.token || res.Token, user)
      setRegisteredId(user.id)
    } catch (e: any) {
      setErr(e?.message || 'Registration failed')
    } finally {
      setLoading(false)
    }
  }

  if (registeredId) return (
    <main id="main-content" className="storefront-shell mx-auto max-w-lg space-y-4 py-8">
      <h1 className="storefront-heading">Account created</h1>
      {verification.status?.email.required && !verification.status.email.verifiedAtUtc ? (
        <ContactVerification status={verification.status} channels={['email']} onVerified={verification.update} allowChanges />
      ) : verification.error ? (
        <div className="storefront-surface space-y-3 p-4">
          <p role="alert">{verification.error}</p>
          <button type="button" onClick={verification.reload} className="storefront-button-secondary">Try again</button>
          <Link href="/products" className="ml-3 underline">Continue shopping</Link>
        </div>
      ) : <p role="status">Checking account verification…</p>}
    </main>
  )

  return (
    <div className="landing">
      <main className="max-w-md mx-auto px-4 py-10">
        <h1 className="text-3xl font-bold mb-6">Create account</h1>
        {err && <div className="mb-4 text-red-600">{err}</div>}
        <form onSubmit={onSubmit} className="space-y-4">
          <div>
            <label className="block text-sm mb-1">Username</label>
            <input className="w-full border border-[#E7E1D6] rounded-xl px-3 py-2 bg-white" value={form.username} onChange={e=>setForm({...form,username:e.target.value})} required />
          </div>
          <div>
            <label className="block text-sm mb-1">Email</label>
            <input type="email" className="w-full border border-[#E7E1D6] rounded-xl px-3 py-2 bg-white" value={form.email} onChange={e=>setForm({...form,email:e.target.value})} required />
          </div>
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <div>
              <label className="block text-sm mb-1">First name</label>
              <input className="w-full border border-[#E7E1D6] rounded-xl px-3 py-2 bg-white" value={form.firstName} onChange={e=>setForm({...form,firstName:e.target.value})} />
            </div>
            <div>
              <label className="block text-sm mb-1">Last name</label>
              <input className="w-full border border-[#E7E1D6] rounded-xl px-3 py-2 bg-white" value={form.lastName} onChange={e=>setForm({...form,lastName:e.target.value})} />
            </div>
          </div>
          <div>
            <label className="block text-sm mb-1">Password</label>
            <input type="password" className="w-full border border-[#E7E1D6] rounded-xl px-3 py-2 bg-white" value={form.password} onChange={e=>setForm({...form,password:e.target.value})} required minLength={6} />
          </div>
          <button type="submit" disabled={loading || !form.username || !form.email || form.password.length < 6} className="bg-[#6FAF3D] hover:bg-[#5F9B34] text-white px-5 py-2.5 rounded-full w-full disabled:opacity-60">{loading ? 'Creating...' : 'Create account'}</button>
        </form>
        <div className="mt-4 text-sm">
          Already have an account? <Link href="/login" className="text-[#6FAF3D]">Sign in</Link>
        </div>
      </main>
    </div>
  )
}
