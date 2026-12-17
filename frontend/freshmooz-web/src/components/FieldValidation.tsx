'use client'

import { useState, type FormEvent } from 'react'

type Rule = (value: string) => string | undefined
type FieldErrors = Record<string, string | undefined>

export const requiredField = (message: string): Rule => value => value.trim() ? undefined : message

export function confirmPasswordError(value: string, password: string) {
  return !value ? 'Confirm your password.' : value !== password ? 'Passwords do not match.' : undefined
}

export function emailError(value: string) {
  if (!value.trim()) return 'Enter your email address.'
  const input = document.createElement('input')
  input.type = 'email'
  input.value = value.trim()
  if (input.validity.typeMismatch) return 'Enter a valid email address.'
}

export function useFieldValidation() {
  const [errors, setErrors] = useState<FieldErrors>({})

  function setField(id: string, message?: string) {
    setErrors(previous => previous[id] === message ? previous : { ...previous, [id]: message })
  }

  function field(id: string, rule: Rule, description?: string) {
    return {
      id,
      'aria-invalid': errors[id] ? true : undefined,
      'aria-describedby': [description, errors[id] && `${id}-error`].filter(Boolean).join(' ') || undefined,
      onBlur: (event: FormEvent<HTMLInputElement>) => setField(id, rule(event.currentTarget.value)),
      onInput: (event: FormEvent<HTMLInputElement>) => {
        if (errors[id]) setField(id, rule(event.currentTarget.value))
      },
    }
  }

  function validate(next: FieldErrors) {
    setErrors(next)
    const first = Object.keys(next).find(id => next[id] && document.getElementById(id))
    if (first) requestAnimationFrame(() => document.getElementById(first)?.focus())
    return !Object.values(next).some(Boolean)
  }

  return {
    errors, field, validate,
    recheck: (id: string, message?: string) => { if (errors[id]) setField(id, message) },
    clear: () => setErrors({}),
  }
}

export function FieldError({ id, message }: { id: string; message?: string }) {
  return message ? <p id={`${id}-error`} className="storefront-field-error" aria-live="polite">{message}</p> : null
}
