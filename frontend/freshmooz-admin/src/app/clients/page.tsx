"use client"
import LoadingState from '@/components/LoadingState'

import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import Link from 'next/link'
import {
  apiAdminClients,
  apiAdminCreateClient,
  apiAdminUpdateClient,
  apiAdminDeleteClient,
  apiAdminRestoreClient,
  apiAdminClientAddresses,
  apiAdminCreateClientAddress,
  apiAdminUpdateClientAddress,
  apiAdminDeleteClientAddress,
  apiAdminClientCreditBalances,
  apiAdminClientCreditBalance,
  apiAdminClientCreditLedger,
  apiAdminRecordAdvancePayment,
  apiAdminPreviewConsolidatedInvoice,
  apiAdminCreateConsolidatedInvoice,
  type AdminClient,
  type ClientAddress,
  type ClientCreditBalance,
  type ClientAccountTransaction,
  type ConsolidatedInvoice
} from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'
import { confirmAction, showError, showSuccess } from '@/lib/alert'
import { FieldError, fieldClass, isBlank, isEmail } from '@/lib/form-ui'

const clientTypes = ['Regular', 'VIP', 'Wholesale']

type ClientForm = {
  name: string
  referenceName: string
  companyName: string
  gstin: string
  email: string
  phoneNumber: string
  clientType: string
  isActive: boolean
  billingMode: number
  billingFrequency: number
  billingDay: string
  paymentTermsDays: string
  notes: string
}

type ClientFormErrors = {
  name?: string
  email?: string
  phoneNumber?: string
  billingFrequency?: string
  billingDay?: string
  paymentTermsDays?: string
}

type AdvanceForm = {
  amount: string
  paymentMethod: string
  effectiveDate: string
  referenceNumber: string
  note: string
}

type AdvanceFormErrors = {
  amount?: string
  effectiveDate?: string
  note?: string
}

type AddressForm = {
  id?: number
  label: string
  name: string
  phone: string
  addressLine1: string
  addressLine2: string
  city: string
  state: string
  postalCode: string
  country: string
  isDefault: boolean
}

const emptyForm: ClientForm = {
  name: '',
  referenceName: '',
  companyName: '',
  gstin: '',
  email: '',
  phoneNumber: '',
  clientType: 'Regular',
  isActive: true,
  billingMode: 1,
  billingFrequency: 2,
  billingDay: '',
  paymentTermsDays: '',
  notes: ''
}

const emptyAdvanceForm: AdvanceForm = {
  amount: '',
  paymentMethod: '1',
  effectiveDate: todayInput(),
  referenceNumber: '',
  note: ''
}

const emptyAddress: AddressForm = {
  label: 'Home',
  name: '',
  phone: '',
  addressLine1: '',
  addressLine2: '',
  city: 'Gurugram',
  state: 'Haryana',
  postalCode: '',
  country: 'India',
  isDefault: false
}

function billingFormErrors(form: ClientForm): ClientFormErrors {
  if (form.billingMode !== 2) return {}

  const errors: ClientFormErrors = {}
  if (form.billingFrequency !== 1 && form.billingFrequency !== 2) {
    errors.billingFrequency = 'Billing Frequency is required.'
  }

  if (form.billingFrequency === 2) {
    const billingDay = Number(form.billingDay)
    if (!form.billingDay.trim()) {
      errors.billingDay = 'Invoice Generation Day is required.'
    } else if (!Number.isInteger(billingDay) || billingDay < 1 || billingDay > 28) {
      errors.billingDay = 'Enter a whole number from 1 to 28.'
    }
  }

  if (form.paymentTermsDays.trim()) {
    const paymentTermsDays = Number(form.paymentTermsDays)
    if (!Number.isInteger(paymentTermsDays) || paymentTermsDays < 1 || paymentTermsDays > 365) {
      errors.paymentTermsDays = 'Enter a whole number from 1 to 365.'
    }
  }

  return errors
}

