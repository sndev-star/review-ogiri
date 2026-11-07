import { useEffect, useState } from 'react'
import { Link, useLocation, useParams, useSearchParams } from 'react-router-dom'
import { getTopic } from './topicsApi'
import type { TopicDetail } from './topicsApi'
import type { CurrentUser } from './authApi'
import { Pagination, Rating } from './TopicUI'
import { getTopicReviews, type ReviewPage, type ReviewSummary, type ReviewSort } from './reviewsApi'
import { ReviewAction } from './ReviewAction'
import { HelpfulVoteButton, type VoteAuth } from './HelpfulVoteButton'

/** 公開中のお題と集計・レビュー一覧、投稿画面への入口を表示する。 */
export function TopicDetailPage({ currentUser, authLoading, authError }: { currentUser: CurrentUser | null; authLoading: boolean; authError: boolean }) {
  const { id } = useParams()
  const location = useLocation()
  const reviewDeleted = (location.state as { reviewDeleted?: boolean } | null)?.reviewDeleted
  const [result, setResult] = useState<{ id: string; topic: TopicDetail | null } | null>(null)
  const [errorId, setErrorId] = useState<string | null>(null)
  const topic = result !== null && result.id === id ? result.topic : undefined
  const error = errorId === id

  useEffect(() => {
    if (!id) return
    const controller = new AbortController()
    getTopic(id, controller.signal)
      .then(topic => { setResult({ id, topic }); setErrorId(null) })
      .catch(cause => { if (!controller.signal.aborted) { console.error(cause); setErrorId(id) } })
    return () => controller.abort()
  }, [id])

  return (
    <main className="page-shell detail-shell">
      {reviewDeleted && <p className="form-success" role="status">レビューを削除しました。</p>}
      {topic === undefined && !error && <p className="status-message" role="status">お題を読み込んでいます…</p>}
      {error && <div className="status-message" role="alert">お題を読み込めませんでした。<button type="button" onClick={() => window.location.reload()}>再読み込み</button></div>}
      {topic === null && !error && (
        <div className="not-found">
          <p className="eyebrow">NOT FOUND</p>
          <h1 className="page-title">お題が見つかりません</h1>
          <p>削除されたか、URLが間違っている可能性があります。</p>
          <Link to="/topics">お題一覧へ戻る →</Link>
        </div>
      )}
      {topic && !error && (
        <>
          <section className="detail-hero">
            <div className="detail-image"><img src={topic.imageUrl} alt={topic.name + 'のお題画像'} /></div>
            <div className="detail-info">
              <h1>{topic.name}</h1>
              {topic.tags.length > 0 && <div className="tag-list" aria-label="タグ">{topic.tags.map(tag => <span key={tag}>#{tag}</span>)}</div>}
              <div className="detail-rating"><Rating value={topic.averageRating} count={topic.reviewCount} /></div>
              <ReviewAction topicId={topic.id} currentUser={currentUser} authLoading={authLoading} authError={authError} />
            </div>
          </section>
          <TopicReviews topicId={String(topic.id)} currentUser={currentUser} authLoading={authLoading} authError={authError} />
          <Link className="back-link" to="/topics">← お題一覧へ戻る</Link>
        </>
      )}
    </main>
  )
}

function TopicReviews({ topicId, ...auth }: { topicId: string } & VoteAuth) {
  const [params] = useSearchParams()
  const value = Number(params.get('page') ?? 1)
  const page = Number.isSafeInteger(value) && value >= 1 && (value - 1) * 6 <= 2147483647 ? value : 1
  const sort = params.get('sort') === 'popular' ? 'popular' : 'newest'
  return <ReviewList key={`${topicId}:${page}:${sort}:${auth.currentUser?.id ?? ''}:${auth.authLoading}:${auth.authError}`} topicId={topicId} page={page} sort={sort} {...auth} />
}

/** ページ単位で取得し、失敗してもお題情報と投稿導線は利用できるようにする。 */
function ReviewList({ topicId, page, sort, ...auth }: { topicId: string; page: number; sort: ReviewSort } & VoteAuth) {
  const [, setParams] = useSearchParams()
  const [result, setResult] = useState<ReviewPage | null>()
  const [error, setError] = useState(false)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    const controller = new AbortController()
    getTopicReviews(topicId, page, controller.signal, sort).then(value => {
      if (!controller.signal.aborted) setResult(value)
    }).catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [topicId, page, sort, attempt])

  return <section className="reviews-section" aria-labelledby="reviews-heading">
    <div className="section-heading">
      <div><p className="eyebrow"><span className="eyebrow-line" aria-hidden="true" /> REVIEWS</p><h2 id="reviews-heading">このお題のレビュー{result && `（${result.totalCount}件）`}</h2></div>
      <select className="sort-select" aria-label="レビューの並び順" value={sort}
        onChange={event => setParams(event.target.value === 'popular' ? { sort: 'popular' } : {})}>
        <option value="newest">新着順</option><option value="popular">人気順</option>
      </select>
    </div>
    {error ? <p className="status-message" role="alert">レビューを読み込めませんでした。<button type="button" onClick={() => { setError(false); setAttempt(value => value + 1) }}>再読み込み</button></p>
      : result === undefined ? <p className="status-message" role="status">レビューを読み込んでいます…</p>
        : result === null ? <p className="status-message">お題が見つかりません。削除された可能性があります。</p>
          : <>
            {result.items.length > 0 ? <div className="review-list">{result.items.map(review => <ReviewRow key={review.id} review={review} {...auth} />)}</div>
              : <div className="reviews-empty"><span className="empty-symbol" aria-hidden="true">“</span>
                <h3>{result.totalCount === 0 ? 'まだレビューがありません。' : 'このページにはレビューがありません。'}</h3>
                {result.totalCount === 0 ? <p>最初のレビューを投稿してみませんか？</p> : <Link to={`/topics/${topicId}${sort === 'popular' ? '?sort=popular' : ''}`}>最初のページへ戻る</Link>}
              </div>}
            <Pagination current={result.page} total={Math.ceil(result.totalCount / result.pageSize)} basePath={`/topics/${topicId}`} label="レビュー一覧のページ" query={sort === 'popular' ? { sort } : undefined} />
          </>}
  </section>
}

function ReviewRow({ review, ...auth }: { review: ReviewSummary } & VoteAuth) {
  const [expanded, setExpanded] = useState(false)
  // 改行の多い本文も省略対象にし、一覧から離れず全文を読めるようにする。
  const long = review.body.length > 140 || review.body.split('\n').length > 3
  const bodyId = `review-body-${review.id}`
  return <article className="review-row" aria-labelledby={`review-title-${review.id}`}>
    <div className="review-row-author"><strong>{review.authorId ? <Link to={`/users/${encodeURIComponent(review.authorId)}`}>{review.authorName}</Link> : review.authorName}</strong>
      <time dateTime={review.createdAt}>{new Date(review.createdAt).toLocaleDateString('ja-JP')}</time>
    </div>
    <div className="review-row-content">
      <p className="review-row-score" aria-label={`評価 ${review.rating}点 / 5点`}><span aria-hidden="true">{'★'.repeat(review.rating)}<span>{'★'.repeat(5 - review.rating)}</span></span></p>
      <h3 id={`review-title-${review.id}`}><Link to={`/reviews/${review.id}`}>{review.title}</Link></h3>
      <p id={bodyId} className={'review-row-body' + (long && !expanded ? ' is-collapsed' : '')}>{review.body}</p>
      {long && <button className="review-expand" type="button" aria-expanded={expanded} aria-controls={bodyId} onClick={() => setExpanded(value => !value)}>{expanded ? '閉じる' : 'もっと見る'} <span aria-hidden="true">{expanded ? '⌃' : '⌄'}</span></button>}
      <HelpfulVoteButton review={review} {...auth} />
    </div>
  </article>
}
