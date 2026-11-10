import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import type { CurrentUser } from './authApi'
import { getMyReview, type MyReview } from './reviewsApi'

type Props = {
  topicId: number
  reviewId?: number
  currentUser: CurrentUser | null
  authLoading: boolean
  authError: boolean
}

/** Cookieの本人の投稿有無で表示を切り替え、ログアウトやお題変更時に以前の判定を残さない。 */
export function ReviewAction({ topicId, reviewId, currentUser, authLoading, authError }: Props) {
  if (authLoading || authError) return <button className="primary-button" disabled>{authLoading ? 'ログイン状態を確認中…' : 'ログイン状態を確認できませんでした'}</button>
  const postPath = `/topics/${topicId}/reviews/new`
  if (!currentUser) return <Link className="primary-button" to="/login" state={{ returnTo: postPath }}>レビューを投稿する</Link>
  return <MemberReviewAction key={`${topicId}:${currentUser.id}:${reviewId ?? ''}`} topicId={topicId} postPath={postPath} reviewId={reviewId} />
}

function MemberReviewAction({ topicId, postPath, reviewId }: { topicId: number; postPath: string; reviewId?: number }) {
  const [mine, setMine] = useState<MyReview | null>()
  const [error, setError] = useState(false)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    const controller = new AbortController()
    getMyReview(topicId, controller.signal).then(review => {
      if (!controller.signal.aborted) setMine(review)
    }).catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [topicId, attempt])
  if (error) return <div role="alert"><p className="field-help">投稿状況を確認できませんでした。</p><button type="button" onClick={() => { setError(false); setAttempt(value => value + 1) }}>再確認</button></div>
  if (mine === undefined) return <button className="primary-button" disabled>投稿状況を確認中…</button>
  // レビュー詳細の編集は表示中の本人の投稿だけに限定し、他人のレビューと操作対象を混同させない。
  if (reviewId !== undefined && mine !== null && mine.id !== reviewId) return null
  if (mine?.isHidden) return <p className="field-help">このお題への投稿は非公開になっています。</p>
  return <Link className="primary-button" to={mine === null ? postPath : `/reviews/${mine.id}/edit`}>{mine === null ? 'レビューを投稿する' : 'レビューを編集する'}</Link>
}
