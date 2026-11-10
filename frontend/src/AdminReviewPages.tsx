import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { getHiddenReview, getHiddenReviews, hideReview, restoreReview, type HiddenReviewDetail, type HiddenReviewPage } from './adminReviewsApi'
import type { ReviewDetail } from './reviewsApi'
import { Pagination } from './TopicUI'

export function AdminReviewListPage() {
  const [params] = useSearchParams()
  const requested = Number(params.get('page') ?? 1)
  const page = Number.isSafeInteger(requested) && requested > 0 ? requested : 1
  return <HiddenReviewList key={page} page={page} />
}

function HiddenReviewList({ page }: { page: number }) {
  const [data, setData] = useState<HiddenReviewPage | null>()
  const [error, setError] = useState('')
  useEffect(() => {
    const controller = new AbortController()
    getHiddenReviews(page, controller.signal).then(result => {
      if (!controller.signal.aborted) setData(result)
    }).catch(() => {
      if (!controller.signal.aborted) setError('非公開レビューを読み込めませんでした。再読み込みしてください。')
    })
    return () => controller.abort()
  }, [page])
  return <main className="page-shell admin-shell">
    <h1 className="page-title">非公開レビュー</h1>
    {error ? <p className="status-message" role="alert">{error}</p>
      : data === undefined ? <p className="status-message" role="status">読み込んでいます…</p>
        : !data?.items.length ? <p className="status-message">このページに非公開レビューはありません。</p>
          : <ul className="admin-review-list">{data.items.map(review => <li className="review-article" key={review.id}>
            <h2><Link to={`/admin/reviews/${review.id}`}>{review.title}</Link></h2>
            <p>{review.topicName} · <time dateTime={review.hiddenAt}>{new Date(review.hiddenAt).toLocaleString('ja-JP')}</time></p>
            <p className="review-body">{review.reason}</p>
          </li>)}</ul>}
    {data && <Pagination current={data.page} total={data.totalPages} basePath="/admin/reviews" label="非公開レビュー一覧のページ" />}
    <Link className="back-link" to="/admin/topics">← お題管理へ</Link>
  </main>
}

export function AdminReviewDetailPage() {
  const { id = '' } = useParams()
  return <HiddenReviewContent key={id} id={id} />
}

function HiddenReviewContent({ id }: { id: string }) {
  const navigate = useNavigate()
  const [review, setReview] = useState<HiddenReviewDetail | null>()
  const [loadError, setLoadError] = useState(false)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  useEffect(() => {
    const controller = new AbortController()
    getHiddenReview(id, controller.signal).then(result => {
      if (!controller.signal.aborted) setReview(result)
    }).catch(() => { if (!controller.signal.aborted) setLoadError(true) })
    return () => controller.abort()
  }, [id])

  async function handleRestore() {
    if (busy || !review?.canRestore || !window.confirm('このレビューを公開に戻しますか？')) return
    setBusy(true)
    setError('')
    try {
      await restoreReview(review.id, review.hiddenAt)
      navigate(`/reviews/${review.id}`, { replace: true, state: { restored: true } })
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : '再公開できませんでした。')
    } finally { setBusy(false) }
  }

  return <main className="page-shell admin-shell">
    <h1 className="page-title">非公開レビューの確認</h1>
    {loadError ? <p className="status-message" role="alert">レビューを読み込めませんでした。再読み込みしてください。</p>
      : review === undefined ? <p className="status-message" role="status">読み込んでいます…</p>
        : review === null ? <p className="status-message">非公開レビューが見つかりません。</p>
          : <article className="review-article">
            <p>{review.topicName} · 評価 {review.rating} / 5</p>
            <h2>{review.title}</h2>
            <div className="review-body">{review.body}</div>
            <h3>非公開にした理由</h3>
            <p className="review-body">{review.reason}</p>
            <p>非公開日時 <time dateTime={review.hiddenAt}>{new Date(review.hiddenAt).toLocaleString('ja-JP')}</time></p>
            {error && <p className="form-error" role="alert">{error}</p>}
            {review.canRestore
              ? <button className="primary-button" type="button" disabled={busy} onClick={handleRestore}>{busy ? '再公開中…' : '公開に戻す'}</button>
              : <p className="field-help">お題が非公開または削除済みのため、レビューを再公開できません。</p>}
          </article>}
    <Link className="back-link" to="/admin/reviews">← 非公開レビュー一覧へ</Link>
  </main>
}

/** 公開詳細から管理者が理由を確認して非公開にする。 */
export function ReviewHideControl({ review }: { review: ReviewDetail }) {
  const navigate = useNavigate()
  const [open, setOpen] = useState(false)
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function handleHide(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || !reason.trim()) return
    setBusy(true)
    setError('')
    try {
      await hideReview(review.id, reason.trim(), review.updatedAt)
      navigate(`/admin/reviews/${review.id}`, { replace: true })
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'レビューを非公開にできませんでした。')
    } finally { setBusy(false) }
  }

  return <section className="review-article" aria-label="管理者操作">
    {open ? <form className="topic-form" onSubmit={handleHide}>
      <p>非公開にすると一般ユーザーから見えなくなります。本文と票は保持されます。</p>
      <label htmlFor="review-hide-reason">非公開にする理由（管理者のみ表示）</label>
      <textarea id="review-hide-reason" required maxLength={500} rows={3} value={reason}
        disabled={busy} onChange={event => setReason(event.target.value)} />
      {error && <p className="form-error" role="alert">{error}</p>}
      <div className="admin-topic-actions">
        <button type="button" disabled={busy} onClick={() => { setOpen(false); setError('') }}>キャンセル</button>
        <button className="primary-button" type="submit" disabled={busy || !reason.trim()}>{busy ? '処理中…' : '非公開にする'}</button>
      </div>
    </form> : <button type="button" className="primary-button" onClick={() => setOpen(true)}>レビューを非公開にする</button>}
  </section>
}
