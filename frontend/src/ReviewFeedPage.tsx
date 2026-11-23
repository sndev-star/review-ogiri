import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { Link, useLocation, useSearchParams } from 'react-router-dom'
import { ProfileReviewCard } from './PublicProfilePage'
import { HelpfulVoteButton, type VoteAuth } from './HelpfulVoteButton'
import type { ReviewPage, ReviewSummary } from './reviewsApi'
import { Pagination } from './TopicUI'

const sorts = { newest: '新しい順', oldest: '古い順', popular: '参考になったが多い順', least: '参考になったが少ない順' }
type FeedReview = ReviewSummary & { topicId: number; topicName: string }
type FeedPage = Omit<ReviewPage, 'items'> & { items: FeedReview[] }

export function ReviewFeedPage(auth: VoteAuth) {
  const [params] = useSearchParams()
  const value = Number(params.get('page') ?? 1)
  const page = Number.isSafeInteger(value) && value >= 1 && (value - 1) * 20 <= 2147483647 ? value : 1
  const requested = params.get('sort') ?? ''
  const sort = Object.hasOwn(sorts, requested) ? requested : 'newest'
  return <Feed key={JSON.stringify([page, sort, auth.currentUser?.id, auth.authLoading, auth.authError])} page={page} sort={sort} {...auth} />
}

function Feed({ page, sort, ...auth }: VoteAuth & { page: number; sort: string }) {
  const location = useLocation()
  const [, setParams] = useSearchParams()
  const [result, setResult] = useState<FeedPage>()
  const [error, setError] = useState(false)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    const controller = new AbortController()
    async function load() {
      const response = await fetch(`/api/reviews?page=${page}&sort=${sort}`, { signal: controller.signal, cache: 'no-store' })
      if (!response.ok) throw new Error(String(response.status))
      const data: FeedPage = await response.json()
      if (!controller.signal.aborted) setResult(data)
    }
    load().catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [page, sort, attempt])

  return <main className="page-shell review-shell public-profile-shell review-feed">
    <h1 className="page-title">レビュー一覧</h1>
    <div className="section-heading">
      <span>{result && `全${result.totalCount}件`}</span>
      <select className="sort-select" aria-label="レビューの並び順" value={sort}
        onChange={event => setParams(event.target.value === 'newest' ? {} : { sort: event.target.value })}>
        {Object.entries(sorts).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
      </select>
    </div>
    {error ? <p className="status-message" role="alert">レビューを読み込めませんでした。<button onClick={() => { setError(false); setAttempt(value => value + 1) }}>再読み込み</button></p>
      : !result ? <p className="status-message" role="status">レビューを読み込んでいます…</p>
        : result.items.length === 0 ? <div className="reviews-empty">{result.totalCount ? <>このページにはレビューがありません。<Link to={{ pathname: location.pathname, search: '?sort=' + sort }}>最初のページへ戻る</Link></> : <>まだレビューがありません。<Link to="/topics">お題一覧を見る</Link></>}</div>
          : <>
            <div className="profile-review-list">{result.items.map(review =>
              <ProfileReviewCard key={review.id} review={{ ...review, imageUrl: `/api/topics/${review.topicId}/image` }}
                body={<FeedBody review={review} />}
                footer={<footer className="feed-card-footer">
                  <p className="feed-author">{review.authorId ? <Link to={`/users/${encodeURIComponent(review.authorId)}`}>{review.authorName}</Link> : review.authorName}</p>
                  <HelpfulVoteButton review={review} {...auth} />
                </footer>} />)}</div>
            <Pagination current={page} total={Math.ceil(result.totalCount / result.pageSize)} basePath={location.pathname} label="レビュー一覧のページ" query={sort === 'newest' ? undefined : { sort }} />
          </>}
  </main>
}

/** 改行と画面幅による折り返しを含め、実際に3行を超える場合だけ展開できる。 */
function FeedBody({ review }: { review: FeedReview }) {
  const ref = useRef<HTMLParagraphElement>(null)
  const [expanded, setExpanded] = useState(false)
  const [overflow, setOverflow] = useState(false)
  useLayoutEffect(() => {
    const element = ref.current
    if (!element || expanded) return
    const measure = () => setOverflow(element.scrollHeight > element.clientHeight + 1)
    measure()
    const observer = new ResizeObserver(measure)
    observer.observe(element)
    return () => observer.disconnect()
  }, [expanded])
  return <><p ref={ref} id={'feed-body-' + review.id} className={'review-row-body' + (expanded ? '' : ' is-collapsed')}>{review.body}</p>
    {overflow && <button className="review-expand" aria-controls={'feed-body-' + review.id} aria-expanded={expanded} onClick={() => setExpanded(value => !value)}>{expanded ? '閉じる' : '続きを読む'}</button>}</>
}
