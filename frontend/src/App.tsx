import { useEffect, useState } from 'react'
import { BrowserRouter, Link, Navigate, Route, Routes } from 'react-router-dom'
import { getCurrentUser, logout, type CurrentUser } from './authApi'
import { LoginPage } from './LoginPage'
import { TopicListPage } from './TopicListPage'
import { TopicDetailPage } from './TopicDetailPage'
import { SiteHeader } from './TopicUI'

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
        <Route path="*" element={<Navigate to="/topics" replace />} />
      </Routes>
      <footer className="site-footer">
        <div><Link to="/topics">参考になった？</Link><span>レビューされないものを、レビューするサイト。</span></div>
      </footer>
    </BrowserRouter>
  )
}
