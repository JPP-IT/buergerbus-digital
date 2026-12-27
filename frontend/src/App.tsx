import { lazy, Suspense } from 'react'
import { Navigate, Route, Routes, useLocation } from 'react-router-dom'
import ProtectedRoute from './components/ProtectedRoute'
import AdminHeader from './components/AdminHeader'
import { AppLoadingScreen } from './components/AppLoadingScreen'
import PageErrorBoundary from './components/PageErrorBoundary'

import { useAuth } from './context/AuthContext'
import { getStoredToken } from './services/httpClient'
import { loadDashboardPage, preloadDashboardPage } from './pages/loadDashboardPage'
import { loadPage } from './pages/loadPage'

// Whoever opens the calendar directly gets its files while the login is still being renewed.
if (window.location.pathname === '/dashboard') preloadDashboardPage()

const DashboardPage = lazy(loadDashboardPage)
const LoginPage = lazy(() => loadPage(() => import('./pages/LoginPage')))
const ForgotPasswordPage = lazy(() => loadPage(() => import('./pages/ForgotPasswordPage')))
const ResetPasswordPage = lazy(() => loadPage(() => import('./pages/ResetPasswordPage')))
const AdminNotificationsPage = lazy(() => loadPage(() => import('./pages/AdminNotificationsPage')))
const AdminEmailPage = lazy(() => loadPage(() => import('./pages/AdminEmailPage')))
const EmailTemplatesPage = lazy(() => loadPage(() => import('./pages/EmailTemplatesPage')))
const AdminSettingsPage = lazy(() => loadPage(() => import('./pages/AdminSettingsPage')))
const AdminAuditLogsPage = lazy(() => loadPage(() => import('./pages/AdminAuditLogsPage')))
const ProfilePage = lazy(() => loadPage(() => import('./pages/ProfilePage')))
const FahrerinfosPage = lazy(() => loadPage(() => import('./pages/FahrerinfosPage')))
const FahrzeuginfosPage = lazy(() => loadPage(() => import('./pages/FahrzeuginfosPage')))
const FahrgastinfosPage = lazy(() => loadPage(() => import('./pages/FahrgastinfosPage')))
const ZieladressenPage = lazy(() => loadPage(() => import('./pages/ZieladressenPage')))
const MietanfragenPage = lazy(() => loadPage(() => import('./pages/MietanfragenPage')))
const RundmailPage = lazy(() => loadPage(() => import('./pages/RundmailPage')))
const RollenverteilungPage = lazy(() => loadPage(() => import('./pages/RollenverteilungPage')))
const InitiativenPage = lazy(() => loadPage(() => import('./pages/InitiativenPage')))
const UserProfilePage = lazy(() => loadPage(() => import('./pages/UserProfilePage')))
const PublicPage = lazy(() => loadPage(() => import('./features/pages/components/PublicPage')))
const AdminPagesPage = lazy(() => loadPage(() => import('./features/pages/admin/AdminPagesPage')))
const AdminFooterLinksPage = lazy(() => loadPage(() => import('./features/footer/admin/AdminFooterLinksPage')))

function App() {
  const { currentUser, isLoading } = useAuth()
  const { pathname } = useLocation()

  if (isLoading) return <AppLoadingScreen />

  const token = getStoredToken()

  return (
    <Suspense fallback={<div className="p-6 text-sm text-slate-500">Lade Seite...</div>}>
      <AdminHeader />
      {/* Whoever is logged out while the message stands goes to the login as on any other page. */}
      <PageErrorBoundary page={`${currentUser?.id ?? ''} ${pathname}`}>
        <Routes>
          <Route
            path="/"
            element={
              token && currentUser
                ? <Navigate to="/dashboard" replace />
                : <LoginPage />
            }
          />
          <Route path="/passwort-vergessen" element={<ForgotPasswordPage />} />
          <Route path="/reset-password" element={<ResetPasswordPage />} />
          <Route path="/konto-aktivieren" element={<ResetPasswordPage variant="invitation" />} />
          <Route path="/pages/:slug" element={<PublicPage />} />
          <Route element={<ProtectedRoute />}>
            <Route path="/dashboard" element={<DashboardPage />} />
            <Route path="/profil" element={<ProfilePage />} />
            <Route path="/users/:id/profile" element={<UserProfilePage />} />
            <Route path="/fahrzeuginfos" element={<FahrzeuginfosPage />} />
            <Route element={<ProtectedRoute allowedRoles={['admin', 'disponent', 'gast']} />}>
              <Route path="/mietanfragen" element={<MietanfragenPage />} />
            </Route>
            <Route element={<ProtectedRoute allowedRoles={['admin', 'disponent']} />}>
              <Route path="/fahrerinfos" element={<FahrerinfosPage />} />
              <Route path="/fahrgastinfos" element={<FahrgastinfosPage />} />
              <Route path="/zieladressen" element={<ZieladressenPage />} />
              <Route path="/rollenverteilung" element={<RollenverteilungPage />} />
              <Route path="/rundmail" element={<RundmailPage />} />
            </Route>
            <Route element={<ProtectedRoute allowedRoles={['admin']} />}>
              <Route path="/admin/benachrichtigungen" element={<AdminNotificationsPage />} />
              <Route path="/admin/email" element={<AdminEmailPage />} />
              <Route path="/admin/email/templates" element={<EmailTemplatesPage />} />
              <Route path="/admin/audit-logs" element={<AdminAuditLogsPage />} />
              <Route path="/admin/einstellungen" element={<AdminSettingsPage />} />
              <Route path="/initiativen" element={<InitiativenPage />} />
                <Route path="/admin/seiten" element={<AdminPagesPage />} />
                <Route path="/admin/footer-links" element={<AdminFooterLinksPage />} />
            </Route>
          </Route>
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </PageErrorBoundary>
    </Suspense>
  )
}

export default App
