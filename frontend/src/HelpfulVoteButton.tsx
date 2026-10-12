import { useEffect, useRef, useState } from 'react'
import { Link, useLocation } from 'react-router-dom'
import type { CurrentUser } from './authApi'
import { ReviewApiError, setHelpfulVote, type HelpfulReview } from './reviewsApi'
import thumbsUpIcon from './assets/thumbs-up-icon.png'

export type VoteAuth = { currentUser: CurrentUser | null; authLoading: boolean; authError: boolean }

/** 本文の下から投票・取消する。画面は成功応答で更新し、失敗時は同じ希望状態を再送できる。 */
export function HelpfulVoteButton({ review, currentUser, authLoading, authError }: {
  review: HelpfulReview & { id: number }
} & VoteAuth) {
  const location = useLocation()
  const [vote, setVote] = useState({ helpfulCount: review.helpfulCount, hasVoted: review.hasVoted })
  const [pending, setPending] = useState(false)
  const [error, setError] = useState<number | 'network' | null>(null)
  const [notice, setNotice] = useState('')
  const busy = useRef(false)
  const active = useRef(true)
  useEffect(() => {
    active.current = true
    return () => { active.current = false }
  }, [])
  const label = `参考になった（${vote.helpfulCount}票）`
  // アイコンは装飾扱いにし、票数の単位は読み上げ用ラベルで伝える。
  const contents = <><span>参考になった</span><img className="helpful-icon" src={thumbsUpIcon} alt="" aria-hidden="true" /><span className="helpful-number">{vote.helpfulCount}</span></>
  const returnTo = location.pathname + location.search

  async function handleVote() {
    if (busy.current) return
    busy.current = true
    setPending(true)
    setError(null)
    setNotice('')
    const desired = !vote.hasVoted
    try {
      const saved = await setHelpfulVote(review.id, desired)
      // ページ・認証ユーザーが変わってアンマウントされた後は、以前の応答を反映しない。
      if (active.current) {
        setVote(saved)
        setNotice(saved.hasVoted ? '投票しました。' : '投票を取り消しました。')
      }
    } catch (cause) {
      if (active.current) setError(cause instanceof ReviewApiError ? cause.status : 'network')
    } finally {
      busy.current = false
      if (active.current) setPending(false)
    }
  }

  return <div className="helpful-vote">
    {authLoading || authError ? <>
      <span className="helpful-count" aria-label={label}>{contents}</span>
      <p className="field-help">{authLoading ? 'ログイン状態を確認中…' : 'ログイン状態を確認できません。再読み込みしてください。'}</p>
    </> : !currentUser ? <Link className="helpful-button" to="/login" state={{ returnTo }}
      aria-label={`${label}。投票するにはログインしてください`}>{contents}</Link>
      : !review.canVote ? <span className="helpful-count" aria-label={label}>{contents}</span>
        : <button type="button" className={'helpful-button' + (vote.hasVoted ? ' is-voted' : '')}
          aria-label={label} aria-pressed={vote.hasVoted} aria-busy={pending}
          disabled={pending || error === 401 || error === 403 || error === 404} onClick={handleVote}>
          {contents}{pending && <span aria-hidden="true">…</span>}
        </button>}
    <span className="visually-hidden" role="status">{notice}</span>
    {error !== null && <p className="helpful-error" role="alert">
      {error === 401 ? <>ログインが必要です。<Link to="/login" state={{ returnTo, reauthenticate: true }}>ログインする</Link></>
        : error === 403 ? <>このレビューには投票できません。<button type="button" onClick={() => window.location.reload()}>再読み込み</button></>
          : error === 404 ? <>レビューが削除されたか、お題が非公開になっています。<button type="button" onClick={() => window.location.reload()}>再読み込み</button></>
            : '投票状態を更新できませんでした。もう一度ボタンを押してお試しください。'}
    </p>}
  </div>
}
