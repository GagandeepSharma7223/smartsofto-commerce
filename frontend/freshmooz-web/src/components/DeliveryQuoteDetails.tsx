import type { DeliveryMethod, DeliveryQuote } from '@/lib/api'
import { formatDeliveryWindow } from '@/lib/delivery'
import { formatStorefrontPrice } from '@/lib/storefront'

const inr = { format: (value: number) => formatStorefrontPrice(value, 'INR') }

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

  return <div className="flex justify-between gap-3"><dt>Delivery</dt><dd>{label}</dd></div>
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

export function DeliveryOptions({ delivery, method, onChange, subtotal, disabled }: {
  delivery?: DeliveryQuote | null
  method: DeliveryMethod
  onChange: (method: DeliveryMethod) => void
  subtotal?: number
  disabled?: boolean
}) {
  if (delivery && !delivery.serviceable) return null
  const options = delivery?.options
  const priority = options?.find(option => option.method === 'Priority')
  const remaining = priority?.nextThreshold != null && subtotal != null
    ? Math.round((priority.nextThreshold - subtotal) * 100) / 100 : 0
  return (
    <fieldset className="min-w-0 space-y-2" disabled={disabled}>
      <legend className="mb-1 font-semibold">Delivery options</legend>
      {(['Flexible', 'Priority'] as const).map(value => {
        const option = options?.find(item => item.method === value)
        const unavailable = value === 'Priority' && !!options && option?.charge == null
        return (
          <label key={value} className={`flex min-w-0 items-start gap-3 rounded-lg border p-3 text-sm ${method === value
            ? 'border-[var(--color-primary)] bg-[var(--color-primary-soft)]' : 'border-[var(--color-border)] bg-[var(--color-surface)]'} ${unavailable ? 'opacity-70' : 'cursor-pointer'}`}>
            <input type="radio" name="delivery-method" value={value} checked={method === value}
              disabled={unavailable} onChange={() => onChange(value)} className="mt-0.5 h-4 w-4 shrink-0 accent-[var(--color-primary)]" />
            <span className="min-w-0 flex-1">
              <span className="font-semibold">{value} delivery</span>
              <span className="block break-words text-[var(--color-text-muted)]">
                {formatDeliveryWindow(option?.window) ?? (options ? 'Unavailable for this PIN code' : 'Check your PIN code for availability')}
              </span>
            </span>
            <span className="shrink-0">{value === 'Flexible' || option?.charge === 0 ? 'Free'
              : option?.charge != null ? inr.format(option.charge) : unavailable ? 'Unavailable' : ''}</span>
          </label>
        )
      })}
      {remaining > 0 && priority?.charge != null && priority.nextCharge != null && priority.nextThreshold != null &&
        <div className="space-y-2 rounded-lg bg-[var(--color-page)] p-3 text-sm text-[var(--color-primary-strong)]">
          <p>Add just {inr.format(remaining)} more and save {inr.format(priority.charge - priority.nextCharge)} on Priority delivery!</p>
          <progress aria-label="Progress toward the next Priority delivery saving"
            className="block h-2 w-full accent-[var(--color-primary)]" max={priority.nextThreshold} value={priority.nextThreshold - remaining} />
        </div>}
    </fieldset>
  )
}
