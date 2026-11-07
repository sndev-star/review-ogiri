import { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { getTopics } from './topicsApi'
import type { TopicPage, TopicSort } from './topicsApi'
import { Pagination, TopicCard } from './TopicUI'

/** URLのページ番号と並び順に応じてお題を取得し、読み込み・失敗・空状態を表示する。 */
export function TopicListPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const requestedPage = Number(searchParams.get('page') ?? '1')
  const page = Number.isSafeInteger(requestedPage) && requestedPage > 0 ? requestedPage : 1
  const requestedSort = searchParams.get('sort')
  const sort: TopicSort = requestedSort === 'reviews-desc' || requestedSort === 'reviews-asc' ? requestedSort : 'newest'
  const requestKey = `${page}/${sort}`
  const [result, setResult] = useState<{ key: string; data: TopicPage | null } | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    getTopics(page, sort, controller.signal)
      .then(data => {
        if (!controller.signal.aborted) setResult({ key: requestKey, data })
      })
      .catch(cause => {
        if (controller.signal.aborted) return
        console.error(cause)
        setResult({ key: requestKey, data: null })
      })
    return () => controller.abort()
  }, [page, sort, requestKey])

  const currentResult = result?.key === requestKey ? result : null
  const data = currentResult?.data
  const loading = currentResult === null
  const error = currentResult?.data === null
  const totalPages = data ? Math.ceil(data.totalCount / data.pageSize) : 0

  return (
    <main className="page-shell">
      <section className="list-intro">
        <div>
          <p className="eyebrow"><span className="eyebrow-line" /> TOPICS</p>
          <h1 className="page-title">お題一覧</h1>
          <p className="intro-copy">ふつうはレビューしないものに、あえて星をつけてみる。<br className="desktop-break" />気になるお題から、のぞいてみてください。</p>
        </div>
        <label className="list-meta">
          <span className="meta-caption" aria-hidden="true">SORT BY</span>
          <select className="sort-select" aria-label="お題の並び順" value={sort}
            onChange={event => {
              const nextSort = event.target.value
              setSearchParams(nextSort === 'newest' ? {} : { sort: nextSort })
            }}>
            <option value="newest">新着順</option>
            <option value="reviews-desc">レビュー数が多い順</option>
            <option value="reviews-asc">レビュー数が少ない順</option>
          </select>
        </label>
      </section>

      {loading && <p className="status-message" role="status">お題を読み込んでいます…</p>}
      {error && <div className="status-message" role="alert">お題を読み込めませんでした。<button type="button" onClick={() => window.location.reload()}>再読み込み</button></div>}
      {!loading && !error && data && (
        <>
          <div className="results-line"><span>{data.totalCount} 件のお題</span><span>PAGE {data.page.toString().padStart(2, '0')}</span></div>
          {data.items.length > 0
            ? <div className="topic-grid">{data.items.map(topic => <TopicCard key={topic.id} topic={topic} />)}</div>
            : <div className="empty-list"><span aria-hidden="true">✳</span><h2>{data.totalCount > 0 ? 'このページにはお題がありません' : 'まだお題がありません'}</h2><p>{data.totalCount > 0 ? '前のページへ戻るか、最初のページからご覧ください。' : '新しいお題が登録されたら、ここに並びます。'}</p></div>}
          <Pagination current={data.page} total={totalPages} query={sort === 'newest' ? undefined : { sort }} />
        </>
      )}
    </main>
  )
}
