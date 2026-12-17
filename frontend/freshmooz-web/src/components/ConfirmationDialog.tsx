'use client'

import { useRef, useState, type ReactElement } from 'react'
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle, DialogTrigger } from '@/components/ui/dialog'

export default function ConfirmationDialog({ trigger, title, description, confirmLabel, onConfirm }: {
  trigger: ReactElement
  title: string
  description: string
  confirmLabel: string
  onConfirm: () => Promise<void>
}) {
  const [open, setOpen] = useState(false)
  const [pending, setPending] = useState(false)
  const cancel = useRef<HTMLButtonElement>(null)

  async function confirm() {
    if (pending) return
    setPending(true)
    try {
      await onConfirm()
    } finally {
      setPending(false)
      setOpen(false)
    }
  }

  return (
    <Dialog open={open} onOpenChange={next => { if (!pending) setOpen(next) }}>
      <DialogTrigger asChild>{trigger}</DialogTrigger>
      <DialogContent role="alertdialog" onOpenAutoFocus={event => { event.preventDefault(); cancel.current?.focus() }}>
        <DialogTitle className="pr-10">{title}</DialogTitle>
        <DialogDescription>{description}</DialogDescription>
        <div className="flex flex-wrap justify-end gap-2">
          <DialogClose asChild>
            <button ref={cancel} type="button" disabled={pending} className="storefront-button-secondary">Cancel</button>
          </DialogClose>
          <button type="button" disabled={pending} className="storefront-button-primary" onClick={confirm}>
            {pending ? 'Removing…' : confirmLabel}
          </button>
        </div>
      </DialogContent>
    </Dialog>
  )
}
