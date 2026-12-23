"use client"
import LoadingState from '@/components/LoadingState'
import OrderFulfillmentAction from '@/components/OrderFulfillmentAction'
import OrderCancellationPanel from '@/components/OrderCancellationPanel'
import { packingTotals, fulfillmentFilters, fulfillmentLabel } from '@/lib/order-fulfillment'

import { Fragment, Suspense, useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import Link from 'next/link'
import { useSearchParams } from 'next/navigation'
import {
  packingSheet, type PackingLine,
  apiAdminCreateOrderAdjustment,
  apiAdminOrderAdjustments,
  apiAdminOrders,
  type AdminOrder,
  type OrderAdjustment,
} from '@/lib/api'
import { useClientUser, getToken } from '@/lib/auth'
import { showError, showSuccess } from '@/lib/alert'
import { FieldError, fieldClass } from '@/lib/form-ui'

function PackingSheet() {
  const [sheet, setSheet] = useState<{ day: string; lines: PackingLine[] }>()
  const [day, setDay] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function load() {
    setBusy(true); setSheet(undefined); setError('')
    try {
      const result = await packingSheet(day)
      setSheet(result); setDay(result.day)
    } catch (e) { setError(e instanceof Error ? e.message : 'Check the selected day.') }
    finally { setBusy(false) }
  }
  const product = (line: PackingLine) => [line.name || '#' + line.productId, line.pack || line.unit, '× ' + line.quantity].filter(Boolean).join(' ')
  const content = sheet && <div className="space-y-2 break-words text-sm">
    <h2 className="font-bold">Preparation · {sheet.day}</h2>
    {!sheet.lines.length ? <p>No eligible orders.</p> : <>
      <p>Current pack labels · Check for changes before packing.</p>
      <ul>{packingTotals(sheet.lines).map((line, i) => <li key={i} className="font-semibold">{product(line)}</li>)}</ul>
      <ul>{sheet.lines.map((line, i) => <li key={i} className="border-t py-2">{line.orderNumber} · {line.status === 4 ? 'Preparing' : 'New'} · {product(line)}</li>)}</ul>
    </>}
  </div>
  return <details className="mb-4 space-y-3 rounded-lg border bg-white p-3" onToggle={e => { if (!e.currentTarget.open) setSheet(undefined) }}>
    <summary className="cursor-pointer font-semibold">Daily preparation &amp; packing</summary>
    <div className="flex flex-wrap items-center gap-3 text-sm">
      <label>Order day <input disabled={busy} type="date" className="rounded border p-2" value={day} onChange={e => { setDay(e.target.value); setSheet(undefined) }} /></label>
      <button type="button" disabled={busy} className="min-h-11 rounded border px-3" onClick={load}>{busy ? 'Loading…' : day ? 'Refresh sheet' : 'Show today'}</button>
      {!!sheet?.lines.length && <button type="button" className="min-h-11 underline" onClick={() => window.print()}>Print sheet</button>}
    </div>
    {error && <p role="alert">{error}</p>}
    {content}
    {sheet && createPortal(<div id="packing-print" className="hidden print:block">
      <style>{'@media print { body > :not(#packing-print) { display:none !important } }'}</style>{content}
    </div>, document.body)}
  </details>
}

const adjustmentTypes = [
  { value: '1', label: 'Discount' },
  { value: '2', label: 'Commercial credit (non-statutory)' },
  { value: '3', label: 'Adjustment' },
] as const

type AdjustmentForm = {
  amount: string
  type: string
  reason: string
  note: string
}
type AdjustmentErrors = {
  amount?: string
  reason?: string
}

const emptyAdjustmentForm: AdjustmentForm = {
  amount: '',
  type: '1',
  reason: '',
  note: '',
}

export default function AdminOrdersPage() {
  return (
    <Suspense fallback={<Shell title="Orders"><LoadingState /></Shell>}>
      <AdminOrdersPageContent />
    </Suspense>
  )
}

function AdminOrdersPageContent() {
  const user = useClientUser()
  const [rows, setRows] = useState<AdminOrder[] | null>(null)
  const [err, setErr] = useState<string | null>(null)
  const [status, setStatus] = useState<(typeof fulfillmentFilters)[number][0] | 'Cancellations'>('All')
  const sp = useSearchParams()
  const [toast, setToast] = useState<string | null>(null)
  const [toastLink, setToastLink] = useState<string | null>(null)
  const [cancellationOrderId, setCancellationOrderId] = useState<number | null>(null)
  const [adjustmentModalOrderId, setAdjustmentModalOrderId] = useState<number | null>(null)
  const [adjustments, setAdjustments] = useState<OrderAdjustment[]>([])
  const [adjustmentLoading, setAdjustmentLoading] = useState(false)
  const [adjustmentSaving, setAdjustmentSaving] = useState(false)
  const [adjustmentForm, setAdjustmentForm] = useState<AdjustmentForm>(emptyAdjustmentForm)
  const [adjustmentErrors, setAdjustmentErrors] = useState<AdjustmentErrors>({})
  const [openMenuId, setOpenMenuId] = useState<number | null>(null)
  const [menuAnchor, setMenuAnchor] = useState<HTMLButtonElement | null>(null)
  const [menuPosition, setMenuPosition] = useState({ top: 0, left: 0 })
  const menuRef = useRef<HTMLDivElement | null>(null)
  const token = getToken()

  const positionMenu = useCallback(() => {
    if (!menuAnchor) return

    const anchorRect = menuAnchor.getBoundingClientRect()
    const menuWidth = menuRef.current?.offsetWidth || 144
    const menuHeight = menuRef.current?.offsetHeight || 80
    const gap = 6
    const viewportPadding = 8
    const roomBelow = window.innerHeight - anchorRect.bottom
    const openUpward = roomBelow < menuHeight + gap && anchorRect.top >= menuHeight + gap

    setMenuPosition({
      top: openUpward ? anchorRect.top - menuHeight - gap : anchorRect.bottom + gap,
      left: Math.max(viewportPadding, Math.min(anchorRect.right - menuWidth, window.innerWidth - menuWidth - viewportPadding))
    })
  }, [menuAnchor])

  useLayoutEffect(() => {
    if (openMenuId !== null) positionMenu()
  }, [openMenuId, positionMenu])

  useEffect(() => {
    if (openMenuId === null) return

    const closeOnOutsideClick = (event: MouseEvent) => {
      const target = event.target as Element | null
      if (!target?.closest(`[data-order-menu="${openMenuId}"]`)) {
        setOpenMenuId(null)
        setMenuAnchor(null)
      }
    }
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setOpenMenuId(null)
        setMenuAnchor(null)
      }
    }

    document.addEventListener('mousedown', closeOnOutsideClick)
    document.addEventListener('keydown', closeOnEscape)
    window.addEventListener('resize', positionMenu)
    window.addEventListener('scroll', positionMenu, true)
    return () => {
      document.removeEventListener('mousedown', closeOnOutsideClick)
      document.removeEventListener('keydown', closeOnEscape)
      window.removeEventListener('resize', positionMenu)
      window.removeEventListener('scroll', positionMenu, true)
    }
  }, [openMenuId, positionMenu])

  const loadOrders = useCallback(async () => {
    setErr(null)
    try {
      const data = await apiAdminOrders(status === 'All' || status === 'Cancellations' ? undefined : status, status === 'Cancellations')
      setRows(data)
    } catch (e: any) {
      setErr(e?.message || 'Failed to load orders')
      setRows([])
    }
  }, [status])

  useEffect(() => {
    const created = sp.get('created')
    if (created) {
      try {
        const raw = sessionStorage.getItem('admin_order_created')
        if (raw) {
          const data = JSON.parse(raw)
          const orderId = data.orderId || data.id
          const invoiceId = data.invoiceId || data.InvoiceId
          setToast(`Order #${orderId} created`)
          setToastLink(invoiceId ? `/invoices?orderId=${orderId}` : '/invoices')
          sessionStorage.removeItem('admin_order_created')
        }
      } catch {}
    }

    loadOrders()
  }, [loadOrders, sp])

  useEffect(() => {
    if (!toast) return
    const timer = setTimeout(() => {
      setToast(null)
      setToastLink(null)
    }, 5000)
    return () => clearTimeout(timer)
  }, [toast])

  const filtered = useMemo(() => rows || [], [rows])
  const adjustmentModalOrder = useMemo(
    () => (rows || []).find((o) => o.id === adjustmentModalOrderId) || null,
    [rows, adjustmentModalOrderId]
  )

  const openAdjustmentModal = async (order: AdminOrder) => {
    setAdjustmentModalOrderId(order.id)
    setAdjustmentForm(emptyAdjustmentForm)
    setAdjustmentErrors({})
    setAdjustments([])
    setAdjustmentLoading(true)
    try {
      const data = await apiAdminOrderAdjustments(order.id, token || undefined)
      setAdjustments(data)
    } catch (e: any) {
      setErr(e?.message || 'Failed to load adjustment history')
    } finally {
      setAdjustmentLoading(false)
    }
  }

  const closeAdjustmentModal = () => {
    if (adjustmentSaving) return
    setAdjustmentModalOrderId(null)
    setAdjustmentErrors({})
  }

  const saveAdjustment = async () => {
    if (!adjustmentModalOrder) return
    const amount = Number(adjustmentForm.amount)
    const nextErrors: AdjustmentErrors = {}
    if (!Number.isFinite(amount) || amount <= 0) {
      nextErrors.amount = 'Amount must be greater than 0.'
    }
    if (!adjustmentForm.reason.trim()) {
      nextErrors.reason = 'Reason is required.'
    }
    setAdjustmentErrors(nextErrors)
    if (Object.keys(nextErrors).length > 0) return

    try {
      setAdjustmentSaving(true)
      const created = await apiAdminCreateOrderAdjustment(
        adjustmentModalOrder.id,
        {
          amount,
          type: Number(adjustmentForm.type),
          reason: adjustmentForm.reason.trim(),
          note: adjustmentForm.note.trim() || undefined,
        },
        token || undefined
      )
      setAdjustments((prev) => [created, ...prev])
      await loadOrders()
      setAdjustmentForm(emptyAdjustmentForm)
      setAdjustmentErrors({})
      await showSuccess('Discount adjustment recorded successfully')
    } catch (e: any) {
      const message = e?.message || 'Something went wrong'
      setErr(message)
      await showError(message, 'Adjustment failed')
    } finally {
      setAdjustmentSaving(false)
    }
  }

  if (user === undefined) {
    return <Shell title="Admin - Orders"><LoadingState /></Shell>
  }
  if (!user || user.role?.toLowerCase() !== 'admin') {
    return <Shell title="Admin - Orders"><div className="text-red-600">Not authorized.</div></Shell>
  }

  return (
    <Shell title="Orders">
      <PackingSheet />
      {toast && (
        <div className="fixed top-4 right-4 z-50 max-w-sm rounded-xl bg-[#6FAF3D] text-white px-4 py-2 shadow-lg">
          <div className="font-medium">{toast}</div>
          {toastLink && <Link href={toastLink} className="text-white underline text-sm">View invoice</Link>}
        </div>
      )}

      <div className="mb-4 flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
        <div className="text-sm text-slate-600">{filtered.length} orders</div>
        <div className="flex flex-wrap items-center gap-2">
          <Link href="/payment-exceptions" className="rounded-md border px-3 py-2 text-sm">Payment exceptions</Link>
          <Link href="/orders/new" className="bg-[#6FAF3D] hover:bg-[#5F9B34] text-white px-3 py-2 rounded-md text-sm">New Order</Link>
          <select
            className="border rounded-md px-3 py-2"
            value={status}
            onChange={(e) => setStatus(e.target.value as typeof status)}
          >
            {fulfillmentFilters.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
            <option value="Cancellations">Cancellation requests</option>
          </select>
        </div>
      </div>

      {err && <div className="text-red-600 mb-3">{err}</div>}

      {rows === null ? (
        <LoadingState />
      ) : filtered.length === 0 ? (
        <div className="text-slate-600">No orders found.</div>
      ) : (
        <div className="min-w-0 rounded-xl border bg-white">
          <table role="table" className="block w-full text-sm lg:table lg:table-fixed">
            <thead role="rowgroup" className="sr-only bg-slate-50 text-slate-700 lg:not-sr-only lg:table-header-group">
              <tr>
                <th className="text-left px-3 py-2">Order</th>
                <th className="text-left px-3 py-2">Client</th>
                <th className="text-right px-3 py-2">Amount</th>
                <th className="text-left px-3 py-2">Order Status</th>
                <th className="text-left px-3 py-2">Invoice</th>
                <th className="text-left px-3 py-2">Actions</th>
              </tr>
            </thead>
            <tbody role="rowgroup" className="block lg:table-row-group">
              {filtered.map((o) => {
                const invoiceUi = getInvoiceUi(o)
                const invoiceExists = hasInvoice(o)
                return (
                  <Fragment key={o.id}>
                  <tr role="row" className={`grid grid-cols-2 gap-x-2 border-b p-2 last:border-b-0 lg:table-row lg:border-b-0 lg:border-t lg:p-0 ${getOrderRowClass(o.status)}`}>
                    <td role="cell" className="col-span-2 min-w-0 break-words px-2 py-1 align-top lg:px-3 lg:py-2">
                      <Link href={`/orders/${o.id}`} className="font-semibold hover:underline">{o.orderNumber || `#${o.id}`}</Link>
                      <div className="text-xs text-slate-500">Business date {o.orderDate ? new Date(o.orderDate).toLocaleDateString() : '-'}</div>
                      <div className="text-xs text-slate-500">Created {o.createdAt ? new Date(o.createdAt).toLocaleString() : '-'}</div>
                      {o.hasDeliveryIssue && <Link className="block py-2 font-semibold text-amber-800 underline" href={`/orders/${o.id}`}>Review delivery issue</Link>}
                      {!o.hasActiveCancellation && !o.hasDeliveryIssue && <div className="mt-2"><OrderFulfillmentAction id={o.id} status={o.status} onUpdated={loadOrders} /></div>}
                      <button type="button" aria-expanded={cancellationOrderId === o.id}
                        className="mt-1 min-h-10 font-semibold text-slate-700 underline"
                        onClick={() => setCancellationOrderId(cancellationOrderId === o.id ? null : o.id)}>
                        {o.hasActiveCancellation ? 'Review cancellation' : o.status === 'Cancelled' || o.status === 'Delivered' ? 'Cancellation history' : 'Cancel Order'}
                      </button>
                    </td>
                    <td role="cell" className="min-w-0 break-words px-2 py-1 align-top lg:px-3 lg:py-2">
                      <span className="block text-xs text-slate-500 lg:hidden">Client</span>
                      <div>{o.clientName || '-'}</div>
                    </td>
                    <td role="cell" className="min-w-0 break-words px-2 py-1 text-right align-top lg:px-3 lg:py-2">
                      <span className="block text-xs text-slate-500 lg:hidden">Amount</span>
                      <div className="font-semibold">{formatInr(o.adjustedTotalAmount ?? o.totalAmount ?? 0)}</div>
                      {(o.adjustmentTotal || 0) > 0 && <div className="text-xs text-slate-500">Discounts {formatInr(o.adjustmentTotal || 0)}</div>}
                      <div className="text-xs text-slate-500">Cash {formatInr(o.amountPaid || 0)}</div>
                      {(o.appliedCreditAmount || 0) > 0 && <div className="text-xs text-slate-500">Credit {formatInr(o.appliedCreditAmount || 0)}</div>}
                    </td>
                    <td role="cell" className="min-w-0 break-words px-2 py-1 align-top lg:px-3 lg:py-2">
                      <Badge tone={getOrderStatusTone(o.status)}>{fulfillmentLabel(o.status, o.invoiceStatus)}</Badge>
                    </td>
                    <td role="cell" className="min-w-0 break-words px-2 py-1 align-top lg:px-3 lg:py-2">
                      <div className="flex flex-col items-start gap-1">
                        <Badge tone={invoiceUi.tone}>{invoiceUi.label}</Badge>
                        <div className={getDueAmountClass(invoiceUi.due)}>Due {formatInr(invoiceUi.due)}</div>
                        {(o.adjustmentCount || 0) > 0 && <div className="text-xs text-slate-500">{o.adjustmentCount} adjustment{o.adjustmentCount === 1 ? '' : 's'}</div>}
                      </div>
                    </td>
                    <td role="cell" className="col-span-2 min-w-0 break-words px-2 py-1 align-top lg:px-3 lg:py-2">
                      <div className="flex flex-wrap items-center gap-1.5">
                        <Link
                          href={`/orders/${o.id}`}
                          title="View order details"
                          aria-label={`View order details for ${o.orderNumber || `order ${o.id}`}`}
                          className="inline-flex h-8 items-center justify-center rounded-md bg-[#6FAF3D] px-3 text-xs font-medium text-white transition-colors hover:bg-[#5F9B34]"
                        >
                          View Order
                        </Link>
                        {invoiceExists && (
                          <Link
                            href={`/invoices?orderId=${o.id}`}
                            title="View invoice"
                            aria-label={`View invoice for ${o.orderNumber || `order ${o.id}`}`}
                            className="inline-flex h-8 items-center justify-center rounded-md bg-[#2B7CBF] px-3 text-xs font-medium text-white transition-colors hover:bg-[#236aa3]"
                          >
                            View Invoice
                          </Link>
                        )}
                        <div data-order-menu={o.id}>
                          <button
                            type="button"
                            aria-haspopup="menu"
                            aria-expanded={openMenuId === o.id}
                            aria-controls={`order-actions-${o.id}`}
                            className="inline-flex h-8 items-center justify-center rounded-md border border-slate-200 bg-white/80 px-2.5 text-xs font-medium text-slate-600 transition-colors hover:bg-slate-100"
                            onClick={(event) => {
                              if (openMenuId === o.id) {
                                setOpenMenuId(null)
                                setMenuAnchor(null)
                                return
                              }
                              setMenuAnchor(event.currentTarget)
                              setOpenMenuId(o.id)
                            }}
                          >
                            More
                          </button>
                          {openMenuId === o.id && createPortal(
                          <div
                            ref={menuRef}
                            id={`order-actions-${o.id}`}
                            role="menu"
                            data-order-menu={o.id}
                            className="fixed z-50 w-36 rounded-md border border-slate-200 bg-white p-1 text-xs shadow-lg"
                            style={{ top: menuPosition.top, left: menuPosition.left }}
                          >
                            <button
                              type="button"
                              role="menuitem"
                              onClick={() => { setOpenMenuId(null); openAdjustmentModal(o) }}
                              title={o.status === 'Delivered' ? 'Add discount adjustment' : 'Adjustment history'}
                              aria-label={`Adjustment history for ${o.orderNumber || `order ${o.id}`}`}
                              className="block w-full rounded px-2 py-1.5 text-left font-medium text-amber-700 transition-colors hover:bg-amber-50"
                            >
                              Adjustments
                            </button>
                          </div>,
                          document.body
                          )}
                        </div>
                      </div>
                    </td>
                  </tr>
                  {cancellationOrderId === o.id && <tr role="row" className="block lg:table-row"><td role="cell" colSpan={6} className="block min-w-0 border-t bg-white p-3 lg:table-cell">
                    <div className="max-w-xl"><OrderCancellationPanel orderId={o.id} onChanged={loadOrders} /></div>
                  </td></tr>}
                  </Fragment>
                )
              })}
            </tbody>
          </table>
        </div>
      )}

      {adjustmentModalOrder && (
        <div className="fixed inset-0 z-50 overflow-y-auto bg-black/40 px-4 py-6" onClick={closeAdjustmentModal}>
          <div className="mx-auto mt-10 w-full max-w-2xl rounded-xl border bg-white p-5 shadow-xl" onClick={(e) => e.stopPropagation()}>
            <div className="flex items-start justify-between gap-4">
              <div>
                <h3 className="text-lg font-semibold">Order Adjustments</h3>
                <p className="mt-1 text-sm text-slate-600">{adjustmentModalOrder.orderNumber || `Order #${adjustmentModalOrder.id}`}</p>
              </div>
              <button type="button" aria-label="Close" onClick={closeAdjustmentModal} className="text-slate-500 hover:text-slate-700 text-2xl leading-none">&times;</button>
            </div>

            <div className="mt-4 grid gap-3 rounded-lg bg-slate-50 p-3 text-sm sm:grid-cols-2">
              <div className="flex items-center justify-between gap-4 sm:block">
                <span className="text-slate-500">Original total</span>
                <div className="font-medium">{formatInr(adjustmentModalOrder.totalAmount || 0)}</div>
              </div>
              <div className="flex items-center justify-between gap-4 sm:block">
                <span className="text-slate-500">Adjustments</span>
                <div className="font-medium">{formatInr(adjustmentModalOrder.adjustmentTotal || 0)}</div>
              </div>
              <div className="flex items-center justify-between gap-4 sm:block">
                <span className="text-slate-500">Adjusted total</span>
                <div className="font-medium">{formatInr(adjustmentModalOrder.adjustedTotalAmount ?? adjustmentModalOrder.totalAmount ?? 0)}</div>
              </div>
              <div className="flex items-center justify-between gap-4 sm:block">
                <span className="text-slate-500">Settled</span>
                <div className="font-medium">{formatInr(adjustmentModalOrder.settledAmount ?? ((adjustmentModalOrder.amountPaid || 0) + (adjustmentModalOrder.appliedCreditAmount || 0)))}</div>
              </div>
            </div>

            {adjustmentModalOrder.status !== 'Delivered' && (
              <div className="mt-4 rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-sm text-amber-800">
                Discount adjustments can only be added to delivered orders. History remains visible below.
              </div>
            )}

            {adjustmentModalOrder.status === 'Delivered' && (
              <div className="mt-5 rounded-xl border p-4">
                <h4 className="font-medium">Add discount adjustment</h4>
                <div className="mt-3 grid gap-3 sm:grid-cols-2">
                  <div>
                    <label className="mb-1 block text-sm">Type</label>
                    <select
                      className="w-full rounded-md border px-3 py-2"
                      value={adjustmentForm.type}
                      onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, type: e.target.value }))}
                      disabled={adjustmentSaving}
                    >
                      {adjustmentTypes.map((option) => (
                        <option key={option.value} value={option.value}>{option.label}</option>
                      ))}
                    </select>
                  </div>
                  <div>
                    <label className="mb-1 block text-sm">Amount</label>
                    <input
                      type="number"
                      step="0.01"
                      className={fieldClass(!!adjustmentErrors.amount)}
                      value={adjustmentForm.amount}
                      onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, amount: e.target.value }))}
                      disabled={adjustmentSaving}
                    />
                    <FieldError error={adjustmentErrors.amount} />
                  </div>
                  <div className="sm:col-span-2">
                    <label className="mb-1 block text-sm">Reason</label>
                    <input
                      className={fieldClass(!!adjustmentErrors.reason)}
                      value={adjustmentForm.reason}
                      onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, reason: e.target.value }))}
                      disabled={adjustmentSaving}
                    />
                    <FieldError error={adjustmentErrors.reason} />
                  </div>
                  <div className="sm:col-span-2">
                    <label className="mb-1 block text-sm">Note</label>
                    <textarea
                      rows={3}
                      className="w-full rounded-md border px-3 py-2"
                      value={adjustmentForm.note}
                      onChange={(e) => setAdjustmentForm((prev) => ({ ...prev, note: e.target.value }))}
                      disabled={adjustmentSaving}
                    />
                  </div>
                </div>
                <div className="mt-4 flex justify-end">
                  <button
                    type="button"
                    onClick={saveAdjustment}
                    disabled={adjustmentSaving}
                    className="rounded-md bg-[#6FAF3D] px-4 py-2 text-sm text-white hover:bg-[#5F9B34] disabled:opacity-60"
                  >
                    {adjustmentSaving ? 'Saving...' : 'Save adjustment'}
                  </button>
                </div>
              </div>
            )}

            <div className="mt-5 rounded-xl border p-4">
              <h4 className="font-medium">Adjustment history</h4>
              {adjustmentLoading ? (
                <div className="mt-3"><LoadingState /></div>
              ) : adjustments.length === 0 ? (
                <div className="mt-3 text-sm text-slate-500">No adjustments recorded yet.</div>
              ) : (
                <div className="mt-3 space-y-3">
                  {adjustments.map((adjustment) => (
                    <div key={adjustment.id} className="rounded-lg border border-slate-200 p-3 text-sm">
                      <div className="flex flex-col gap-1 sm:flex-row sm:items-center sm:justify-between">
                        <div className="font-medium">{adjustment.type} {formatInr(adjustment.amount)}</div>
                        <div className="text-xs text-slate-500">{adjustment.createdUtc ? new Date(adjustment.createdUtc).toLocaleString() : '-'}</div>
                      </div>
                      <div className="mt-1 text-slate-600">{adjustment.reason}</div>
                      {adjustment.note && <div className="mt-1 text-slate-500">{adjustment.note}</div>}
                      {adjustment.invoiceNumber && <div className="mt-1 text-xs text-slate-500">Invoice {adjustment.invoiceNumber}</div>}
                    </div>
                  ))}
                </div>
              )}
            </div>
          </div>
        </div>
      )}
    </Shell>
  )
}

