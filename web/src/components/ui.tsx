import { useId, type ComponentProps, type ReactNode } from 'react'

export function Button({ variant = 'primary', className = '', ...props }: ComponentProps<'button'> & { variant?: 'primary' | 'secondary' }) {
  const look =
    variant === 'primary'
      ? 'bg-brand-strong text-base font-bold text-white hover:opacity-90'
      : 'border border-border bg-white text-sm font-medium hover:bg-bg-subtle'
  return <button {...props} className={`rounded-card px-4 py-2 transition disabled:opacity-50 ${look} ${className}`} />
}

const control = 'mt-1 block w-full rounded-card border bg-white px-3 py-2 text-sm disabled:bg-bg-subtle read-only:bg-bg-subtle'

export function Field({ label, hint, error, className = '', ...props }: ComponentProps<'input'> & { label: string; hint?: ReactNode; error?: string }) {
  const id = useId()
  return (
    <div>
      <label htmlFor={id} className="text-sm font-medium">{label}</label>
      <input {...props} id={id} aria-invalid={!!error} aria-describedby={error || hint ? `${id}-note` : undefined}
        className={`${control} ${error ? 'border-hot' : 'border-border'} ${className}`} />
      {(error || hint) && (
        <p id={`${id}-note`} className={`mt-1 text-sm ${error ? 'text-hot' : 'text-text-secondary'}`}>{error || hint}</p>
      )}
    </div>
  )
}

export function Select({ label, ...props }: ComponentProps<'select'> & { label: string }) {
  const id = useId()
  return (
    <div>
      <label htmlFor={id} className="text-sm font-medium">{label}</label>
      <select {...props} id={id} className="mt-1 block w-full rounded-card border border-border bg-white px-3 py-2 text-sm" />
    </div>
  )
}

export function Card({ title, children }: { title?: string; children: ReactNode }) {
  return (
    <section className="rounded-card border border-border bg-white p-6">
      {title && <h2 className="mb-4 font-semibold">{title}</h2>}
      {children}
    </section>
  )
}

export function Alert({ children, tone = 'error' }: { children: ReactNode; tone?: 'error' | 'info' }) {
  if (!children) return null
  return (
    <p role={tone === 'error' ? 'alert' : 'status'}
      className={`rounded-card px-3 py-2 text-sm ${tone === 'error' ? 'border border-hot bg-white text-hot' : 'bg-cold-bg'}`}>
      {children}
    </p>
  )
}

export const linkClass = 'font-medium text-brand-cyan-strong hover:underline'

const warmthLook = {
  hot: 'bg-hot-bg text-hot',
  warm: 'bg-warm-bg text-warm',
  cold: 'bg-cold-bg text-cold',
} as const

export function WarmthBadge({ status, score }: { status: keyof typeof warmthLook; score?: number }) {
  const label = status.charAt(0).toUpperCase() + status.slice(1)
  return (
    <span className={`inline-flex items-center rounded-full px-2 py-0.5 text-xs font-semibold ${warmthLook[status]}`}
      title={score === undefined ? undefined : `Score ${score} of 100`}>
      {label}{score !== undefined && <span className="sr-only">, score {score} of 100</span>}
    </span>
  )
}

export function Tag({ children }: { children: ReactNode }) {
  return <span className="inline-flex rounded-full border border-border px-2 py-0.5 text-xs text-cold">{children}</span>
}

export function Textarea({ label, error, ...props }: ComponentProps<'textarea'> & { label: string; error?: string }) {
  const id = useId()
  return (
    <div>
      <label htmlFor={id} className="text-sm font-medium">{label}</label>
      <textarea {...props} id={id} aria-invalid={!!error} aria-describedby={error ? `${id}-note` : undefined}
        className={`${control} ${error ? 'border-hot' : 'border-border'}`} />
      {error && <p id={`${id}-note`} className="mt-1 text-sm text-hot">{error}</p>}
    </div>
  )
}
