"use client"

import LoadingState from '@/components/LoadingState'
import { use, useCallback, useEffect, useState } from 'react'
import Link from 'next/link'
import { apiAdminClientLedger, type ClientLedger } from '@/lib/api'
import { getToken, useClientUser } from '@/lib/auth'

export default function ClientLedgerPage({ params }: { params: Promise<{ id: string }> }) {
  const user = useClientUser()
  const token = getToken() || undefined
  const clientId = Number(use(params).id)
  const [ledger, setLedger] = useState<ClientLedger | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [fromDate, setFromDate] = useState('')
  const [toDate, setToDate] = useState('')

  const load = useCallback(async () => {
    if (!Number.isFinite(clientId)) { setError('Invalid client.'); setLoading(false); return }
    if (fromDate && toDate && fromDate > toDate) { setError('From date must be on or before to date.'); setLoading(false); return }
    setLoading(true)
    setError(null)
    try {
      setLedger(await apiAdminClientLedger(clientId, { fromDate: fromDate || undefined, toDate: toDate || undefined }, token))
    } catch (e: any) {
      setLedger(null)
      setError(e?.message || 'Failed to load client ledger')
    } finally { setLoading(false) }
  }, [clientId, fromDate, toDate, token])

  useEffect(() => { load() }, [load])

  if (user === undefined) return <Shell title="Client Ledger"><LoadingState /></Shell>
  if (!user || user.role?.toLowerCase() !== 'admin') return <Shell title="Client Ledger"><div className="text-red-600">Not authorized.</div></Shell>

  return (
    <Shell title={ledger?.clientName ? `${ledger.clientName} Ledger` : 'Client Ledger'}>
      <div className="mb-4 flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
        <div className="flex flex-col gap-3 sm:flex-row">
          <DateField label="From date" value={fromDate} onChange={setFromDate} />
          <DateField label="To date" value={toDate} onChange={setToDate} />
        </div>
        <Link href="/clients" className="text-sm font-medium text-[#2B7CBF]">Back to clients</Link>
      </div>

      {error && <div className="mb-4 rounded-md border border-red-200 bg-red-50 px-3 py-2 text-red-700">{error}</div>}
      {loading ? <LoadingState /> : ledger ? (
        <>
          <div className="mb-5 grid gap-3 sm:grid-cols-3">
            <SummaryCard label="Outstanding" value={ledger.outstanding} tone="red" />
            <SummaryCard label="Available credit" value={ledger.availableCredit} tone="green" />
            <SummaryCard label="Net Balance" value={Math.abs(ledger.netBalance)} tone={ledger.netBalance > 0 ? 'red' : ledger.netBalance < 0 ? 'green' : 'slate'} />
          </div>

          {ledger.entries.length === 0 ? <div className="rounded-xl border border-slate-200 bg-white p-6 text-slate-600">No ledger entries found.</div> : (
            <>
              <div className="hidden overflow-auto rounded-xl border border-slate-200 bg-white md:block">
                <table className="min-w-full text-sm"><thead className="bg-slate-50 text-slate-700"><tr>
                  {['Date', 'Type', 'Reference', 'Description'].map((heading) => <th key={heading} className="px-3 py-2 text-left">{heading}</th>)}
                  {['Debit', 'Credit', 'Balance'].map((heading) => <th key={heading} className="px-3 py-2 text-right">{heading}</th>)}
                </tr></thead><tbody>{ledger.entries.map((entry, index) => (
                  <tr key={`${entry.date}-${entry.type}-${index}`} className="border-t border-slate-200">
                    <td className="whitespace-nowrap px-3 py-2">{formatDate(entry.date)}</td><td className="px-3 py-2 font-medium">{entry.type}</td><td className="px-3 py-2">{entry.reference || '—'}</td><td className="px-3 py-2 text-slate-600">{entry.description}</td>
                    <td className="px-3 py-2 text-right font-medium text-red-600">{entry.debit > 0 ? formatInr(entry.debit) : '—'}</td><td className="px-3 py-2 text-right font-medium text-green-700">{entry.credit > 0 ? formatInr(entry.credit) : '—'}</td><td className={`px-3 py-2 text-right font-semibold ${balanceClass(entry.balance)}`}>{formatSignedBalance(entry.balance)}</td>
                  </tr>
                ))}</tbody></table>
              </div>
              <div className="space-y-3 md:hidden">{ledger.entries.map((entry, index) => (
                <article key={`${entry.date}-${entry.type}-${index}`} className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
                  <div className="flex items-start justify-between gap-3"><div><div className="font-semibold text-slate-900">{entry.type}</div><div className="text-xs text-slate-500">{formatDate(entry.date)}</div></div><div className={`font-semibold ${balanceClass(entry.balance)}`}>{formatSignedBalance(entry.balance)}</div></div>
                  <div className="mt-3 text-sm text-slate-600"><div>Reference: {entry.reference || '—'}</div><div className="mt-1">{entry.description}</div></div>
                  <div className="mt-3 grid grid-cols-2 gap-2 text-sm"><AmountBox label="Debit" value={entry.debit} tone="red" /><AmountBox label="Credit" value={entry.credit} tone="green" /></div>
                </article>
              ))}</div>
            </>
          )}
        </>
      ) : null}
    </Shell>
  )
}

function DateField({ label, value, onChange }: { label: string; value: string; onChange: (value: string) => void }) { return <label className="text-sm font-medium text-slate-700"><span className="mb-1 block">{label}</span><input type="date" className="rounded-md border border-slate-300 px-3 py-2" value={value} onChange={(e) => onChange(e.target.value)} /></label> }
function SummaryCard({ label, value, tone }: { label: string; value: number; tone: 'red' | 'green' | 'slate' }) { const color = tone === 'red' ? 'text-red-600' : tone === 'green' ? 'text-green-700' : 'text-slate-700'; return <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm"><div className="text-sm text-slate-500">{label}</div><div className={`mt-1 text-xl font-bold ${color}`}>{formatInr(value)}</div></div> }
function AmountBox({ label, value, tone }: { label: string; value: number; tone: 'red' | 'green' }) { return <div className={`rounded-md p-2 ${tone === 'red' ? 'bg-red-50 text-red-700' : 'bg-green-50 text-green-700'}`}>{label}<br /><span className="font-semibold">{value > 0 ? formatInr(value) : '—'}</span></div> }
function formatDate(value: string) { return new Date(`${value.slice(0, 10)}T00:00:00`).toLocaleDateString() }
function formatInr(value: number) { return new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 2 }).format(value) }
function formatSignedBalance(value: number) { return value > 0 ? `${formatInr(value)} due` : value < 0 ? `${formatInr(Math.abs(value))} credit` : formatInr(0) }
function balanceClass(value: number) { return value > 0 ? 'text-red-600' : value < 0 ? 'text-green-700' : 'text-slate-600' }
function Shell({ title, children }: { title: string; children: React.ReactNode }) { return <div className="landing"><main className="mx-auto max-w-6xl px-4 py-8"><div className="mb-6 flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between"><h1 className="text-2xl font-bold">{title}</h1><Link href="/" className="text-[#2B7CBF]">Back to dashboard</Link></div>{children}</main></div> }
