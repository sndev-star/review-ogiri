import { useEffect, useState } from 'react'
import { Link, Navigate, useParams } from 'react-router-dom'
import type { CurrentUser } from './authApi'
import { getMyReviewId, getReview, type ReviewDetail } from './reviewsApi'
import { ReviewForm, ReviewTopic } from './ReviewPostPage'

type Props = { currentUser: CurrentUser | null; authLoading: boolean; authError: boolean; onLeaveGuardChange: (guard: (() => boolean) | null) => void }

/** 認証確認を待ち、本人の投稿だけに編集フォームを表示する。保存APIでも所有者を検証する。 */
export function ReviewEditPage({ currentUser, authLoading, authError, onLeaveGuardChange }: Props) {
  const { id = '' } = useParams()
  if (authLoading) return <main className="page-shell"><p role="status">ログイン状態を確認しています…</p></main>
  if (authError) return <main className="page-shell"><p role="alert">ログイン状態を確認できませんでした。再読み込みしてお試しください。</p></main>
  if (!currentUser) return <Navigate to="/login" replace state={{ returnTo: `/reviews/${id}/edit` }} />
  return <ReviewEditContent key={`${id}:${currentUser.id}`} id={id} onLeaveGuardChange={onLeaveGuardChange} />
}

function ReviewEditContent({ id, onLeaveGuardChange }: { id: string; onLeaveGuardChange: Props['onLeaveGuardChange'] }) {
  const [review, setReview] = useState<ReviewDetail | null>()
  const [error, setError] = useState(false)
  const [forbidden, setForbidden] = useState(false)
  useEffect(() => {
    const controller = new AbortController()
    async function load() {
      const value = await getReview(id, controller.signal)
      if (value && await getMyReviewId(value.topicId, controller.signal) !== value.id) {
        if (!controller.signal.aborted) setForbidden(true)
      } else if (!controller.signal.aborted) setReview(value)
    }
    load().catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [id])
  const topic = review ? { id: review.topicId, name: review.topicName, imageUrl: review.imageUrl } : null
  return <main className="page-shell review-shell">
    <p className="eyebrow">EDIT A REVIEW</p><h1 className="page-title">レビュー編集</h1>
    {error ? <p className="status-message" role="alert">レビューを読み込めませんでした。<button type="button" onClick={() => window.location.reload()}>再読み込み</button></p>
      : forbidden ? <div className="form-notice"><p>このレビューを編集する権限がありません。</p><Link to={`/reviews/${id}`}>レビュー詳細へ戻る</Link></div>
        : review === null ? <div className="not-found"><p>レビューが見つかりません。</p><Link to="/topics">お題一覧へ戻る →</Link></div>
          : review && topic ? <><ReviewTopic topic={topic} /><ReviewForm topic={topic} review={review} onLeaveGuardChange={onLeaveGuardChange} /></>
            : <p className="status-message" role="status">レビューを読み込んでいます…</p>}
  </main>
}
