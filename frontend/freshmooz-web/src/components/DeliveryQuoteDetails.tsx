import type { DeliveryQuote } from '@/lib/api'

const inr = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' })

export function IncludedGstRow({ taxes }: { taxes?: number }) {
  return <div className="flex justify-between gap-3 text-xs text-[var(--color-text-muted)]">
    <dt>Prices include applicable GST</dt>
    {typeof taxes === 'number' && taxes > 0 && <dd>{inr.format(taxes)} included</dd>}
  </div>
}

export function DeliveryChargeRow({ delivery }: { delivery?: DeliveryQuote | null }) {
  const label = !delivery ? 'Not yet calculated'
    : delivery.deliveryCharge == null ? 'Unavailable'
    : delivery.deliveryCharge === 0 ? 'Free' : inr.format(delivery.deliveryCharge)

  return <div className="flex justify-between gap-3"><dt>{delivery?.deliveryCharge ? 'Delivery (GST inclusive)' : 'Delivery'}</dt><dd>{label}</dd></div>
}

export function DeliveryProgress({ delivery }: { delivery?: DeliveryQuote | null }) {
  if (!delivery) return null
  if (!delivery.serviceable) return <p role="status" className="text-sm text-[var(--color-error)]">Delivery is unavailable for this PIN code.</p>
  const remaining = delivery.freeDeliveryRemaining
  const threshold = delivery.freeDeliveryThreshold

  return (
    <div className="space-y-2 text-sm">
      {delivery.minimumOrderShortfall > 0 && <p role="status" className="text-[var(--color-error)]">Add {inr.format(delivery.minimumOrderShortfall)} to meet the minimum order.</p>}
      {delivery.paidDeliveryDisabled && <p className="text-[var(--color-text-muted)]">Paid delivery is currently unavailable for this PIN code.</p>}
      {delivery.canCheckout && !delivery.paidDeliveryDisabled && remaining != null && threshold != null && threshold > 0 && delivery.deliveryCharge != null && (remaining === 0 ? delivery.deliveryCharge === 0 : delivery.deliveryCharge > 0) && (
        <div className="space-y-1 rounded-lg bg-[var(--color-page)] p-3 text-[var(--color-primary-strong)]">
          <p>{remaining > 0 ? `You're ${inr.format(remaining)} away from free delivery!` : "You've unlocked free delivery!"}</p>
          {threshold > 0 && <progress aria-label="Progress toward free delivery" className="block w-full accent-[var(--color-primary)]" max={threshold} value={threshold - remaining} />}
        </div>
      )}
    </div>
  )
}
