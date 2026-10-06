import { useEffect, useState } from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import { getReview, type ReviewDetail } from './reviewsApi'
import { ReviewTopic } from './ReviewPostPage'

/** 保存済みレビューをURLから再取得する。再読み込みでも投稿内容を確認できる。 */
export function ReviewDetailPage() {
  const { id = '' } = useParams()
  return <ReviewDetailContent key={id} id={id} />
}

function ReviewDetailContent({ id }: { id: string }) {
  const location = useLocation()
  const [review, setReview] = useState<ReviewDetail | null>()
  const [error, setError] = useState(false)
  useEffect(() => {
    const controller = new AbortController()
    getReview(id, controller.signal).then(setReview).catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [id])
  const created = (location.state as { created?: boolean } | null)?.created
  return <main className="page-shell review-shell">
    <p className="eyebrow"><span className="eyebrow-line" /> REVIEW</p>
    <h1 className="page-title">ユーザーレビュー</h1>
    {created && <p className="form-success" role="status">レビューを投稿しました。</p>}
    {error ? <p className="status-message" role="alert">レビューを読み込めませんでした。<button onClick={() => window.location.reload()}>再読み込み</button></p>
      : review === undefined ? <p className="status-message" role="status">レビューを読み込んでいます…</p>
        : review === null ? <div className="not-found"><p>レビューが見つかりません。</p><Link to="/topics">お題一覧へ戻る →</Link></div>
          : <><ReviewTopic topic={{ id: review.topicId, name: review.topicName, imageUrl: review.imageUrl }} />
            {review.tags.length > 0 && <div className="tag-list" aria-label="タグ">{review.tags.map(tag => <span key={tag}>#{tag}</span>)}</div>}
            <article className="review-article" aria-labelledby="review-heading">
              <p className="review-score" aria-label={`評価 ${review.rating}点 / 5点`}><span aria-hidden="true">{'★'.repeat(review.rating)}{'☆'.repeat(5 - review.rating)}</span> {review.rating.toFixed(1)}</p>
              <h2 id="review-heading">{review.title}</h2>
              <p className="review-meta">{review.authorName} <span>投稿日：<time dateTime={review.createdAt}>{new Date(review.createdAt).toLocaleDateString('ja-JP')}</time></span></p>
              <div className="review-body">{review.body}</div>
            </article>
            <Link className="back-link" to={`/topics/${review.topicId}`}>← 「{review.topicName}」のお題へ戻る</Link>
          </>}
  </main>
}
