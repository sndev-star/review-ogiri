import { Link, useLocation } from 'react-router-dom'
import { useEffect, useId, useRef, useState, type ReactNode } from 'react'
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
          <img className="brand-mark" src={`${import.meta.env.BASE_URL}site-logo.png`} alt="" width={44} height={44} />
          <span>参考になった<span className="brand-question">？</span></span>
        </Link>
        <nav aria-label="メインナビゲーション">
          <Link className="nav-link" to="/topics" aria-current={location.pathname.startsWith('/topics') ? 'page' : undefined}>お題一覧</Link>
          {!authLoading && currentUser?.isAdmin && <Link className="nav-link" to="/admin/topics" aria-current={location.pathname.startsWith('/admin/topics') ? 'page' : undefined}>管理画面</Link>}
          {!authLoading && (currentUser
            ? <AccountMenu key={`${currentUser.id}:${location.key}`} currentUser={currentUser} signingOut={signingOut} onLogout={handleLogout} />
            : <><Link className="nav-link" to="/login" aria-current={location.pathname === '/login' ? 'page' : undefined}>ログイン</Link>
              <Link className="nav-link" to="/register" aria-current={location.pathname === '/register' ? 'page' : undefined}>新規登録</Link></>)}
        </nav>
      </div>
      {logoutError && <p className="header-error" role="alert">ログアウトできませんでした。再度お試しください。</p>}
    </header>
  )
}

/** 通常のリンク・ボタンとしてTabで操作できる、ユーザー名からの開閉メニュー。 */
function AccountMenu({ currentUser, signingOut, onLogout }: {
  currentUser: CurrentUser; signingOut: boolean; onLogout: () => Promise<void>
}) {
  const [open, setOpen] = useState(false)
  const container = useRef<HTMLDivElement>(null)
  const trigger = useRef<HTMLButtonElement>(null)
  const menuId = useId()
  const location = useLocation()

  useEffect(() => {
    if (!open) return
    function handleOutside(event: PointerEvent) {
      if (event.target instanceof Node && !container.current?.contains(event.target)) setOpen(false)
    }
    function handleEscape(event: KeyboardEvent) {
      if (event.key !== 'Escape') return
      setOpen(false)
      trigger.current?.focus()
    }
    document.addEventListener('pointerdown', handleOutside)
    document.addEventListener('keydown', handleEscape)
    return () => {
      document.removeEventListener('pointerdown', handleOutside)
      document.removeEventListener('keydown', handleEscape)
    }
  }, [open])

  return <div className="account-nav" ref={container} onBlur={event => {
    if (!event.currentTarget.contains(event.relatedTarget)) setOpen(false)
  }}>
    <button className="account-trigger" type="button" ref={trigger} aria-expanded={open} aria-controls={menuId}
      onClick={() => setOpen(value => !value)}>
      <span className="account-name">{currentUser.displayName}</span>
      <svg className="account-chevron" width="12" height="12" viewBox="0 0 12 12" aria-hidden="true"><path d="m2 4 4 4 4-4" /></svg>
    </button>
    {open && <div className="account-dropdown" id={menuId}>
      <Link to="/mypage" aria-current={location.pathname === '/mypage' ? 'page' : undefined}>マイページ</Link>
      <button type="button" onClick={onLogout} disabled={signingOut}>{signingOut ? 'ログアウト中…' : 'ログアウト'}</button>
    </div>}
  </div>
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

function PageLink({ page, children, current = false, basePath, query }: {
  page: number
  children: ReactNode
  current?: boolean
  basePath: string
  query?: Record<string, string>
}) {
  return (
    <Link className={'page-link' + (current ? ' is-current' : '')} to={basePath + '?' + new URLSearchParams({ page: String(page), ...query })}
      aria-current={current ? 'page' : undefined}>{children}</Link>
  )
}

export function Pagination({ current, total, basePath = '/topics', label = 'お題一覧のページ', query }: { current: number; total: number; basePath?: string; label?: string; query?: Record<string, string> }) {
  if (total <= 1) return null

  const start = Math.max(1, Math.min(current - 2, total - 4))
  const pages = Array.from({ length: Math.min(5, total) }, (_, index) => start + index)

  return (
    <nav className="pagination" aria-label={label}>
      {current > 1 ? <PageLink page={current - 1} basePath={basePath} query={query}>← 前へ</PageLink> : <span className="page-link is-disabled">← 前へ</span>}
      <span className="page-numbers">
        {pages.map(page => <PageLink key={page} page={page} current={page === current} basePath={basePath} query={query}>{page}</PageLink>)}
      </span>
      <span className="page-position">{current} / {total}</span>
      {current < total ? <PageLink page={current + 1} basePath={basePath} query={query}>次へ →</PageLink> : <span className="page-link is-disabled">次へ →</span>}
    </nav>
  )
}