function Shell({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <div className="landing">
      <main className="max-w-6xl mx-auto px-4 py-8">
        <div className="mb-6 flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
          <h1 className="text-2xl font-bold">{title}</h1>
          <Link href="/" className="text-[#2B7CBF]">Back to dashboard</Link>
        </div>
        {children}
      </main>
    </div>
  )
}

function Badge({ children, tone = 'gray' }: { children: React.ReactNode; tone?: 'gray' | 'green' | 'amber' | 'red' }) {
  const colors =
    tone === 'green'
      ? 'bg-green-100 text-green-800'
      : tone === 'red'
      ? 'bg-red-100 text-red-800'
      : tone === 'amber'
      ? 'bg-amber-100 text-amber-800'
      : 'bg-slate-100 text-slate-700'
  return <span className={`inline-flex px-2 py-1 rounded-full text-xs font-medium ${colors}`}>{children}</span>
}

function formatInr(value: number) {
  return 'INR ' + Number(value || 0).toLocaleString('en-IN')
}

function normalizeInvoiceLabel(raw: string | undefined) {
  const normalized = String(raw || '').trim().toLowerCase()
  if (normalized === 'paid') return 'Paid'
  if (normalized === 'partiallypaid' || normalized === 'partially_paid' || normalized === 'partially paid') return 'Partially Paid'
  if (normalized === 'unpaid') return 'Unpaid'
  return 'Unpaid'
}

