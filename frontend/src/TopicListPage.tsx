import { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { getTopics } from './topicsApi'
import type { TopicPage } from './topicsApi'
import { Pagination, TopicCard } from './TopicUI'

/** URLのページ番号に応じてお題を取得し、読み込み・失敗・空状態を表示する。 */
export function TopicListPage() {
  const [searchParams] = useSearchParams()
  const requestedPage = Number(searchParams.get('page') ?? '1')
  const page = Number.isSafeInteger(requestedPage) && requestedPage > 0 ? requestedPage : 1
  const [data, setData] = useState<TopicPage | null>(null)
  const [error, setError] = useState(false)

  useEffect(() => {
    const controller = new AbortController()
    getTopics(page, controller.signal)
      .then(result => { setData(result); setError(false) })
      .catch(cause => { if (!controller.signal.aborted) { console.error(cause); setError(true) } })
    return () => controller.abort()
  }, [page])

  const loading = !error && (!data || data.page !== page)
  const totalPages = data ? Math.ceil(data.totalCount / data.pageSize) : 0

  return (
    <main className="page-shell">
      <section className="list-intro">
        <div>
          <p className="eyebrow"><span className="eyebrow-line" /> TOPICS</p>
          <h1 className="page-title">お題一覧</h1>
          <p className="intro-copy">ふつうはレビューしないものに、あえて星をつけてみる。<br className="desktop-break" />気になるお題から、のぞいてみてください。</p>
        </div>
        <div className="list-meta" aria-label="並び順">
          <span className="meta-caption">SORT BY</span>
          <span className="sort-label">新着順 <span aria-hidden="true">↓</span></span>
        </div>
      </section>

      {loading && <p className="status-message" role="status">お題を読み込んでいます…</p>}
      {error && <div className="status-message" role="alert">お題を読み込めませんでした。<button type="button" onClick={() => window.location.reload()}>再読み込み</button></div>}
      {!loading && !error && data && (
        <>
          <div className="results-line"><span>{data.totalCount} 件のお題</span><span>PAGE {data.page.toString().padStart(2, '0')}</span></div>
          {data.items.length > 0
            ? <div className="topic-grid">{data.items.map(topic => <TopicCard key={topic.id} topic={topic} />)}</div>
            : <div className="empty-list"><span aria-hidden="true">✳</span><h2>{data.totalCount > 0 ? 'このページにはお題がありません' : 'まだお題がありません'}</h2><p>{data.totalCount > 0 ? '前のページへ戻るか、最初のページからご覧ください。' : '新しいお題が登録されたら、ここに並びます。'}</p></div>}
          <Pagination current={data.page} total={totalPages} />
        </>
      )}
    </main>
  )
}
