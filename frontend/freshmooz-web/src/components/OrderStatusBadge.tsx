export const orderDeliveryStatuses = {
  1: { label: 'Pending', tone: 'limited' },
  2: { label: 'Delivered', tone: 'available' },
  3: { label: 'Cancelled', tone: 'sold_out' },
}

const payment = {
  1: { label: 'Unpaid', tone: 'sold_out' },
  2: { label: 'Paid', tone: 'available' },
  3: { label: 'Partially paid', tone: 'limited' },
}

export default function OrderStatusBadge({ status, kind = 'delivery' }: { status: number; kind?: 'delivery' | 'payment' }) {
  const statuses: Record<number, { label: string; tone: string }> = kind === 'delivery' ? orderDeliveryStatuses : payment
  const value = statuses[status]

  return value
    ? <span className="storefront-status rounded-full bg-slate-50 px-2 py-1" data-status={value.tone}>{value.label}</span>
    : <span className="text-sm text-slate-600">Unknown</span>
}
