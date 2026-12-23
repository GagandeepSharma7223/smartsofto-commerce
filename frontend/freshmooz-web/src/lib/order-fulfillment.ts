export const orderDeliveryStatuses = {
  1: { label: 'Pending', tone: 'limited' },
  2: { label: 'Delivered', tone: 'available' },
  3: { label: 'Cancelled', tone: 'sold_out' },
  4: { label: 'Preparing', tone: 'limited' },
  5: { label: 'Out for Delivery', tone: 'limited' },
}

export function fulfillmentProgress(status: number, invoiceStatus?: number | null) {
  if (status === 3) return { cancelled: true, steps: [] }
  const sequence = [1, 4, 5, 2] as const
  if (!sequence.some(step => step === status)) return { cancelled: false, steps: [] }
  return {
    cancelled: false,
    steps: sequence.map(step => ({
      label: step === 1 && invoiceStatus === 2 ? 'Confirmed' : orderDeliveryStatuses[step].label,
      current: step === status,
      completed: sequence.indexOf(step) <= sequence.findIndex(item => item === status),
      status: step,
    })),
  }
}
