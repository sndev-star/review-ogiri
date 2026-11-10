import { useEffect, useState } from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import { getReview, type ReviewDetail } from './reviewsApi'
import { Rating } from './TopicUI'
import { getTopic, type TopicDetail } from './topicsApi'
import type { CurrentUser } from './authApi'
import { ReviewAction } from './ReviewAction'
import { HelpfulVoteButton } from './HelpfulVoteButton'
import { ReviewHideControl } from './AdminReviewPages'

type AuthState = { currentUser: CurrentUser | null; authLoading: boolean; authError: boolean }

/** 保存済みレビューをURLから再取得する。再読み込みでも投稿内容を確認できる。 */
export function ReviewDetailPage(props: AuthState) {
  const { id = '' } = useParams()
  // 認証状態が変わったら取得し直し、別ユーザーの投票済み状態を表示しない。
  return <ReviewDetailContent key={`${id}:${props.currentUser?.id ?? ''}:${props.authLoading}:${props.authError}`} id={id} {...props} />
}

function ReviewDetailContent({ id, ...auth }: { id: string } & AuthState) {
  const location = useLocation()
  const [review, setReview] = useState<ReviewDetail | null>()
  const [error, setError] = useState(false)
  useEffect(() => {
    const controller = new AbortController()
    getReview(id, controller.signal).then(value => { if (!controller.signal.aborted) setReview(value) }).catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [id])
  const created = (location.state as { created?: boolean } | null)?.created
  const updated = (location.state as { updated?: boolean } | null)?.updated
  const restored = (location.state as { restored?: boolean } | null)?.restored
  return <main className="page-shell review-shell review-detail-shell">
    {/* 見た目はお題カードから始め、読み上げではページの役割を伝える。 */}
    <h1 className="page-title visually-hidden">ユーザーレビュー</h1>
    {created && <p className="form-success" role="status">レビューを投稿しました。</p>}
    {updated && <p className="form-success" role="status">レビューを更新しました。</p>}
    {restored && <p className="form-success" role="status">レビューを公開に戻しました。</p>}
    {error ? <p className="status-message" role="alert">レビューを読み込めませんでした。<button onClick={() => window.location.reload()}>再読み込み</button></p>
      : review === undefined ? <p className="status-message" role="status">レビューを読み込んでいます…</p>
        : review === null ? <div className="not-found"><p>レビューが見つかりません。</p><Link to="/topics">お題一覧へ戻る →</Link></div>
          : <><ReviewTopicSummary review={review} {...auth} />
            <article className="review-article" aria-labelledby="review-heading">
              <p className="review-score" aria-label={`評価 ${review.rating}点 / 5点`}><span aria-hidden="true">{'★'.repeat(review.rating)}{'☆'.repeat(5 - review.rating)}</span> {review.rating.toFixed(1)}</p>
              <h2 id="review-heading">{review.title}</h2>
              <p className="review-meta">{review.authorId ? <Link to={`/users/${encodeURIComponent(review.authorId)}`}>{review.authorName}</Link> : review.authorName} <span>投稿日：<time dateTime={review.createdAt}>{new Date(review.createdAt).toLocaleDateString('ja-JP')}</time></span></p>
              <div className="review-body">{review.body}</div>
              <HelpfulVoteButton review={review} {...auth} />
            </article>
            {!auth.authLoading && !auth.authError && auth.currentUser?.isAdmin && <ReviewHideControl review={review} />}
            <Link className="back-link" to={`/topics/${review.topicId}`}>← 「{review.topicName}」のお題へ戻る</Link>
          </>}
  </main>
}

/** お題の集計は個別レビューの評価と区別し、取得失敗時もレビュー本文は読めるようにする。 */
function ReviewTopicSummary({ review, currentUser, authLoading, authError }: { review: ReviewDetail } & AuthState) {
  const [topic, setTopic] = useState<TopicDetail | null>()
  const [error, setError] = useState(false)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    const controller = new AbortController()
    getTopic(String(review.topicId), controller.signal).then(value => {
      if (!controller.signal.aborted) setTopic(value)
    }).catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [review.topicId, attempt])
  const name = topic?.name ?? review.topicName
  const tags = topic?.tags ?? review.tags
  return <section className="review-topic-summary" aria-label="お題情報">
    <Link className="review-topic-summary-image" to={`/topics/${review.topicId}`}><img src={topic?.imageUrl ?? review.imageUrl} alt={name + 'のお題画像'} /></Link>
    <div className="review-topic-summary-info">
      <h2><Link to={`/topics/${review.topicId}`}>{name}</Link></h2>
      {tags.length > 0 && <div className="tag-list" aria-label="タグ">{tags.map(tag => <span key={tag}>#{tag}</span>)}</div>}
      <div className="review-topic-summary-actions">
        <div className="review-topic-summary-rating">
          {error ? <p className="field-help" role="alert">お題の評価を読み込めませんでした。<button type="button" onClick={() => { setError(false); setAttempt(value => value + 1) }}>再読み込み</button></p>
            : topic === undefined ? <p className="field-help" role="status">お題の評価を読み込んでいます…</p>
              : topic === null ? <p className="field-help">お題が見つかりません。</p>
                : <Rating value={topic.averageRating} count={topic.reviewCount} />}
        </div>
        {topic !== null && <div className="review-topic-summary-action"><ReviewAction topicId={review.topicId} reviewId={review.id} currentUser={currentUser} authLoading={authLoading} authError={authError} /></div>}
      </div>
    </div>
  </section>
}
