import { useEffect, useRef, useState } from 'react'
import { Link, useBlocker, useSearchParams } from 'react-router-dom'
import { getAdminTopics, type AdminTopicPage } from './adminTopicsApi'
import { Pagination } from './TopicUI'
import { TopicDeleteButton } from './TopicDeleteButton'

/** 登録直後にも新着のお題を確認できる管理者用の入口。 */
export function AdminTopicListPage({ onLeaveGuardChange }: { onLeaveGuardChange?: (guard: (() => boolean) | null) => void }) {
  const [searchParams, setSearchParams] = useSearchParams()
  const requestedPage = Number(searchParams.get('page') ?? '1')
  const page = Number.isSafeInteger(requestedPage) && requestedPage > 0 ? requestedPage : 1
  const [data, setData] = useState<AdminTopicPage | null>(null)
  const [error, setError] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [revision, setRevision] = useState(0)
  const deleted = useRef(false)
  const blocker = useBlocker(() => deleting && !deleted.current)
  useEffect(() => { if (blocker.state === 'blocked') blocker.reset() }, [blocker])
  useEffect(() => {
    onLeaveGuardChange?.(() => !deleting)
    return () => onLeaveGuardChange?.(null)
  }, [deleting, onLeaveGuardChange])
  useEffect(() => {
    if (!deleting) return
    const warn = (event: BeforeUnloadEvent) => { event.preventDefault(); event.returnValue = '' }
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [deleting])

  useEffect(() => {
    const controller = new AbortController()
    getAdminTopics(page, controller.signal)
      .then(result => { setData(result); setError(false) })
      .catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [page, revision])

  function handleDeleted() {
    deleted.current = true
    setData(null)
    setError(false)
    const nextPage = page > 1 && data?.items.length === 1 ? page - 1 : page
    setSearchParams({ ...(nextPage > 1 ? { page: String(nextPage) } : {}), deleted: '1' }, { replace: true })
    setRevision(value => value + 1)
  }

  const loading = !error && (!data || data.page !== page)

  return (
    <main className="page-shell admin-shell">
      <div className="admin-heading">
        <div><p className="eyebrow"><span className="eyebrow-line" /> ADMIN</p><h1 className="page-title">お題管理</h1></div>
        <Link className="admin-primary-link" to="/admin/topics/new">お題を新規登録</Link>
      </div>
      <nav className="admin-cleanup-actions" aria-label="管理メニュー">
        <Link className="confirmation-link" to="/admin/reviews">非公開レビューを管理する →</Link>
        <Link className="confirmation-link" to="/admin/unconfirmed-accounts">未確認アカウントの整理 →</Link>
      </nav>
      {searchParams.get('created') === '1' && <p className="form-success" role="status">お題を登録しました。</p>}
      {searchParams.get('updated') === '1' && <p className="form-success" role="status">お題を更新しました。</p>}
      {searchParams.get('deleted') === '1' && <p className="form-success" role="status">お題を削除しました。</p>}
      {loading && <p className="status-message" role="status">お題を読み込んでいます…</p>}
      {error && <p className="status-message" role="alert">お題を読み込めませんでした。再読み込みしてお試しください。</p>}
      {!loading && !error && data && (data.items.length === 0
        ? <div className="empty-list"><h2>お題がまだ登録されていません。</h2><p>最初のお題を登録してください。</p><Link className="admin-primary-link" to="/admin/topics/new">お題を新規登録</Link></div>
        : <>
          <p className="admin-count">{data.totalCount} 件のお題・新着順</p>
          <div className="admin-topic-list">{data.items.map(topic => (
            <article className="admin-topic-row" key={topic.id}>
              <img src={topic.imageUrl} alt="" loading="lazy" />
              <div><h2>{topic.name}</h2><span className={`publication-status ${topic.isPublished ? 'published' : 'private'}`}>{topic.isPublished ? '公開中' : '非公開'}</span><p>登録日 {new Date(topic.createdAt).toLocaleDateString('ja-JP')} · {topic.reviewCount}件のレビュー</p></div>
              <div className="admin-topic-actions"><Link to={`/admin/topics/${topic.id}/edit`} aria-label={`${topic.name}を編集`}>編集</Link>{topic.isPublished && <Link to={`/topics/${topic.id}`}>公開ページを見る</Link>}
                <TopicDeleteButton topic={topic} disabled={deleting} onBusyChange={busy => { if (busy) deleted.current = false; setDeleting(busy) }} onDeleted={handleDeleted} />
              </div>
            </article>
          ))}</div>
          <Pagination current={data.page} total={Math.ceil(data.totalCount / data.pageSize)} basePath="/admin/topics" />
        </>)}
    </main>
  )
}
