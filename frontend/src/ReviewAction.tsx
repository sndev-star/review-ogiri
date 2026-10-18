import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import type { CurrentUser } from './authApi'
import { getMyReviewId } from './reviewsApi'

type Props = {
  topicId: number
  currentUser: CurrentUser | null
  authLoading: boolean
  authError: boolean
  reviewId?: number
}

/** Cookieの本人の投稿有無で表示を切り替え、ログアウトやお題変更時に以前の判定を残さない。 */
export function ReviewAction({ topicId, currentUser, authLoading, authError, reviewId }: Props) {
  // 個別レビューでは、本人と確認できるまで投稿・編集ボタンを表示しない。
  if (reviewId !== undefined && (authLoading || authError || !currentUser)) return null
  if (authLoading || authError) return <button className="primary-button" disabled>{authLoading ? 'ログイン状態を確認中…' : 'ログイン状態を確認できませんでした'}</button>
  const postPath = `/topics/${topicId}/reviews/new`
  if (!currentUser) return <Link className="primary-button" to="/login" state={{ returnTo: postPath }}>レビューを投稿する</Link>
  return <MemberReviewAction key={`${topicId}:${currentUser.id}:${reviewId ?? ''}`} topicId={topicId} postPath={postPath} reviewId={reviewId} />
}

function MemberReviewAction({ topicId, postPath, reviewId }: { topicId: number; postPath: string; reviewId?: number }) {
  const [mine, setMine] = useState<number | null>()
  const [error, setError] = useState(false)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    const controller = new AbortController()
    getMyReviewId(topicId, controller.signal).then(id => {
      if (!controller.signal.aborted) setMine(id)
    }).catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [topicId, attempt])
  if (error) return <div role="alert"><p className="field-help">投稿状況を確認できませんでした。</p><button type="button" onClick={() => { setError(false); setAttempt(value => value + 1) }}>再確認</button></div>
  if (reviewId !== undefined && mine !== reviewId) return null
  if (mine === undefined) return <button className="primary-button" disabled>投稿状況を確認中…</button>
  return <Link className="primary-button" to={mine === null ? postPath : `/reviews/${mine}/edit`}>{mine === null ? 'レビューを投稿する' : 'レビューを編集する'}</Link>
}
