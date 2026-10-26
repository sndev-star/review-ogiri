import { Link, useLocation } from 'react-router-dom'
import { useState, type ReactNode } from 'react'
import type { CurrentUser } from './authApi'
import type { TopicSummary } from './topicsApi'

export function SiteHeader({ currentUser, authLoading, onLogout }: {
  currentUser: CurrentUser | null
  authLoading: boolean
  onLogout: () => Promise<void>
}) {
  const location = useLocation()
  const [signingOut, setSigningOut] = useState(false)
  const [logoutError, setLogoutError] = useState(false)

  async function handleLogout() {
    setSigningOut(true)
    setLogoutError(false)
    try {
      await onLogout()
    } catch {
      setLogoutError(true)
    } finally {
      setSigningOut(false)
    }
  }

  return (
    <header className="site-header">
      <div className="header-inner">
        <Link className="brand" to="/topics" aria-label="参考になった？ お題一覧へ">
          <span className="brand-mark" aria-hidden="true">？</span>
          <span>参考になった<span className="brand-question">？</span></span>
        </Link>
        <nav aria-label="メインナビゲーション">
          <Link className="nav-link" to="/topics" aria-current={location.pathname.startsWith('/topics') ? 'page' : undefined}>お題一覧</Link>
          {!authLoading && currentUser && <Link className="nav-link" to="/mypage" aria-current={location.pathname === '/mypage' ? 'page' : undefined}>マイページ</Link>}
          {!authLoading && currentUser?.isAdmin && <Link className="nav-link" to="/admin/topics" aria-current={location.pathname.startsWith('/admin/topics') ? 'page' : undefined}>管理画面</Link>}
          {!authLoading && (currentUser
            ? <span className="account-nav"><span className="account-name">{currentUser.displayName}</span>
              <button type="button" onClick={handleLogout} disabled={signingOut}>{signingOut ? 'ログアウト中…' : 'ログアウト'}</button></span>
            : <><Link className="nav-link" to="/login" aria-current={location.pathname === '/login' ? 'page' : undefined}>ログイン</Link>
              <Link className="nav-link" to="/register" aria-current={location.pathname === '/register' ? 'page' : undefined}>新規登録</Link></>)}
        </nav>
      </div>
      {logoutError && <p className="header-error" role="alert">ログアウトできませんでした。再度お試しください。</p>}
    </header>
  )
}

/** 平均評価は数値を正確に示し、星は0.5刻みで視覚的に示す。 */
export function Rating({ value, count }: { value: number | null; count: number }) {
  const filled = value === null ? 0 : Math.round(value * 2) / 2 / 5 * 100
  const label = value === null ? '評価はまだありません' : '平均評価 ' + value.toFixed(1) + ' / 5'

  return (
    <div className="rating" aria-label={label + '、' + count + '件のレビュー'}>
      <span className="stars" aria-hidden="true">
        <span className="stars-empty">☆☆☆☆☆</span>
        <span className="stars-filled" style={{ width: filled + '%' }}>★★★★★</span>
      </span>
      <span className="rating-number">{value === null ? '–' : value.toFixed(1)}</span>
      <span className="rating-divider" aria-hidden="true" />
      <span className="review-count">{count}件のレビュー</span>
    </div>
  )
}

export function TopicCard({ topic }: { topic: TopicSummary }) {
  return (
    <Link className="topic-card" to={'/topics/' + topic.id} aria-label={topic.name + 'のお題を見る'}>
      <div className="topic-card-image">
        <img src={topic.imageUrl} alt="" loading="lazy" />
      </div>
      <div className="topic-card-body">
        <span className="card-label">TOPIC</span>
        <h2>{topic.name}</h2>
        {topic.tags.length > 0 && <div className="tag-list" aria-label="タグ">{topic.tags.map(tag => <span key={tag}>#{tag}</span>)}</div>}
        <Rating value={topic.averageRating} count={topic.reviewCount} />
      </div>
    </Link>
  )
}

function PageLink({ page, children, current = false, basePath }: {
  page: number
  children: ReactNode
  current?: boolean
  basePath: string
}) {
  return (
    <Link className={'page-link' + (current ? ' is-current' : '')} to={basePath + '?page=' + page}
      aria-current={current ? 'page' : undefined}>{children}</Link>
  )
}

export function Pagination({ current, total, basePath = '/topics', label = 'お題一覧のページ' }: { current: number; total: number; basePath?: string; label?: string }) {
  if (total <= 1) return null

  const start = Math.max(1, Math.min(current - 2, total - 4))
  const pages = Array.from({ length: Math.min(5, total) }, (_, index) => start + index)

  return (
    <nav className="pagination" aria-label={label}>
      {current > 1 ? <PageLink page={current - 1} basePath={basePath}>← 前へ</PageLink> : <span className="page-link is-disabled">← 前へ</span>}
      <span className="page-numbers">
        {pages.map(page => <PageLink key={page} page={page} current={page === current} basePath={basePath}>{page}</PageLink>)}
      </span>
      <span className="page-position">{current} / {total}</span>
      {current < total ? <PageLink page={current + 1} basePath={basePath}>次へ →</PageLink> : <span className="page-link is-disabled">次へ →</span>}
    </nav>
  )
}
