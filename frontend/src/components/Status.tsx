import type { AlertStatus } from '../api/types'

// Status always pairs color with an icon and a word, never color alone.
const alertStatus: Record<AlertStatus, { icon: string; label: string; tone: string }> = {
  open: { icon: '▲', label: 'Otwarty', tone: 'critical' },
  acknowledged: { icon: '●', label: 'Potwierdzony', tone: 'warning' },
  resolved: { icon: '✓', label: 'Zakończony', tone: 'good' },
}

export function AlertStatusBadge({ status }: { status: AlertStatus }) {
  const s = alertStatus[status]
  return (
    <span className={`badge badge-${s.tone}`}>
      <span aria-hidden>{s.icon}</span> {s.label}
    </span>
  )
}

export function OnlineBadge({ online }: { online: boolean }) {
  return online ? (
    <span className="badge badge-good">
      <span aria-hidden>●</span> Online
    </span>
  ) : (
    <span className="badge badge-muted">
      <span aria-hidden>○</span> Offline
    </span>
  )
}

export function ModeBadge({ label }: { label: string }) {
  return <span className="badge badge-muted">{label}</span>
}