function getOrderStatusTone(raw: string | undefined): 'gray' | 'green' | 'red' {
  const status = String(raw || '').trim().toLowerCase()
  if (status === 'delivered') return 'green'
  if (status === 'cancelled' || status === 'canceled') return 'red'
  return 'gray'
}

function getOrderRowClass(raw: string | undefined) {
  const status = String(raw || '').trim().toLowerCase()
  if (status === 'delivered') return 'bg-green-50/60 hover:bg-green-50'
  if (status === 'pending') return 'bg-amber-50/60 hover:bg-amber-50'
  if (status === 'cancelled') return 'bg-rose-50/60 hover:bg-rose-50'
  return 'bg-white hover:bg-slate-50'
}

function getInvoiceUi(order: AdminOrder): { label: string; tone: 'gray' | 'green' | 'amber'; due: number } {
  const total = Number(order.adjustedTotalAmount ?? order.totalAmount ?? 0)
  const paid = Number(order.amountPaid || 0)
  const appliedCredit = Number(order.appliedCreditAmount || 0)
  const settled = Number(order.settledAmount || (paid + appliedCredit))
  const due = Math.max(total - settled, 0)

  if (total > 0) {
    if (due <= 0) return { label: 'Paid', tone: 'green', due }
    if (settled > 0) return { label: 'Partially Paid', tone: 'amber', due }
    return { label: 'Unpaid', tone: 'gray', due }
  }

  const label = normalizeInvoiceLabel(order.invoiceStatus)
  const tone = label === 'Paid' ? 'green' : label === 'Partially Paid' ? 'amber' : 'gray'
  return { label, tone, due }
}

function getDueAmountClass(due: number) {
  if (due > 0) {
    return 'inline-flex rounded-full bg-rose-50 px-2 py-0.5 text-xs font-semibold text-rose-700 ring-1 ring-rose-100'
  }

  return 'text-xs text-slate-500'
}

function hasInvoice(order: AdminOrder) {
  return Boolean(String(order.invoiceStatus || '').trim())
}
