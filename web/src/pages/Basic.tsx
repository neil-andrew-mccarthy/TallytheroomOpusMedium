import { Link } from 'react-router'
import { Card, linkClass } from '../components/ui'
import { useMe } from '../session'

export function PageTitle({ children }: { children: string }) {
  return <h1 className="mb-6 text-2xl font-semibold tracking-tight">{children}</h1>
}

export function Dashboard() {
  const { data: me } = useMe()
  return (
    <>
      <PageTitle>Dashboard</PageTitle>
      <Card title={`Welcome, ${me?.name ?? ''}`}>
        <p className="text-sm text-text-secondary">
          Your events, registrations and revenue will appear here.
          {me?.role === 'admin' && (
            <> For now, you can <Link to="/settings" className={linkClass}>set your brand colour and invite your team</Link>.</>
          )}
        </p>
      </Card>
    </>
  )
}

export function ComingSoon({ title, text }: { title: string; text: string }) {
  return (
    <>
      <PageTitle>{title}</PageTitle>
      <Card title="Not built yet"><p className="text-sm text-text-secondary">{text}</p></Card>
    </>
  )
}

export function NotFound() {
  return (
    <>
      <PageTitle>Page not found</PageTitle>
      <Link to="/" className={linkClass}>Go to the dashboard</Link>
    </>
  )
}
