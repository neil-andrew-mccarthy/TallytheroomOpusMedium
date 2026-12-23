import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent, type ReactNode } from 'react'
import { Link, Navigate, useLocation, useNavigate } from 'react-router'
import { api, ApiError, slugify, type Me } from '../api'
import { Alert, Button, Field, linkClass } from '../components/ui'
import { useMe } from '../session'

function AuthPage({ title, children, footer }: { title: string; children: ReactNode; footer?: ReactNode }) {
  return (
    <div className="min-h-screen bg-bg-subtle">
      <div className="h-1 bg-brand" />
      <main className="mx-auto max-w-sm px-4 py-16">
        <img src="/logo-200.svg" alt="TallyTheRoom" className="mx-auto mb-8 h-10" />
        <div className="space-y-4 rounded-card border border-border bg-white p-6">
          <h1 className="text-xl font-semibold">{title}</h1>
          {children}
        </div>
        {footer && <p className="mt-4 text-center text-sm text-cold">{footer}</p>}
      </main>
    </div>
  )
}

/** Submits the form's named inputs, and exposes any errors by field name. */
function useForm<T>(path: string, onSuccess: (result: T) => void, extra?: object) {
  const mutation = useMutation({
    mutationFn: (values: object) => api<T>('POST', path, { ...values, ...extra }),
    onSuccess,
  })
  return {
    pending: mutation.isPending,
    message: mutation.error?.message,
    fields: mutation.error instanceof ApiError ? mutation.error.fields : ({} as Record<string, string>),
    onSubmit: (e: FormEvent<HTMLFormElement>) => {
      e.preventDefault()
      mutation.mutate(Object.fromEntries(new FormData(e.currentTarget)))
    },
  }
}

function useEnterApp() {
  const client = useQueryClient()
  const navigate = useNavigate()
  const from = (useLocation().state as { from?: string } | null)?.from
  return (me: Me) => {
    // Drop anything cached for a previously signed-in organisation. Queries on the current page
    // are left alone, because removing them makes them load again.
    client.removeQueries({ type: 'inactive' })
    client.setQueryData(['me'], me)
    navigate(from ?? '/', { replace: true })
  }
}

/** Link tokens sit after the #, which browsers never send to servers or other sites. */
const linkToken = () => window.location.hash.slice(1)

function NewPassword({ label, error }: { label: string; error?: string }) {
  return (
    <Field label={label} name="password" type="password" autoComplete="new-password" required minLength={10} maxLength={128}
      hint="At least 10 characters." error={error} />
  )
}

export function Login() {
  const { data: me } = useMe()
  const from = (useLocation().state as { from?: string } | null)?.from
  const form = useForm<Me>('/auth/login', useEnterApp())
  if (me) return <Navigate to={from ?? '/'} replace />
  return (
    <AuthPage title="Log in" footer={<>New here? <Link to="/signup" className={linkClass}>Create an account</Link></>}>
      <form onSubmit={form.onSubmit} className="space-y-4">
        <Alert>{form.message}</Alert>
        <Field label="Email" name="email" type="email" autoComplete="email" required />
        <Field label="Password" name="password" type="password" autoComplete="current-password" required />
        <Button className="w-full" disabled={form.pending}>Log in</Button>
        <p className="text-center text-sm"><Link to="/forgot-password" className={linkClass}>Forgotten your password?</Link></p>
      </form>
    </AuthPage>
  )
}

export function Signup() {
  const form = useForm<Me>('/auth/register', useEnterApp())
  const [slug, setSlug] = useState('')
  const [edited, setEdited] = useState(false)
  return (
    <AuthPage title="Create your account" footer={<>Already have an account? <Link to="/login" className={linkClass}>Log in</Link></>}>
      <form onSubmit={form.onSubmit} className="space-y-4">
        <Alert>{form.message}</Alert>
        <Field label="Organisation name" name="orgName" autoComplete="organization" required maxLength={120} error={form.fields.orgName}
          onChange={(e) => { if (!edited) setSlug(slugify(e.target.value)) }} />
        <Field label="Web address" name="slug" required maxLength={50} value={slug} error={form.fields.slug}
          hint={`Your event pages will start with /e/${slug || 'your-name'}/`}
          onChange={(e) => { setEdited(true); setSlug(e.target.value.toLowerCase()) }} />
        <Field label="Your name" name="name" autoComplete="name" required maxLength={120} error={form.fields.name} />
        <Field label="Email" name="email" type="email" autoComplete="email" required error={form.fields.email} />
        <NewPassword label="Password" error={form.fields.password} />
        <Button className="w-full" disabled={form.pending}>Create account</Button>
      </form>
    </AuthPage>
  )
}

export function ForgotPassword() {
  const [sent, setSent] = useState(false)
  const form = useForm('/auth/forgot-password', () => setSent(true))
  return (
    <AuthPage title="Reset your password" footer={<Link to="/login" className={linkClass}>Back to log in</Link>}>
      {sent ? <Alert tone="info">If that address has an account, a reset link is on its way. It works for 1 hour.</Alert> : (
        <form onSubmit={form.onSubmit} className="space-y-4">
          <Alert>{form.message}</Alert>
          <Field label="Email" name="email" type="email" autoComplete="email" required error={form.fields.email} />
          <Button className="w-full" disabled={form.pending}>Send reset link</Button>
        </form>
      )}
    </AuthPage>
  )
}

export function ResetPassword() {
  const [token] = useState(linkToken)
  const [done, setDone] = useState(false)
  const client = useQueryClient()
  // Existing sessions end when the password changes, including one in this browser.
  const form = useForm('/auth/reset-password', () => { client.clear(); setDone(true) }, { token })
  return (
    <AuthPage title="Choose a new password" footer={<Link to="/login" className={linkClass}>Go to log in</Link>}>
      {done ? <Alert tone="info">Your password has been changed. You can now log in.</Alert> : (
        <form onSubmit={form.onSubmit} className="space-y-4">
          <Alert>{form.message}</Alert>
          <NewPassword label="New password" error={form.fields.password} />
          <Button className="w-full" disabled={form.pending}>Change password</Button>
        </form>
      )}
    </AuthPage>
  )
}

export function AcceptInvite() {
  const [token] = useState(linkToken)
  const form = useForm<Me>('/auth/accept-invite', useEnterApp(), { token })
  const invite = useQuery({
    queryKey: ['invite', token],
    queryFn: () => api<{ email: string; orgName: string }>('POST', '/auth/invite-details', { token }),
    staleTime: Infinity,
  })
  if (invite.isPending) return <AuthPage title="Join your team"><p className="text-sm text-text-secondary">Loading…</p></AuthPage>
  if (invite.error) return <AuthPage title="Join your team"><Alert>{invite.error.message}</Alert></AuthPage>
  return (
    <AuthPage title={`Join ${invite.data.orgName}`}>
      <form onSubmit={form.onSubmit} className="space-y-4">
        <Alert>{form.message}</Alert>
        <Field label="Email" type="email" autoComplete="username" value={invite.data.email} readOnly />
        <Field label="Your name" name="name" autoComplete="name" required maxLength={120} error={form.fields.name} />
        <NewPassword label="Password" error={form.fields.password} />
        <Button className="w-full" disabled={form.pending}>Join</Button>
      </form>
    </AuthPage>
  )
}
