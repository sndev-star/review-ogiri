import { useCallback, useEffect, useRef, useState } from 'react'
import { createBrowserRouter, RouterProvider, Link, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { getCurrentUser, logout, type CurrentUser } from './authApi'
import { ReviewPostPage } from './ReviewPostPage'
import { ReviewDetailPage } from './ReviewDetailPage'
import { ReviewEditPage } from './ReviewEditPage'
import { LoginPage } from './LoginPage'
import { ReviewFeedPage } from './ReviewFeedPage'
import { TopicListPage } from './TopicListPage'
import { TopicDetailPage } from './TopicDetailPage'
import { SiteHeader } from './TopicUI'
import { AdminTopicListPage } from './AdminTopicListPage'
import { AdminReviewDetailPage, AdminReviewListPage } from './AdminReviewPages'
import { AdminAccountCleanupPage } from './AdminAccountCleanupPage'
import { AdminTopicCreatePage } from './AdminTopicCreatePage'
import { RegisterPage } from './RegisterPage'
import { ConfirmEmailPage, VerifyEmailPage } from './EmailConfirmationPages'
import { ForgotPasswordPage, ResetPasswordPage } from './PasswordResetPages'
import { PageScroll } from './PageScroll'
import { AdminTopicEditPage } from './AdminTopicEditPage'
import { MyPage } from './MyPage'
import { PublicProfilePage } from './PublicProfilePage'
import { ProfileEditPage } from './ProfileEditPage'
import { AccountSettingsPage, PasswordChangePage } from './AccountPages'
import { TermsPage } from './TermsPage'
import { PrivacyPolicyPage } from './PrivacyPolicyPage'
import { PageMetadata } from './PageMetadata'
import { PageAnalytics } from './PageAnalytics'

/** 画面の導線を制限する。登録APIでも管理者権限を検証する。 */
function AdminOnly({ currentUser, authLoading, authError, children }: {
  currentUser: CurrentUser | null
  authLoading: boolean
  authError: boolean
  children: React.ReactNode
}) {
  const location = useLocation()
  if (authLoading) return <main className="page-shell"><p className="status-message" role="status">ログイン状態を確認しています…</p></main>
  if (authError) return <main className="page-shell"><p className="status-message" role="alert">ログイン状態を確認できませんでした。再読み込みしてお試しください。</p></main>
  if (!currentUser) return <Navigate to="/login" replace state={{ returnTo: location.pathname }} />
  if (!currentUser.isAdmin) return <main className="page-shell not-found"><h1>管理者専用の画面です</h1><Link to="/topics">お題一覧へ戻る →</Link></main>
  return children
}

/** 公開画面とログイン画面を切り替え、Cookieの認証状態を表示に反映する。 */
function AppContent() {
  const [currentUser, setCurrentUser] = useState<CurrentUser | null>(null)
  const [authLoading, setAuthLoading] = useState(true)
  const [authError, setAuthError] = useState(false)
  const leaveGuard = useRef<(() => boolean) | null>(null)
  const onLeaveGuardChange = useCallback((guard: (() => boolean) | null) => { leaveGuard.current = guard }, [])

  useEffect(() => {
    const controller = new AbortController()
    getCurrentUser(controller.signal)
      .then(user => { setCurrentUser(user); setAuthError(false) })
      .catch(() => { if (!controller.signal.aborted) setAuthError(true) })
      .finally(() => { if (!controller.signal.aborted) setAuthLoading(false) })
    return () => controller.abort()
  }, [])

  async function handleLogout() {
    if (leaveGuard.current && !leaveGuard.current()) return
    await logout()
    setCurrentUser(null)
  }

  return (
    <>
      <PageScroll />
      <PageMetadata />
      <PageAnalytics />
      <SiteHeader currentUser={currentUser} authLoading={authLoading} onLogout={handleLogout} />
      <Routes>
        {['/', '/reviews'].map(path => <Route key={path} path={path} element={<ReviewFeedPage currentUser={currentUser} authLoading={authLoading} authError={authError} />} />)}
        <Route path="/topics" element={<TopicListPage />} />
        <Route path="/users/:userId" element={<PublicProfilePage currentUser={currentUser} authLoading={authLoading} authError={authError} />} />
        <Route path="/mypage" element={<MyPage currentUser={currentUser} authLoading={authLoading} authError={authError} />} />
        <Route path="/mypage/account" element={<AccountSettingsPage currentUser={currentUser} authLoading={authLoading} authError={authError}
          onSignedOut={() => setCurrentUser(null)} onLeaveGuardChange={onLeaveGuardChange} />} />
        <Route path="/mypage/account/password" element={<PasswordChangePage currentUser={currentUser} authLoading={authLoading} authError={authError} onLeaveGuardChange={onLeaveGuardChange} />} />
        <Route path="/mypage/profile/edit" element={<ProfileEditPage currentUser={currentUser} authLoading={authLoading} authError={authError} onLeaveGuardChange={onLeaveGuardChange}
          onProfileSaved={displayName => setCurrentUser(user => user ? { ...user, displayName } : null)} />} />
        <Route path="/topics/:id" element={<TopicDetailPage currentUser={currentUser} authLoading={authLoading} authError={authError} />} />
        <Route path="/topics/:id/reviews/new" element={<ReviewPostPage currentUser={currentUser} authLoading={authLoading} authError={authError} onLeaveGuardChange={onLeaveGuardChange} />} />
        <Route path="/reviews/:id" element={<ReviewDetailPage currentUser={currentUser} authLoading={authLoading} authError={authError} />} />
        <Route path="/reviews/:id/edit" element={<ReviewEditPage currentUser={currentUser} authLoading={authLoading} authError={authError} onLeaveGuardChange={onLeaveGuardChange} />} />
        <Route path="/login" element={<LoginPage currentUser={currentUser} authLoading={authLoading}
          authError={authError} onLogin={setCurrentUser} />} />
        <Route path="/register" element={<RegisterPage currentUser={currentUser} authLoading={authLoading} />} />
        <Route path="/verify-email" element={<VerifyEmailPage />} />
        <Route path="/confirm-email" element={<ConfirmEmailPage />} />
        <Route path="/forgot-password" element={<ForgotPasswordPage />} />
        <Route path="/reset-password" element={<ResetPasswordPage />} />
        <Route path="/terms" element={<TermsPage />} />
        <Route path="/privacy" element={<PrivacyPolicyPage />} />
        <Route path="/admin/topics" element={<AdminOnly currentUser={currentUser} authLoading={authLoading} authError={authError}><AdminTopicListPage onLeaveGuardChange={onLeaveGuardChange} /></AdminOnly>} />
        <Route path="/admin/topics/new" element={<AdminOnly currentUser={currentUser} authLoading={authLoading} authError={authError}><AdminTopicCreatePage onLeaveGuardChange={onLeaveGuardChange} /></AdminOnly>} />
        <Route path="/admin/topics/:id/edit" element={<AdminOnly currentUser={currentUser} authLoading={authLoading} authError={authError}><AdminTopicEditPage onLeaveGuardChange={onLeaveGuardChange} /></AdminOnly>} />
        <Route path="/admin/reviews" element={<AdminOnly currentUser={currentUser} authLoading={authLoading} authError={authError}><AdminReviewListPage /></AdminOnly>} />
        <Route path="/admin/reviews/:id" element={<AdminOnly currentUser={currentUser} authLoading={authLoading} authError={authError}><AdminReviewDetailPage /></AdminOnly>} />
        <Route path="/admin/unconfirmed-accounts" element={<AdminOnly currentUser={currentUser} authLoading={authLoading} authError={authError}><AdminAccountCleanupPage /></AdminOnly>} />
        <Route path="*" element={<Navigate to="/topics" replace />} />
      </Routes>
      <footer className="site-footer">
        <div>
          <Link to="/">参考になった？</Link>
          <nav className="footer-policy-links" aria-label="サイトの規約">
            <Link to="/terms">利用規約</Link>
            <Link to="/privacy">プライバシーポリシー</Link>
          </nav>
        </div>
      </footer>
    </>
  )
}

/** データルーターで入力中の画面離脱をブロックできるようにする。 */
export default function App() {
  const [router] = useState(() => createBrowserRouter([{ path: "*", element: <AppContent /> }]))
  return <RouterProvider router={router} />
}
