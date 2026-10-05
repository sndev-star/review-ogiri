import { useEffect, useState } from 'react'
import { BrowserRouter, Link, Navigate, Route, Routes } from 'react-router-dom'
import { getCurrentUser, logout, type CurrentUser } from './authApi'
import { LoginPage } from './LoginPage'
import { TopicListPage } from './TopicListPage'
import { TopicDetailPage } from './TopicDetailPage'
import { SiteHeader } from './TopicUI'
import { AdminTopicListPage } from './AdminTopicListPage'
import { AdminTopicCreatePage } from './AdminTopicCreatePage'
import { RegisterPage } from './RegisterPage'
import { ConfirmEmailPage, VerifyEmailPage } from './EmailConfirmationPages'

/** 画面の導線を制限する。登録APIでも管理者権限を検証する。 */
function AdminOnly({ currentUser, authLoading, authError, children }: {
  currentUser: CurrentUser | null
  authLoading: boolean
  authError: boolean
  children: React.ReactNode
}) {
  if (authLoading) return <main className="page-shell"><p className="status-message" role="status">ログイン状態を確認しています…</p></main>
  if (authError) return <main className="page-shell"><p className="status-message" role="alert">ログイン状態を確認できませんでした。再読み込みしてお試しください。</p></main>
  if (!currentUser) return <Navigate to="/login" replace />
  if (!currentUser.isAdmin) return <main className="page-shell not-found"><h1>管理者専用の画面です</h1><Link to="/topics">お題一覧へ戻る →</Link></main>
  return children
}

/** 公開画面とログイン画面を切り替え、Cookieの認証状態を表示に反映する。 */
export default function App() {
  const [currentUser, setCurrentUser] = useState<CurrentUser | null>(null)
  const [authLoading, setAuthLoading] = useState(true)
  const [authError, setAuthError] = useState(false)

  useEffect(() => {
    const controller = new AbortController()
    getCurrentUser(controller.signal)
      .then(user => { setCurrentUser(user); setAuthError(false) })
      .catch(() => { if (!controller.signal.aborted) setAuthError(true) })
      .finally(() => { if (!controller.signal.aborted) setAuthLoading(false) })
    return () => controller.abort()
  }, [])

  async function handleLogout() {
    await logout()
    setCurrentUser(null)
  }

  return (
    <BrowserRouter>
      <SiteHeader currentUser={currentUser} authLoading={authLoading} onLogout={handleLogout} />
      <Routes>
        <Route path="/" element={<Navigate to="/topics" replace />} />
        <Route path="/topics" element={<TopicListPage />} />
        <Route path="/topics/:id" element={<TopicDetailPage />} />
        <Route path="/login" element={<LoginPage currentUser={currentUser} authLoading={authLoading}
          authError={authError} onLogin={setCurrentUser} />} />
        <Route path="/register" element={<RegisterPage currentUser={currentUser} authLoading={authLoading} />} />
        <Route path="/verify-email" element={<VerifyEmailPage />} />
        <Route path="/confirm-email" element={<ConfirmEmailPage />} />
        {/* 規約本文は後日追加する。現段階ではリンク先だけを確保する。 */}
        <Route path="/terms" element={<main className="page-shell" aria-label="利用規約" />} />
        <Route path="/privacy" element={<main className="page-shell" aria-label="プライバシーポリシー" />} />
        <Route path="/admin/topics" element={<AdminOnly currentUser={currentUser} authLoading={authLoading} authError={authError}><AdminTopicListPage /></AdminOnly>} />
        <Route path="/admin/topics/new" element={<AdminOnly currentUser={currentUser} authLoading={authLoading} authError={authError}><AdminTopicCreatePage /></AdminOnly>} />
        <Route path="*" element={<Navigate to="/topics" replace />} />
      </Routes>
      <footer className="site-footer">
        <div><Link to="/topics">参考になった？</Link><span>レビューされないものを、レビューするサイト。</span></div>
        <nav className="footer-policy-links" aria-label="サイトの規約"><Link to="/terms">利用規約</Link><Link to="/privacy">プライバシーポリシー</Link></nav>
      </footer>
    </BrowserRouter>
  )
}
