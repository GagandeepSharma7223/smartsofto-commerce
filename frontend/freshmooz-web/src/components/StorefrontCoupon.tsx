'use client'

import { useEffect, useId, useState } from 'react'
import type { PromotionQuote } from '@/lib/api'
import { FieldError, requiredField, useFieldValidation } from '@/components/FieldValidation'

const storageKey = 'freshmooz:coupon'
const changed = 'freshmooz:coupon-changed'
const currency = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 0 })
const couponError = requiredField('Enter a coupon code.')

export function useStorefrontCoupon() {
  const [code, setCode] = useState('')
  useEffect(() => {
    const sync = () => setCode(localStorage.getItem(storageKey) ?? '')
    const syncTab = (event: StorageEvent) => {
      if (event.key === storageKey || event.key === null) sync()
    }
    sync()
    window.addEventListener(changed, sync)
    window.addEventListener('storage', syncTab)
    return () => {
      window.removeEventListener(changed, sync)
      window.removeEventListener('storage', syncTab)
    }
  }, [])
  const update = (value: string) => {
    if (value) localStorage.setItem(storageKey, value)
    else localStorage.removeItem(storageKey)
    setCode(value)
    window.dispatchEvent(new Event(changed))
  }
  return { code, update }
}

export function clearAppliedCoupon(code?: string) {
  if (code && localStorage.getItem(storageKey) === code) {
    localStorage.removeItem(storageKey)
    window.dispatchEvent(new Event(changed))
  }
}

export default function StorefrontCoupon({ code, update, promotion, welcomeOffer, disabled, preserveCode }: {
  code: string
  update: (value: string) => void
  promotion?: PromotionQuote | null
  welcomeOffer?: PromotionQuote | null
  disabled?: boolean
  preserveCode?: boolean
}) {
  const inputId = useId()
  const validation = useFieldValidation()
  const [draft, setDraft] = useState('')
  const [rejected, setRejected] = useState('')
  useEffect(() => {
    if (preserveCode || !code || promotion?.code !== code || promotion.applied) return
    let active = true
    queueMicrotask(() => {
      if (!active || localStorage.getItem(storageKey) !== code) return
      setRejected(promotion.message)
      clearAppliedCoupon(code)
    })
    return () => { active = false }
  }, [code, preserveCode, promotion])
  const apply = () => {
    if (disabled || !validation.validate({ [inputId]: couponError(draft) })) return
    const normalized = draft.trim().toUpperCase()
    setRejected('')
    update(normalized)
    setDraft('')
  }
  return (
    <section aria-label="Coupon" className="space-y-2 rounded-xl border border-[var(--color-border)] p-3">
      {!code && welcomeOffer?.applied && <div className="space-y-2 border-b border-[var(--color-border)] pb-3 text-sm">
        <h3 className="font-semibold text-[var(--color-primary-strong)]">Welcome to FreshMooz</h3>
        <p>{welcomeOffer.freeDelivery ? 'Get free delivery' : 'Save ' + currency.format(welcomeOffer.discount)} on your first order.</p>
        <button type="button" className="storefront-button-secondary" disabled={disabled}
          onClick={() => update(welcomeOffer.code)}>Apply {welcomeOffer.code}</button>
      </div>}
      {code ? (
        <div className="flex items-center justify-between gap-3">
          <span className="min-w-0 break-all text-sm font-bold">{code}</span>
          <button type="button" disabled={disabled} onClick={() => update('')} className="shrink-0 text-sm font-semibold underline disabled:opacity-50">Remove</button>
        </div>
      ) : (
        <>
          <label htmlFor={inputId} className="text-sm font-semibold">Coupon code</label>
          <div className="flex flex-wrap gap-2">
            <input {...validation.field(inputId, couponError)} onBlur={undefined} value={draft} maxLength={40} autoCapitalize="characters" spellCheck={false}
              disabled={disabled} onChange={event => setDraft(event.currentTarget.value)}
              onKeyDown={event => {
                if (event.key === 'Enter') { event.preventDefault(); apply() }
              }}
              className="min-w-0 flex-1 rounded-md border border-[var(--color-border)] px-3 py-2 text-sm focus-visible:outline-2 focus-visible:outline-[var(--color-primary-strong)]" />
            <button type="button" disabled={disabled} onClick={apply}
              className="storefront-button-primary disabled:opacity-50">Apply</button>
          </div>
          <FieldError id={inputId} message={validation.errors[inputId]} />
        </>
      )}
      {code && <p role="status" className="text-sm text-[var(--color-text-muted)]">
        {promotion?.applied === false ? promotion.message + (preserveCode ? ' The current total excludes this coupon.'
          : ' The total excludes this coupon. You can continue without it.')
          : promotion?.message ?? 'Checking coupon eligibility…'}
      </p>}
      {!code && rejected && <p role="status" className="text-sm text-[var(--color-text-muted)]">
        {rejected} Coupon removed. You can continue without it.
      </p>}
    </section>
  )
}

export function CouponSavingsRow({ promotion }: { promotion?: PromotionQuote | null }) {
  return promotion?.applied && promotion.discount > 0 ? (
    <div className="flex justify-between gap-3 font-semibold text-[var(--color-primary-strong)]">
      <dt>Coupon savings</dt><dd>−{currency.format(promotion.discount)}</dd>
    </div>
  ) : null
}