export default function ClientsPage() {
  const user = useClientUser()
  const token = getToken() || undefined
  const [rows, setRows] = useState<AdminClient[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [query, setQuery] = useState('')
  const [focusId, setFocusId] = useState<number | null>(null)
  const [showInactive, setShowInactive] = useState(false)
  const [open, setOpen] = useState(false)
  const [saving, setSaving] = useState(false)
  const [editing, setEditing] = useState<AdminClient | null>(null)
  const [form, setForm] = useState<ClientForm>({ ...emptyForm })
  const [formErrors, setFormErrors] = useState<ClientFormErrors>({})
  const [addresses, setAddresses] = useState<AddressForm[]>([])
  const [removedAddressIds, setRemovedAddressIds] = useState<number[]>([])
  const [addressLoading, setAddressLoading] = useState(false)
  const [creditBalances, setCreditBalances] = useState<Record<number, number>>({})
  const [outstandingBalances, setOutstandingBalances] = useState<Record<number, number>>({})
  const [advanceClient, setAdvanceClient] = useState<AdminClient | null>(null)
  const [advanceForm, setAdvanceForm] = useState<AdvanceForm>({ ...emptyAdvanceForm })
  const [advanceErrors, setAdvanceErrors] = useState<AdvanceFormErrors>({})
  const [advanceSaving, setAdvanceSaving] = useState(false)
  const [ledgerClient, setLedgerClient] = useState<AdminClient | null>(null)
  const [ledgerRows, setLedgerRows] = useState<ClientAccountTransaction[]>([])
  const [ledgerLoading, setLedgerLoading] = useState(false)
  const [invoiceClient, setInvoiceClient] = useState<AdminClient | null>(null)
  const [invoiceFromDate, setInvoiceFromDate] = useState('')
  const [invoiceToDate, setInvoiceToDate] = useState(todayInput())
  const [invoicePreview, setInvoicePreview] = useState<ConsolidatedInvoice | null>(null)
  const [invoiceLoading, setInvoiceLoading] = useState(false)
  const [invoiceGenerating, setInvoiceGenerating] = useState(false)
  const [openMenuId, setOpenMenuId] = useState<number | null>(null)
  const [menuAnchor, setMenuAnchor] = useState<HTMLButtonElement | null>(null)
  const [menuPosition, setMenuPosition] = useState({ top: 0, left: 0 })
  const billingErrors = billingFormErrors(form)
  const menuRef = useRef<HTMLDivElement | null>(null)

  const positionMenu = useCallback(() => {
    if (!menuAnchor) return

    const anchorRect = menuAnchor.getBoundingClientRect()
    const menuWidth = menuRef.current?.offsetWidth || 144
    const menuHeight = menuRef.current?.offsetHeight || 120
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

    window.addEventListener('resize', positionMenu)
    window.addEventListener('scroll', positionMenu, true)
    return () => {
      window.removeEventListener('resize', positionMenu)
      window.removeEventListener('scroll', positionMenu, true)
    }
  }, [openMenuId, positionMenu])

  const load = useCallback(async () => {
    setError(null)
    try {
      const [data, balances] = await Promise.all([
        apiAdminClients(token, showInactive),
        apiAdminClientCreditBalances(token)
      ])
      setRows(data)
      setCreditBalances(Object.fromEntries((balances || []).map((item: ClientCreditBalance) => [item.clientId, Number(item.availableCredit || 0)])))
      setOutstandingBalances(Object.fromEntries((balances || []).map((item: ClientCreditBalance) => [item.clientId, Number(item.outstandingAmount || 0)])))
    } catch (e: any) {
      setError(e?.message || 'Failed to load clients')
      setRows([])
      setCreditBalances({})
      setOutstandingBalances({})
    }
  }, [token, showInactive])

  useEffect(() => {
    load()
  }, [load])

  useEffect(() => {
    if (openMenuId === null) return

    const closeOnOutsideClick = (event: MouseEvent) => {
      const target = event.target as Element | null
      if (!target?.closest(`[data-client-menu="${openMenuId}"]`)) {
        setOpenMenuId(null)
      }
    }
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setOpenMenuId(null)
    }

    document.addEventListener('mousedown', closeOnOutsideClick)
    document.addEventListener('keydown', closeOnEscape)
    return () => {
      document.removeEventListener('mousedown', closeOnOutsideClick)
      document.removeEventListener('keydown', closeOnEscape)
    }
  }, [openMenuId])

  const normalizedPhone = normalizePhone(form.phoneNumber)

  const duplicatePhoneClient = useMemo(() => {
    if (!normalizedPhone || !rows) return null
    return rows.find(c => {
      if (editing && c.id === editing.id) return false
      return normalizePhone(c.phoneNumber || '') === normalizedPhone
    }) || null
  }, [rows, normalizedPhone, editing])

  const similarNameClient = useMemo(() => {
    const currentName = normalizeName(form.name)
    if (!currentName || !rows) return null
    return rows.find(c => {
      if (editing && c.id === editing.id) return false
      return normalizeName(c.name || '') === currentName
    }) || null
  }, [rows, form.name, editing])

  useEffect(() => {
    const requested = Number(new URLSearchParams(window.location.search).get('clientId'))
    if (Number.isSafeInteger(requested) && requested > 0) setFocusId(requested)
  }, [])

  const filtered = useMemo(() => {
    const list = rows || []
    if (focusId) return list.filter(client => client.id === focusId)
    if (!query.trim()) return list
    const q = query.trim().toLowerCase()
    return list.filter(c =>
      String(c.name || '').toLowerCase().includes(q) ||
      String(c.referenceName || '').toLowerCase().includes(q) ||
      String(c.companyName || '').toLowerCase().includes(q) ||
      String(c.email || '').toLowerCase().includes(q) ||
      String(c.phoneNumber || '').toLowerCase().includes(q)
    )
  }, [rows, query, focusId])

  if (user === undefined) {
    return <Shell title="Clients"><LoadingState /></Shell>
  }
  if (!user || user.role?.toLowerCase() !== 'admin') {
    return <Shell title="Clients"><div className="text-red-600">Not authorized.</div></Shell>
  }

  const openCreate = () => {
    setEditing(null)
    setForm({ ...emptyForm })
    setFormErrors({})
    setAddresses([])
    setRemovedAddressIds([])
    setOpen(true)
  }

  const openEdit = async (client: AdminClient) => {
    setEditing(client)
    setFormErrors({})
    setForm({
      name: client.name || '',
      referenceName: client.referenceName || client.name || '',
      companyName: client.companyName || '',
      gstin: client.gstin || '',
      email: client.email || '',
      phoneNumber: client.phoneNumber || '',
      clientType: client.clientType || 'Regular',
      isActive: client.isActive ?? true,
      billingMode: client.billingMode ?? 1,
      billingFrequency: client.billingFrequency ?? 2,
      billingDay: client.billingDay == null ? '' : String(client.billingDay),
      paymentTermsDays: client.paymentTermsDays == null ? '' : String(client.paymentTermsDays),
      notes: client.notes || ''
    })
    setRemovedAddressIds([])
    setAddressLoading(true)
    try {
      const list = await apiAdminClientAddresses(client.id, token)
      setAddresses((list || []).map(mapAddressToForm))
    } catch (e: any) {
      setAddresses([])
      setError(e?.message || 'Failed to load addresses')
    } finally {
      setAddressLoading(false)
    }
    setOpen(true)
  }

  const setDefaultAddress = (index: number) => {
    setAddresses(prev => prev.map((a, i) => ({ ...a, isDefault: i === index })))
  }

  const addAddressRow = () => {
    setAddresses(prev => [...prev, { ...emptyAddress }])
  }

  const removeAddressRow = (index: number) => {
    setAddresses(prev => {
      const next = [...prev]
      const removed = next.splice(index, 1)
      if (removed[0]?.id) {
        setRemovedAddressIds(ids => [...ids, removed[0].id as number])
      }
      return next
    })
  }

  const persistAddresses = async (clientId: number) => {
    for (const id of removedAddressIds) {
      await apiAdminDeleteClientAddress(clientId, id, token)
    }

    for (const addr of addresses) {
      if (!addr.addressLine1.trim()) {
        continue
      }
      const payload = {
        label: addr.label || 'Home',
        name: addr.name || form.name,
        phone: addr.phone || form.phoneNumber,
        addressLine1: addr.addressLine1,
        addressLine2: addr.addressLine2 || '',
        city: addr.city || 'Gurugram',
        state: addr.state || 'Haryana',
        postalCode: addr.postalCode,
        country: addr.country || 'India',
        isDefault: addr.isDefault
      }
      if (addr.id) {
        await apiAdminUpdateClientAddress(clientId, addr.id, payload, token)
      } else {
        await apiAdminCreateClientAddress(clientId, payload, token)
      }
    }
  }

  const saveClient = async (e: React.FormEvent) => {
    e.preventDefault()
    const nextErrors: ClientFormErrors = { ...billingErrors }
    if (isBlank(form.name)) nextErrors.name = 'Name is required.'
    if (form.email.trim() && !isEmail(form.email.trim())) nextErrors.email = 'Enter a valid email address.'
    if (duplicatePhoneClient) nextErrors.phoneNumber = `Phone number already belongs to ${duplicatePhoneClient.name}.`
    setFormErrors(nextErrors)
    if (Object.keys(nextErrors).length) return

    setSaving(true)
    setError(null)

    const payload = {
      name: form.name.trim(),
      referenceName: (form.referenceName || form.name).trim(),
      companyName: form.companyName.trim() || null,
      gstin: form.gstin.trim() || null,
      email: form.email.trim() || null,
      phoneNumber: form.phoneNumber.trim() || null,
      clientType: form.clientType || 'Regular',
      isActive: form.isActive,
      billingMode: form.billingMode,
      billingFrequency: form.billingFrequency,
      billingDay: form.billingMode === 2 && form.billingDay ? Number(form.billingDay) : null,
      paymentTermsDays: form.paymentTermsDays ? Number(form.paymentTermsDays) : null,
      notes: form.notes.trim() || null
    }

    try {
      if (editing) {
        const updated: AdminClient = {
          ...editing,
          ...payload,
          referenceName: payload.referenceName || editing.referenceName,
          updatedAt: new Date().toISOString()
        }
        await apiAdminUpdateClient(editing.id, updated, token)
        await persistAddresses(editing.id)
        setRows(prev => prev ? prev.map(r => r.id === editing.id ? updated : r) : prev)
        await showSuccess('Operation completed successfully')
      } else {
        const created = await apiAdminCreateClient(payload as any, token)
        await persistAddresses(created.id)
        setRows(prev => prev ? [created, ...prev] : [created])
        await showSuccess('Operation completed successfully')
      }
      setOpen(false)
    } catch (e: any) {
      const message = e?.message || 'Something went wrong'
      if (message.toLowerCase().includes('phone number already exists')) {
        setFormErrors(prev => ({ ...prev, phoneNumber: message }))
      }
      setError(message)
      await showError(message, 'Save failed')
    } finally {
      setSaving(false)
    }
  }

  const archiveClient = async (client: AdminClient) => {
    const confirmed = await confirmAction({
      title: 'Archive client',
      text: `Archive ${client.name}? You can restore this client later.`,
      confirmText: 'Archive',
      cancelText: 'Cancel',
    })
    if (!confirmed) return

    setError(null)
    try {
      await apiAdminDeleteClient(client.id, token)
      setRows(prev => prev ? prev.filter(r => r.id !== client.id) : prev)
      await showSuccess('Operation completed successfully')
    } catch (e: any) {
      const message = e?.message || 'Something went wrong'
      setError(message)
      await showError(message, 'Archive failed')
    }
  }

  const restoreClient = async (client: AdminClient) => {
    setError(null)
    try {
      await apiAdminRestoreClient(client.id, token)
      setRows(prev => prev ? prev.map(r => r.id === client.id ? { ...r, isActive: true } : r) : prev)
      await showSuccess('Operation completed successfully')
    } catch (e: any) {
      const message = e?.message || 'Something went wrong'
      setError(message)
      await showError(message, 'Restore failed')
    }
  }

  const openAdvanceModal = (client: AdminClient) => {
    setAdvanceClient(client)
    setAdvanceForm({ ...emptyAdvanceForm })
    setAdvanceErrors({})
    setError(null)
  }

  const openLedgerModal = async (client: AdminClient) => {
    setLedgerClient(client)
    setLedgerRows([])
    setLedgerLoading(true)
    setError(null)
    try {
      const rows = await apiAdminClientCreditLedger(client.id, token)
      setLedgerRows(rows)
    } catch (e: any) {
      setError(e?.message || 'Failed to load client credit ledger')
    } finally {
      setLedgerLoading(false)
    }
  }

  const openInvoiceModal = (client: AdminClient) => {
    const now = new Date()
    setInvoiceClient(client)
    setInvoiceFromDate(`${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-01`)
    setInvoiceToDate(todayInput())
    setInvoicePreview(null)
    setError(null)
  }

  const previewInvoice = async () => {
    if (!invoiceClient || !invoiceFromDate || !invoiceToDate) return
    if (invoiceFromDate > invoiceToDate) {
      await showError('From Date must be on or before To Date.', 'Invalid date range')
      return
    }
    setInvoiceLoading(true)
    try {
      setInvoicePreview(await apiAdminPreviewConsolidatedInvoice(invoiceClient.id, invoiceFromDate, invoiceToDate, token))
    } catch (e: any) {
      await showError(e?.message || 'Failed to preview consolidated invoice', 'Preview failed')
    } finally {
      setInvoiceLoading(false)
    }
  }

  const generateInvoice = async () => {
    if (!invoiceClient || !invoicePreview) return
    const confirmed = await confirmAction({
      title: 'Generate consolidated invoice',
      text: `Generate one invoice for ${invoicePreview.lines.length ? new Set(invoicePreview.lines.map(line => line.orderId)).size : 0} eligible orders totalling ${formatInr(invoicePreview.totalAmount)}?`,
      confirmText: 'Generate Invoice',
      cancelText: 'Cancel'
    })
    if (!confirmed) return
    setInvoiceGenerating(true)
    try {
      const created = await apiAdminCreateConsolidatedInvoice(invoiceClient.id, invoiceFromDate, invoiceToDate, token)
      setInvoiceClient(null)
      await showSuccess(`Invoice ${created.invoiceNumber || ''} generated successfully`.trim())
    } catch (e: any) {
      await showError(e?.message || 'Failed to generate consolidated invoice', 'Generation failed')
    } finally {
      setInvoiceGenerating(false)
    }
  }

  const saveAdvancePayment = async () => {
    if (!advanceClient) return

    const nextErrors: AdvanceFormErrors = {}
    const amount = Number(advanceForm.amount)
    if (!Number.isFinite(amount) || amount <= 0) nextErrors.amount = 'Amount must be greater than 0.'
    if (!advanceForm.effectiveDate) {
      nextErrors.effectiveDate = 'Payment date is required.'
    } else if (advanceForm.effectiveDate > todayInput()) {
      nextErrors.effectiveDate = 'Future-dated advance payments are not allowed.'
    } else if (advanceForm.effectiveDate < backdateMin()) {
      nextErrors.effectiveDate = 'Backdated advance payments older than 7 days are not allowed.'
    }
    if (advanceForm.effectiveDate < todayInput() && !advanceForm.note.trim()) {
      nextErrors.note = 'Backdated advance payments require a note.'
    }
    setAdvanceErrors(nextErrors)
    if (Object.keys(nextErrors).length) return

    setAdvanceSaving(true)
    try {
      await apiAdminRecordAdvancePayment(advanceClient.id, {
        amount,
        paymentMethod: Number(advanceForm.paymentMethod),
        effectiveDate: advanceForm.effectiveDate,
        referenceNumber: advanceForm.referenceNumber || undefined,
        note: advanceForm.note || undefined
      }, token)
      const updatedBalance = await apiAdminClientCreditBalance(advanceClient.id, token)
      setCreditBalances(prev => ({ ...prev, [advanceClient.id]: Number(updatedBalance.availableCredit || 0) }))
      setOutstandingBalances(prev => ({ ...prev, [advanceClient.id]: Number(updatedBalance.outstandingAmount || 0) }))
      setAdvanceClient(null)
      await showSuccess('Advance payment recorded successfully')
    } catch (e: any) {
      const message = e?.message || 'Something went wrong'
      setError(message)
      await showError(message, 'Advance payment failed')
    } finally {
      setAdvanceSaving(false)
    }
  }

  return (
    <Shell title="Clients">
      <div className="mb-4 flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
        <div className="flex min-w-0 flex-1 flex-col gap-3 sm:flex-row sm:items-center">
          <label className="inline-flex shrink-0 items-center gap-2 text-sm font-medium text-slate-700">
            <input className="h-4 w-4 rounded border-slate-300 accent-[#6FAF3D]" type="checkbox" checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} />
            Show inactive
          </label>
          <input
            type="search"
            aria-label="Search clients"
            className="w-full rounded-md border border-slate-300 px-3 py-2 text-sm outline-none placeholder:text-slate-400 focus:border-[#6FAF3D] focus:ring-2 focus:ring-[#6FAF3D]/20 sm:max-w-md"
            placeholder="Search by name, company, email, or phone"
            value={query}
            onChange={(e) => { setFocusId(null); setQuery(e.target.value) }}
          />
        </div>
        <button
          className="shrink-0 rounded-md bg-[#6FAF3D] px-4 py-2 text-sm font-medium text-white hover:bg-[#5F9B34] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#6FAF3D] focus-visible:ring-offset-2"
          onClick={openCreate}
        >
          Add Client
        </button>
      </div>

      {error && <div className="text-red-600 mb-3">{error}</div>}

      {rows === null ? (
        <LoadingState />
      ) : filtered.length === 0 ? (
        <div className="text-slate-600">No clients found.</div>
      ) : (
        <div className="overflow-auto rounded-xl border border-slate-200 bg-white shadow-sm">
          <table className="min-w-full text-sm">
            <thead className="bg-slate-50 text-slate-700">
              <tr>
                <th className="px-4 py-2.5 text-left font-semibold">Client</th>
                <th className="px-4 py-2.5 text-left font-semibold">Contact</th>
                <th className="px-4 py-2.5 text-left font-semibold">Company / Type</th>
                <th className="px-4 py-2.5 text-right font-semibold">Credit</th>
                <th className="px-4 py-2.5 text-left font-semibold">Actions</th>
              </tr>
            </thead>
            <tbody>
              {filtered.map((c) => (
                <tr key={c.id} className={`border-t border-slate-200 ${c.isActive ? 'bg-white' : 'bg-slate-50/80 text-slate-600'}`}>
                  <td className="px-4 py-3 align-top">
                    <div className="flex items-center gap-2">
                      <span className={`font-semibold ${c.isActive ? 'text-slate-900' : 'text-slate-700'}`}>{c.name}</span>
                      {!c.isActive && <span className="rounded-full bg-slate-200 px-2 py-0.5 text-[11px] font-medium text-slate-600">Inactive</span>}
                    </div>
                    {c.referenceName && <div className="mt-0.5 text-xs text-slate-500">Ref: {c.referenceName}</div>}
                  </td>
                  <td className="px-4 py-3 align-top">
                    <div className="text-slate-800">{c.email || '-'}</div>
                    {c.phoneNumber && <div className="mt-0.5 text-xs text-slate-500">{c.phoneNumber}</div>}
                  </td>
                  <td className="px-4 py-3 align-top">
                    <div className="text-slate-800">{c.companyName || '-'}</div>
                    <div className="mt-0.5 text-xs text-slate-500">{c.clientType || 'Regular'}</div>
                  </td>
                  <td className="px-4 py-3 text-right align-top font-semibold">
                    <div className="flex flex-col items-end gap-0.5">
                      {(outstandingBalances[c.id] || 0) > 0 && (
                        <span className="text-red-600">Outstanding {formatInr(outstandingBalances[c.id])}</span>
                      )}
                      {(creditBalances[c.id] || 0) > 0 && (
                        <span className="text-green-700">Available credit {formatInr(creditBalances[c.id])}</span>
                      )}
                      {!(outstandingBalances[c.id] || 0) && !(creditBalances[c.id] || 0) && (
                        <span className="text-slate-500">{formatInr(0)}</span>
                      )}
                    </div>
                  </td>
                  <td className="px-4 py-3 align-top">
                    <div className="flex items-center gap-2">
                      <button
                        type="button"
                        className="inline-flex h-8 items-center justify-center rounded-md bg-[#6FAF3D] px-3 text-xs font-semibold text-white hover:bg-[#5F9B34] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#6FAF3D] focus-visible:ring-offset-1"
                        onClick={() => openEdit(c)}
                      >
                        Edit
                      </button>
                      <Link
                        href={`/clients/${c.id}/ledger`}
                        className="inline-flex h-8 items-center justify-center rounded-md bg-[#2B7CBF] px-3 text-xs font-semibold text-white transition-colors hover:bg-[#236aa3] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#2B7CBF] focus-visible:ring-offset-1"
                      >
                        Ledger
                      </Link>
                      <div className="relative" data-client-menu={c.id}>
                        <button
                          type="button"
                          aria-haspopup="menu"
                          aria-expanded={openMenuId === c.id}
                          aria-controls={`client-actions-${c.id}`}
                          className="inline-flex h-8 items-center justify-center rounded-md bg-slate-100 px-3 text-xs font-semibold text-slate-700 hover:bg-slate-200 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-slate-400 focus-visible:ring-offset-1"
                          onClick={(event) => {
                            if (openMenuId === c.id) {
                              setOpenMenuId(null)
                              setMenuAnchor(null)
                              return
                            }
                            setMenuAnchor(event.currentTarget)
                            setOpenMenuId(c.id)
                          }}
                        >
                          More
                        </button>
                        {openMenuId === c.id && createPortal(
                        <div
                          ref={menuRef}
                          id={`client-actions-${c.id}`}
                          role="menu"
                          data-client-menu={c.id}
                          className="fixed z-50 w-36 rounded-md border border-slate-200 bg-white p-1.5 text-xs shadow-lg"
                          style={{ top: menuPosition.top, left: menuPosition.left }}
                        >
                          <button type="button" role="menuitem" className="block w-full rounded px-2.5 py-2 text-left font-medium text-slate-700 hover:bg-slate-100 focus:bg-slate-100 focus:outline-none" onClick={() => { setOpenMenuId(null); openAdvanceModal(c) }}>
                            Advance
                          </button>
                          <button type="button" role="menuitem" className="block w-full rounded px-2.5 py-2 text-left font-medium text-slate-700 hover:bg-slate-100 focus:bg-slate-100 focus:outline-none" onClick={() => { setOpenMenuId(null); openLedgerModal(c) }}>
                            History
                          </button>
                          {c.billingMode === 2 && (
                            <button type="button" role="menuitem" className="block w-full rounded px-2.5 py-2 text-left font-medium text-slate-700 hover:bg-slate-100 focus:bg-slate-100 focus:outline-none" onClick={() => { setOpenMenuId(null); openInvoiceModal(c) }}>
                              Generate Invoice
                            </button>
                          )}
                          {c.isActive ? (
                            <button type="button" role="menuitem" className="block w-full rounded px-2.5 py-2 text-left font-medium text-red-600 hover:bg-red-50 focus:bg-red-50 focus:outline-none" onClick={() => { setOpenMenuId(null); archiveClient(c) }}>
                              Archive
                            </button>
                          ) : (
                            <button type="button" role="menuitem" className="block w-full rounded px-2.5 py-2 text-left font-medium text-[#2B7CBF] hover:bg-slate-100 focus:bg-slate-100 focus:outline-none" onClick={() => { setOpenMenuId(null); restoreClient(c) }}>
                              Restore
                            </button>
                          )}
                        </div>,
                        document.body
                        )}
                      </div>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {open && (
        <div className="fixed inset-0 z-50 bg-black/40 overflow-y-auto">
          <div className="min-h-full flex items-start justify-center px-4 py-6">
            <div className="bg-white rounded-xl shadow-xl w-full max-w-3xl">
            <div className="px-4 py-3 border-b flex items-center justify-between">
              <div className="font-semibold">{editing ? 'Edit client' : 'Add client'}</div>
              <button aria-label="Close" className="text-slate-500 hover:text-slate-800 text-2xl leading-none" onClick={() => setOpen(false)}>
                &times;
              </button>
            </div>
            <form className="p-4 space-y-4" onSubmit={saveClient} noValidate>
              <div className="grid gap-3 sm:grid-cols-2">
                <div>
                  <label className="block text-sm mb-1">Name</label>
                  <input
                    className={fieldClass(!!formErrors.name)}
                    value={form.name}
                    onChange={(e) => {
                      const value = e.target.value
                      setForm({ ...form, name: value })
                      setFormErrors((prev) => ({ ...prev, name: value.trim() ? undefined : prev.name }))
                    }}
                  />
                  <FieldError error={formErrors.name} />
                  {similarNameClient && !formErrors.name ? (
                    <div className="mt-1 text-xs text-amber-600">A similar client name already exists: {similarNameClient.name}.</div>
                  ) : null}
                </div>
                <div>
                  <label className="block text-sm mb-1">Reference Name</label>
                  <input
                    className="border rounded-md px-3 py-2 w-full"
                    value={form.referenceName}
                    onChange={(e) => setForm({ ...form, referenceName: e.target.value })}
                    placeholder="Auto from name"
                  />
                </div>
              </div>
              <div className="grid gap-3 sm:grid-cols-2">
                <div>
                  <label className="block text-sm mb-1">Email</label>
                  <input
                    type="email"
                    className={fieldClass(!!formErrors.email)}
                    value={form.email}
                    onChange={(e) => {
                      const value = e.target.value
                      setForm({ ...form, email: value })
                      setFormErrors((prev) => ({ ...prev, email: !value.trim() || isEmail(value.trim()) ? undefined : prev.email }))
                    }}
                  />
                  <FieldError error={formErrors.email} />
                </div>
                <div>
                  <label className="block text-sm mb-1">Phone</label>
                  <input
                    className={fieldClass(!!formErrors.phoneNumber)}
                    value={form.phoneNumber}
                    onChange={(e) => {
                      const value = e.target.value
                      const normalized = normalizePhone(value)
                      const duplicate = (rows || []).find(c => {
                        if (editing && c.id === editing.id) return false
                        return normalized && normalizePhone(c.phoneNumber || '') === normalized
                      })
                      setForm({ ...form, phoneNumber: value })
                      setFormErrors(prev => ({
                        ...prev,
                        phoneNumber: duplicate ? `Phone number already belongs to ${duplicate.name}.` : undefined
                      }))
                    }}
                  />
                  <FieldError error={formErrors.phoneNumber} />
                </div>
              </div>
              <div className="grid gap-3 sm:grid-cols-2">
                <div>
                  <label className="block text-sm mb-1">Company</label>
                  <input
                    className="border rounded-md px-3 py-2 w-full"
                    value={form.companyName}
                    onChange={(e) => setForm({ ...form, companyName: e.target.value })}
                  />
                </div>
                <div>
                  <label className="block text-sm mb-1">Client Type</label>
                  <select
                    className="border rounded-md px-3 py-2 w-full"
                    value={form.clientType}
                    onChange={(e) => setForm({ ...form, clientType: e.target.value })}
                  >
                    {clientTypes.map(t => (
                      <option key={t} value={t}>{t}</option>
                    ))}
                  </select>
                </div>
              </div>
              <div className="grid gap-3 sm:grid-cols-2">
                <div>
                  <label className="block text-sm mb-1">GSTIN</label>
                  <input
                    className="border rounded-md px-3 py-2 w-full"
                    value={form.gstin}
                    onChange={(e) => setForm({ ...form, gstin: e.target.value })}
                    placeholder="Optional for B2B clients"
                  />
                </div>
              </div>
              <div className="rounded-xl border border-slate-200 p-3">
                <div className="mb-3 font-semibold">Billing settings</div>
                <div className="grid gap-3 sm:grid-cols-2">
                  <div>
                    <label className="block text-sm mb-1">Billing Mode</label>
                    <select
                      className="border rounded-md px-3 py-2 w-full"
                      value={form.billingMode}
                      onChange={(e) => setForm({ ...form, billingMode: Number(e.target.value) })}
                    >
                      <option value={1}>Per Order</option>
                      <option value={2}>Consolidated</option>
                    </select>
                  </div>
                  {form.billingMode === 2 && (
                    <div>
                      <label className="block text-sm mb-1">Billing Frequency</label>
                      <select
                        required
                        className={fieldClass(!!billingErrors.billingFrequency)}
                        value={form.billingFrequency}
                        onChange={(e) => setForm({ ...form, billingFrequency: Number(e.target.value) })}
                      >
                        <option value={1}>Semi-Monthly</option>
                        <option value={2}>Monthly</option>
                      </select>
                      <FieldError error={billingErrors.billingFrequency} />
                    </div>
                  )}
                  {form.billingMode === 2 && form.billingFrequency === 1 && (
                    <div>
                      <p className="text-sm text-slate-600">
                        Billing periods: 1–15 and 16–month end
                      </p>
                    </div>
                  )}
                  {form.billingMode === 2 && form.billingFrequency === 2 && (
                    <div>
                      <label className="block text-sm mb-1">Invoice Generation Day</label>
                      <input
                        type="number"
                        min={1}
                        max={28}
                        step={1}
                        required
                        className={fieldClass(!!billingErrors.billingDay)}
                        value={form.billingDay}
                        onChange={(e) => setForm({ ...form, billingDay: e.target.value })}
                      />
                      <FieldError error={billingErrors.billingDay} />
                      <p className="mt-1 text-xs text-slate-500">
                        Day of month when the consolidated invoice is generated
                      </p>
                    </div>
                  )}
                  {form.billingMode === 2 && (
                    <div>
                      <label className="block text-sm mb-1">Payment Due After</label>
                      <div className="flex items-center gap-2">
                        <input
                          type="number"
                          min={1}
                          max={365}
                          step={1}
                          className={fieldClass(!!billingErrors.paymentTermsDays)}
                          value={form.paymentTermsDays}
                          onChange={(e) => setForm({ ...form, paymentTermsDays: e.target.value })}
                          placeholder="Optional"
                        />
                        <span className="text-sm text-slate-600">days</span>
                      </div>
                      <FieldError error={billingErrors.paymentTermsDays} />
                      <p className="mt-1 text-xs text-slate-500">
                        Number of days after the invoice date before payment is due
                      </p>
                    </div>
                  )}
                </div>
              </div>
              <div>
                <label className="block text-sm mb-1">Notes</label>
                <textarea
                  className="border rounded-md px-3 py-2 w-full"
                  rows={2}
                  value={form.notes}
                  onChange={(e) => setForm({ ...form, notes: e.target.value })}
                />
              </div>
              <label className="inline-flex items-center gap-2 text-sm">
                <input
                  type="checkbox"
                  checked={form.isActive}
                  onChange={(e) => setForm({ ...form, isActive: e.target.checked })}
                />
                Active
              </label>

              <div className="border rounded-xl p-3 space-y-3">
                <div className="flex items-center justify-between">
                  <div className="font-semibold">Addresses</div>
                  <button type="button" className="text-sm text-[#2B7CBF]" onClick={addAddressRow}>+ Add address</button>
                </div>
                {addressLoading ? (
                  <div className="text-sm text-slate-500">Loading addresses...</div>
                ) : addresses.length === 0 ? (
                  <div className="text-sm text-slate-500">No addresses yet.</div>
                ) : (
                  <div className="space-y-3">
                    {addresses.map((addr, index) => (
                      <div key={addr.id ?? index} className="border rounded-lg p-3 space-y-2">
                        <div className="flex items-center justify-between">
                          <div className="font-medium">Address {index + 1}</div>
                          <button type="button" className="text-sm text-red-600" onClick={() => removeAddressRow(index)}>Remove</button>
                        </div>
                        <div className="grid gap-2 sm:grid-cols-2">
                          <input
                            className="border rounded-md px-3 py-2"
                            placeholder="Label"
                            value={addr.label}
                            onChange={(e) => {
                              const val = e.target.value
                              setAddresses(prev => prev.map((a, i) => i === index ? { ...a, label: val } : a))
                            }}
                          />
                          <input
                            className="border rounded-md px-3 py-2"
                            placeholder="Phone"
                            value={addr.phone}
                            onChange={(e) => {
                              const val = e.target.value
                              setAddresses(prev => prev.map((a, i) => i === index ? { ...a, phone: val } : a))
                            }}
                          />
                        </div>
                        <input
                          className="border rounded-md px-3 py-2 w-full"
                          placeholder="Address line 1"
                          value={addr.addressLine1}
                          onChange={(e) => {
                            const val = e.target.value
                            setAddresses(prev => prev.map((a, i) => i === index ? { ...a, addressLine1: val } : a))
                          }}
                        />
                        <input
                          className="border rounded-md px-3 py-2 w-full"
                          placeholder="Address line 2"
                          value={addr.addressLine2}
                          onChange={(e) => {
                            const val = e.target.value
                            setAddresses(prev => prev.map((a, i) => i === index ? { ...a, addressLine2: val } : a))
                          }}
                        />
                        <div className="grid gap-2 sm:grid-cols-3">
                          <input
                            className="border rounded-md px-3 py-2"
                            placeholder="City"
                            value={addr.city}
                            onChange={(e) => {
                              const val = e.target.value
                              setAddresses(prev => prev.map((a, i) => i === index ? { ...a, city: val } : a))
                            }}
                          />
                          <input
                            className="border rounded-md px-3 py-2"
                            placeholder="State"
                            value={addr.state}
                            onChange={(e) => {
                              const val = e.target.value
                              setAddresses(prev => prev.map((a, i) => i === index ? { ...a, state: val } : a))
                            }}
                          />
                          <input
                            className="border rounded-md px-3 py-2"
                            placeholder="Postal code"
                            value={addr.postalCode}
                            onChange={(e) => {
                              const val = e.target.value
                              setAddresses(prev => prev.map((a, i) => i === index ? { ...a, postalCode: val } : a))
                            }}
                          />
                        </div>
                        <div className="grid gap-2 sm:grid-cols-2">
                          <input
                            className="border rounded-md px-3 py-2"
                            placeholder="Country"
                            value={addr.country}
                            onChange={(e) => {
                              const val = e.target.value
                              setAddresses(prev => prev.map((a, i) => i === index ? { ...a, country: val } : a))
                            }}
                          />
                          <label className="inline-flex items-center gap-2 text-sm">
                            <input
                              type="checkbox"
                              checked={addr.isDefault}
                              onChange={() => setDefaultAddress(index)}
                            />
                            Default
                          </label>
                        </div>
                      </div>
                    ))}
                  </div>
                )}
              </div>

              <div className="flex flex-col-reverse gap-2 sm:flex-row sm:items-center sm:justify-end">
                <button
                  type="button"
                  className="px-3 py-2 border rounded-md"
                  onClick={() => setOpen(false)}
                >
                  Cancel
                </button>
                <button
                  type="submit"
                  disabled={saving || Object.keys(billingErrors).length > 0}
                  className="px-4 py-2 rounded-md bg-[#6FAF3D] text-white hover:bg-[#5F9B34] disabled:opacity-60"
                >
                  {saving ? 'Saving...' : 'Save'}
                </button>
              </div>
            </form>
            </div>
          </div>
        </div>
      )}
      {advanceClient && (
        <div className="fixed inset-0 z-50 bg-black/40 overflow-y-auto">
          <div className="min-h-full flex items-start justify-center px-4 py-6">
            <div className="bg-white rounded-xl shadow-xl w-full max-w-lg">
              <div className="px-4 py-3 border-b flex items-center justify-between">
                <div>
                  <div className="font-semibold">Record advance payment</div>
                  <div className="text-sm text-slate-500">{advanceClient.name}</div>
                </div>
                <button aria-label="Close" className="text-slate-500 hover:text-slate-800 text-2xl leading-none" onClick={() => setAdvanceClient(null)}>&times;</button>
              </div>
              <div className="p-4 space-y-4">
                <div className="rounded-lg bg-slate-50 p-3 text-sm text-slate-700">
                  Available credit: <span className="font-semibold text-slate-900">{formatInr(creditBalances[advanceClient.id] || 0)}</span>
                </div>
                <div>
                  <label className="block text-sm mb-1">Amount</label>
                  <input
                    type="number"
                    step="0.01"
                    min="0"
                    className={fieldClass(!!advanceErrors.amount)}
                    value={advanceForm.amount}
                    onChange={(e) => {
                      const value = e.target.value
                      setAdvanceForm({ ...advanceForm, amount: value })
                      setAdvanceErrors(prev => ({ ...prev, amount: Number(value) > 0 ? undefined : prev.amount }))
                    }}
                  />
                  <FieldError error={advanceErrors.amount} />
                </div>
                <div className="grid gap-3 sm:grid-cols-2">
                  <div>
                    <label className="block text-sm mb-1">Payment method</label>
                    <select
                      className="border rounded-md px-3 py-2 w-full"
                      value={advanceForm.paymentMethod}
                      onChange={(e) => setAdvanceForm({ ...advanceForm, paymentMethod: e.target.value })}
                    >
                      <option value="1">Cash</option>
                      <option value="2">UPI</option>
                      <option value="3">Cheque</option>
                    </select>
                  </div>
                  <div>
                    <label className="block text-sm mb-1">Payment date</label>
                    <input
                      type="date"
                      className={fieldClass(!!advanceErrors.effectiveDate)}
                      min={backdateMin()}
                      max={todayInput()}
                      value={advanceForm.effectiveDate}
                      onChange={(e) => {
                        const value = e.target.value
                        setAdvanceForm({ ...advanceForm, effectiveDate: value })
                        setAdvanceErrors(prev => ({ ...prev, effectiveDate: value && value >= backdateMin() && value <= todayInput() ? undefined : prev.effectiveDate }))
                      }}
                    />
                    <FieldError error={advanceErrors.effectiveDate} />
                  </div>
                </div>
                {advanceForm.effectiveDate < todayInput() && (
                  <div className="rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-sm text-amber-800">
                    This is a backdated advance payment. Please add a note.
                  </div>
                )}
                <div>
                  <label className="block text-sm mb-1">Reference #</label>
                  <input
                    className="border rounded-md px-3 py-2 w-full"
                    value={advanceForm.referenceNumber}
                    onChange={(e) => setAdvanceForm({ ...advanceForm, referenceNumber: e.target.value })}
                  />
                </div>
                <div>
                  <label className="block text-sm mb-1">Note</label>
                  <textarea
                    className={fieldClass(!!advanceErrors.note)}
                    rows={3}
                    value={advanceForm.note}
                    onChange={(e) => {
                      const value = e.target.value
                      setAdvanceForm({ ...advanceForm, note: value })
                      setAdvanceErrors(prev => ({ ...prev, note: value.trim() ? undefined : prev.note }))
                    }}
                  />
                  <FieldError error={advanceErrors.note} />
                </div>
                <div className="flex flex-col-reverse gap-2 sm:flex-row sm:items-center sm:justify-end">
                  <button type="button" className="px-3 py-2 border rounded-md" onClick={() => setAdvanceClient(null)} disabled={advanceSaving}>Cancel</button>
                  <button type="button" className="px-4 py-2 rounded-md bg-[#6FAF3D] text-white hover:bg-[#5F9B34] disabled:opacity-60" onClick={saveAdvancePayment} disabled={advanceSaving}>
                    {advanceSaving ? 'Saving...' : 'Save payment'}
                  </button>
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

      {ledgerClient && (
        <div className="fixed inset-0 z-50 bg-black/40 overflow-y-auto">
          <div className="min-h-full flex items-start justify-center px-4 py-6">
            <div className="bg-white rounded-xl shadow-xl w-full max-w-3xl">
              <div className="px-4 py-3 border-b flex items-center justify-between">
                <div>
                  <div className="font-semibold">Client credit ledger</div>
                  <div className="text-sm text-slate-500">{ledgerClient.name}</div>
                </div>
                <button aria-label="Close" className="text-slate-500 hover:text-slate-800 text-2xl leading-none" onClick={() => setLedgerClient(null)}>&times;</button>
              </div>
              <div className="p-4 space-y-4">
                <div className="rounded-lg bg-slate-50 p-3 text-sm text-slate-700">
                  Available credit: <span className="font-semibold text-slate-900">{formatInr(creditBalances[ledgerClient.id] || 0)}</span>
                </div>
                {ledgerLoading ? (
                  <div className="text-sm text-slate-500">Loading ledger...</div>
                ) : ledgerRows.length === 0 ? (
                  <div className="text-sm text-slate-500">No credit ledger entries yet.</div>
                ) : (
                  <div className="overflow-auto border rounded-xl bg-white">
                    <table className="min-w-full text-sm">
                      <thead className="bg-slate-50 text-slate-700">
                        <tr>
                          <th className="text-left px-3 py-2">Date</th>
                          <th className="text-left px-3 py-2">Type</th>
                          <th className="text-left px-3 py-2">Reference</th>
                          <th className="text-right px-3 py-2">Amount</th>
                          <th className="text-left px-3 py-2">Note</th>
                        </tr>
                      </thead>
                      <tbody>
                        {ledgerRows.map((row) => (
                          <tr key={row.id} className="border-t">
                            <td className="px-3 py-2">
                              <div>{row.effectiveDate ? new Date(row.effectiveDate).toLocaleDateString() : '-'}</div>
                              <div className="text-xs text-slate-500">{row.createdUtc ? new Date(row.createdUtc).toLocaleString() : ''}</div>
                            </td>
                            <td className="px-3 py-2">{creditTypeLabel(row.type)}</td>
                            <td className="px-3 py-2">
                              <div>{row.referenceType || '-'}</div>
                              <div className="text-xs text-slate-500">{row.referenceNumber || row.referenceId || '-'}</div>
                            </td>
                            <td className={`px-3 py-2 text-right font-medium ${creditSignedAmount(row.type, row.amount) >= 0 ? 'text-green-700' : 'text-red-600'}`}>
                              {creditSignedAmount(row.type, row.amount) >= 0 ? '+' : '-'}{formatInr(Math.abs(creditSignedAmount(row.type, row.amount)))}
                            </td>
                            <td className="px-3 py-2 text-slate-600">{row.note || '-'}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </div>
            </div>
          </div>
        </div>
      )}

      {invoiceClient && (
        <div className="fixed inset-0 z-50 overflow-y-auto bg-black/40">
          <div className="flex min-h-full items-start justify-center px-4 py-6">
            <div className="w-full max-w-4xl rounded-xl bg-white shadow-xl">
              <div className="flex items-center justify-between border-b px-4 py-3">
                <div>
                  <div className="font-semibold">Generate consolidated invoice</div>
                  <div className="text-sm text-slate-500">{invoiceClient.name}</div>
                </div>
                <button aria-label="Close" className="text-2xl leading-none text-slate-500 hover:text-slate-800" onClick={() => setInvoiceClient(null)}>&times;</button>
              </div>
              <div className="space-y-4 p-4">
                <div className="grid gap-3 sm:grid-cols-[1fr_1fr_auto] sm:items-end">
                  <div>
                    <label className="mb-1 block text-sm">From Date</label>
                    <input type="date" className="w-full rounded-md border px-3 py-2" value={invoiceFromDate} onChange={(e) => { setInvoiceFromDate(e.target.value); setInvoicePreview(null) }} />
                  </div>
                  <div>
                    <label className="mb-1 block text-sm">To Date</label>
                    <input type="date" className="w-full rounded-md border px-3 py-2" value={invoiceToDate} onChange={(e) => { setInvoiceToDate(e.target.value); setInvoicePreview(null) }} />
                  </div>
                  <button type="button" disabled={invoiceLoading || !invoiceFromDate || !invoiceToDate} className="rounded-md bg-[#2B7CBF] px-4 py-2 text-sm font-medium text-white hover:bg-[#236aa3] disabled:opacity-60" onClick={previewInvoice}>
                    {invoiceLoading ? 'Loading...' : 'Preview'}
                  </button>
                </div>

                {invoicePreview && (
                  <>
                    <div className="overflow-auto rounded-xl border border-slate-200 bg-white">
                      <table className="min-w-full text-sm">
                        <thead className="bg-slate-50 text-slate-700">
                          <tr>
                            <th className="px-4 py-2.5 text-left font-semibold">Order Number</th>
                            <th className="px-4 py-2.5 text-left font-semibold">Order Date</th>
                            <th className="px-4 py-2.5 text-right font-semibold">Amount</th>
                          </tr>
                        </thead>
                        <tbody>
                          {consolidatedPreviewOrders(invoicePreview).map(order => (
                            <tr key={order.orderId} className="border-t border-slate-200">
                              <td className="px-4 py-3 font-medium text-slate-900">{order.orderNumber}</td>
                              <td className="px-4 py-3 text-slate-700">{new Date(order.orderDate).toLocaleDateString()}</td>
                              <td className="px-4 py-3 text-right font-medium text-slate-900">{formatInr(order.amount)}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                      {invoicePreview.lines.length === 0 && <div className="border-t px-4 py-6 text-center text-sm text-slate-500">No eligible orders in this period.</div>}
                    </div>

                    <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
                      <SummaryValue label="Order count" value={String(consolidatedPreviewOrders(invoicePreview).length)} />
                      <SummaryValue label="Taxable amount" value={formatInr(invoicePreview.taxableAmount)} />
                      <SummaryValue label="CGST" value={formatInr(invoicePreview.cgstAmount)} />
                      <SummaryValue label="SGST" value={formatInr(invoicePreview.sgstAmount)} />
                      {invoicePreview.igstAmount > 0 && <SummaryValue label="IGST" value={formatInr(invoicePreview.igstAmount)} />}
                      <SummaryValue label="Total" value={formatInr(invoicePreview.totalAmount)} emphasized />
                    </div>

                    <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
                      <button type="button" className="rounded-md border px-3 py-2" onClick={() => setInvoiceClient(null)} disabled={invoiceGenerating}>Cancel</button>
                      <button type="button" className="rounded-md bg-[#6FAF3D] px-4 py-2 text-white hover:bg-[#5F9B34] disabled:opacity-60" onClick={generateInvoice} disabled={invoiceGenerating || invoicePreview.lines.length === 0}>
                        {invoiceGenerating ? 'Generating...' : 'Generate Invoice'}
                      </button>
                    </div>
                  </>
                )}
              </div>
            </div>
          </div>
        </div>
      )}


    </Shell>
  )
}

function mapAddressToForm(address: ClientAddress): AddressForm {
  return {
    id: Number(address.id),
    label: address.label || 'Home',
    name: address.name || '',
    phone: address.phone || '',
    addressLine1: address.addressLine1 || '',
    addressLine2: address.addressLine2 || '',
    city: address.city || 'Gurugram',
    state: address.state || 'Haryana',
    postalCode: address.postalCode || '',
    country: address.country || 'India',
    isDefault: !!address.isDefault
  }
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

function normalizePhone(value: string | null | undefined) {
  return String(value || '').replace(/\D/g, '')
}

function normalizeName(value: string | null | undefined) {
  return String(value || '').trim().toLowerCase().replace(/\s+/g, ' ')
}

function creditTypeLabel(type: number) {
  switch (type) {
    case 1:
      return 'Advance received'
    case 2:
      return 'Credit applied'
    case 5:
      return 'Credit restored'
    case 6:
      return 'Refund to credit'
    case 4:
      return 'Adjustment'
    case 3:
      return 'Refund'
    default:
      return 'Transaction'
  }
}

function creditSignedAmount(type: number, amount: number) {
  if (type === 2 || type === 3) return -(amount || 0)
  return amount || 0
}

function todayInput() {
  return new Date().toLocaleDateString('en-CA')
}

function backdateMin() {
  const date = new Date()
  date.setDate(date.getDate() - 7)
  return date.toLocaleDateString('en-CA')
}

function consolidatedPreviewOrders(preview: ConsolidatedInvoice) {
  const orders = new Map<number, { orderId: number; orderNumber: string; orderDate: string; amount: number }>()
  for (const line of preview.lines || []) {
    const existing = orders.get(line.orderId)
    if (existing) {
      existing.amount += Number(line.lineTotal || 0)
    } else {
      orders.set(line.orderId, {
        orderId: line.orderId,
        orderNumber: line.orderNumber,
        orderDate: line.orderDate,
        amount: Number(line.lineTotal || 0)
      })
    }
  }
  return Array.from(orders.values())
}

function SummaryValue({ label, value, emphasized = false }: { label: string; value: string; emphasized?: boolean }) {
  return (
    <div className={`rounded-lg border p-3 ${emphasized ? 'border-[#6FAF3D]/40 bg-[#6FAF3D]/5' : 'border-slate-200 bg-slate-50'}`}>
      <div className="text-xs font-medium uppercase tracking-wide text-slate-500">{label}</div>
      <div className={`mt-1 font-semibold ${emphasized ? 'text-[#477b26]' : 'text-slate-900'}`}>{value}</div>
    </div>
  )
}

function formatInr(value: number) {
  return new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 2 }).format(value || 0)
}
