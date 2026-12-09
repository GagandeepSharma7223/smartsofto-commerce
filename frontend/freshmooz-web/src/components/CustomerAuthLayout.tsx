'use client'

import { useState, type ComponentProps, type ReactNode } from 'react'
import { useSearchParams } from 'next/navigation'

export function useCheckoutReturn() {
  const returnToCheckout = useSearchParams().get('returnTo') === 'checkout'
  return { destination: returnToCheckout ? '/checkout' : '/products', suffix: returnToCheckout ? '?returnTo=checkout' : '' }
}

export default function CustomerAuthLayout({ title, description, children }: { title: string; description?: string; children: ReactNode }) {
  return (
    <main id="main-content" className="storefront-shell flex justify-center py-8 sm:py-14">
      <section aria-labelledby="auth-heading" className="storefront-surface w-full max-w-md space-y-5 p-5 sm:p-8">
        <div className="space-y-2">
          <h1 id="auth-heading" className="storefront-heading text-[var(--color-primary-strong)]">{title}</h1>
          {description && <p className="storefront-copy">{description}</p>}
        </div>
        {children}
      </section>
    </main>
  )
}

export function AuthError({ message }: { message: string }) {
  return <p role="alert" className="rounded-lg bg-red-50 p-3 text-sm text-red-800">{message}</p>
}

export function AuthInput({ label, id, ...props }: ComponentProps<'input'> & { label: string; id: string }) {
  return <label htmlFor={id} className="block space-y-1 text-sm font-semibold">
    <span>{label}</span><input {...props} id={id} className="storefront-input w-full" />
  </label>
}

export function AuthPassword({ label, id, ...props }: ComponentProps<'input'> & { label: string; id: string }) {
  const [visible, setVisible] = useState(false)
  return <div className="space-y-1">
    <div className="flex items-center justify-between gap-2">
      <label htmlFor={id} className="text-sm font-semibold">{label}</label>
      <button type="button" aria-controls={id} aria-label={`${visible ? 'Hide' : 'Show'} ${label.toLowerCase()}`}
        onClick={() => setVisible(!visible)} className="text-sm font-semibold text-[var(--color-primary)] underline">
        {visible ? 'Hide' : 'Show'}
      </button>
    </div>
    <input {...props} id={id} type={visible ? 'text' : 'password'} className="storefront-input w-full" />
  </div>
}
