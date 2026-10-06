import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { getTopic } from './topicsApi'
import type { TopicDetail } from './topicsApi'
import type { CurrentUser } from './authApi'

/** お題の詳細を表示する。投稿画面への入口を用意し、一覧は未実装と明示する。 */
export function TopicDetailPage({ currentUser, authLoading, authError }: { currentUser: CurrentUser | null; authLoading: boolean; authError: boolean }) {
  const { id } = useParams()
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
              <p className="eyebrow"><span className="eyebrow-line" /> TOPIC</p>
              <h1>{topic.name}</h1>
              {topic.tags.length > 0 && <div className="tag-list" aria-label="タグ">{topic.tags.map(tag => <span key={tag}>#{tag}</span>)}</div>}
              <p className="field-help">平均評価・レビュー件数は集計機能の実装後に表示します。</p>
              {authLoading || authError ? <button className="primary-button" disabled>{authLoading ? 'ログイン状態を確認中…' : 'ログイン状態を確認できませんでした'}</button>
                : <Link className="primary-button" to={currentUser ? `/topics/${topic.id}/reviews/new` : '/login'}
                  state={currentUser ? undefined : { returnTo: `/topics/${topic.id}/reviews/new` }}>「{topic.name}」をレビューする <span aria-hidden="true">↗</span></Link>}
            </div>
          </section>
          <section className="reviews-section" aria-labelledby="reviews-heading">
            <div className="section-heading">
              <div><p className="eyebrow">THE REVIEWS</p><h2 id="reviews-heading">このお題のレビュー</h2></div>

            </div>
            <div className="reviews-empty">
              <span className="empty-symbol" aria-hidden="true">“</span>
              <h3>レビュー一覧は準備中です。</h3>
              <p>投稿したレビューは、投稿完了後の詳細画面で確認できます。</p>
            </div>
          </section>
          <Link className="back-link" to="/topics">← お題一覧へ戻る</Link>
        </>
      )}
    </main>
  )
}
