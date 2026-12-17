import { lazy, Suspense } from 'react'
import { Navigate, Route, Routes } from 'react-router'
import { useAuth } from './auth/AuthContext'
import { Layout } from './components/Layout'
import { LiveTelemetryProvider } from './live/LiveTelemetry'
import { AccountPage } from './pages/AccountPage'
import { AdminDevicesPage } from './pages/AdminDevicesPage'
import { AdminUsersPage } from './pages/AdminUsersPage'
import { AdminAiPage } from './pages/AdminAiPage'
import { AlertsPage } from './pages/AlertsPage'
import { ReportsPage } from './pages/ReportsPage'
import { DashboardListPage } from './pages/DashboardListPage'
import { DashboardPage } from './pages/DashboardPage'
import { LoginPage } from './pages/LoginPage'

// The chart pages carry the charting library: loaded only when opened.
const DevicePage = lazy(() => import('./pages/DevicePage').then((m) => ({ default: m.DevicePage })))
const ExplorePage = lazy(() => import('./pages/ExplorePage').then((m) => ({ default: m.ExplorePage })))
const DashboardViewPage = lazy(() =>
  import('./pages/DashboardViewPage').then((m) => ({ default: m.DashboardViewPage })),
)

function SignedIn() {
  const { user, loading } = useAuth()
  if (loading) return <p className="muted center">Wczytywanie…</p>
  if (!user) return <Navigate to="/login" replace />
  return (
    <LiveTelemetryProvider>
      <Layout />
    </LiveTelemetryProvider>
  )
}

function AdminOnly({ children }: { children: React.ReactNode }) {
  const { user } = useAuth()
  return user?.role === 'Admin' ? children : <Navigate to="/" replace />
}

export default function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route element={<SignedIn />}>
        <Route index element={<DashboardPage />} />
        <Route
          path="devices/:id"
          element={
            <Suspense fallback={<p className="muted">Wczytywanie…</p>}>
              <DevicePage />
            </Suspense>
          }
        />
        <Route
          path="explore"
          element={
            <Suspense fallback={<p className="muted">Wczytywanie…</p>}>
              <ExplorePage />
            </Suspense>
          }
        />
        <Route path="alerts" element={<AlertsPage />} />
        <Route path="reports" element={<ReportsPage />} />
        <Route path="dashboards" element={<DashboardListPage />} />
        <Route
          path="dashboards/:id"
          element={
            <Suspense fallback={<p className="muted">Wczytywanie…</p>}>
              <DashboardViewPage />
            </Suspense>
          }
        />
        <Route path="account" element={<AccountPage />} />
        <Route
          path="admin/devices"
          element={
            <AdminOnly>
              <AdminDevicesPage />
            </AdminOnly>
          }
        />
        <Route
          path="admin/ai"
          element={
            <AdminOnly>
              <AdminAiPage />
            </AdminOnly>
          }
        />
        <Route
          path="admin/users"
          element={
            <AdminOnly>
              <AdminUsersPage />
            </AdminOnly>
          }
        />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}
