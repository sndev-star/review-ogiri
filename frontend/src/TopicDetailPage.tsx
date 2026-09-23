import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { getTopic } from './topicsApi'
import type { TopicDetail } from './topicsApi'
import { Rating } from './TopicUI'

/** お題の詳細を表示する。レビュー機能の追加までは空状態を示す。 */
export function TopicDetailPage() {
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
          <h1>お題が見つかりません</h1>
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
              <h1>{topic.name}<span className="title-dot">。</span></h1>
              {topic.tags.length > 0 && <div className="tag-list" aria-label="タグ">{topic.tags.map(tag => <span key={tag}>#{tag}</span>)}</div>}
              <div className="detail-rating"><Rating value={topic.averageRating} count={topic.reviewCount} /></div>
              <button className="primary-button" type="button" disabled>「{topic.name}」をレビューする <span aria-hidden="true">↗</span></button>
              <p className="coming-soon">レビュー投稿機能は準備中です。</p>
            </div>
          </section>
          <section className="reviews-section" aria-labelledby="reviews-heading">
            <div className="section-heading">
              <div><p className="eyebrow">THE REVIEWS</p><h2 id="reviews-heading">このお題のレビュー</h2></div>
              <span>{topic.reviewCount} 件</span>
            </div>
            <div className="reviews-empty">
              <span className="empty-symbol" aria-hidden="true">“</span>
              <h3>まだレビューはありません。</h3>
              <p>このお題へのレビューが投稿されると、ここに表示されます。</p>
            </div>
          </section>
          <Link className="back-link" to="/topics">← お題一覧へ戻る</Link>
        </>
      )}
    </main>
  )
}
