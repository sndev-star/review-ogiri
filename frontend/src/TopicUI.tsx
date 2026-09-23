import { Link } from 'react-router-dom'
import type { ReactNode } from 'react'
import type { TopicSummary } from './topicsApi'

export function SiteHeader() {
  return (
    <header className="site-header">
      <div className="header-inner">
        <Link className="brand" to="/topics" aria-label="参考になった？ お題一覧へ">
          <span className="brand-mark" aria-hidden="true">？</span>
          <span>参考になった<span className="brand-question">？</span></span>
        </Link>
        <nav aria-label="メインナビゲーション">
          <Link className="nav-link" to="/topics" aria-current="page">お題一覧</Link>
        </nav>
      </div>
    </header>
  )
}

/** 平均評価は数値を正確に示し、星は0.5刻みで視覚的に示す。 */
export function Rating({ value, count }: { value: number | null; count: number }) {
  const filled = value === null ? 0 : Math.round(value * 2) / 2 / 5 * 100
  const label = value === null ? '評価はまだありません' : '平均評価 ' + value.toFixed(1) + ' / 5'

  return (
    <div className="rating" aria-label={label + '、' + count + '件のレビュー'}>
      <span className="stars" aria-hidden="true">
        <span className="stars-empty">☆☆☆☆☆</span>
        <span className="stars-filled" style={{ width: filled + '%' }}>★★★★★</span>
      </span>
      <span className="rating-number">{value === null ? '–' : value.toFixed(1)}</span>
      <span className="rating-divider" aria-hidden="true" />
      <span className="review-count">{count}件のレビュー</span>
    </div>
  )
}

export function TopicCard({ topic }: { topic: TopicSummary }) {
  return (
    <Link className="topic-card" to={'/topics/' + topic.id} aria-label={topic.name + 'のお題を見る'}>
      <div className="topic-card-image">
        <img src={topic.imageUrl} alt="" loading="lazy" />
      </div>
      <div className="topic-card-body">
        <span className="card-label">TOPIC</span>
        <h2>{topic.name}</h2>
        <Rating value={topic.averageRating} count={topic.reviewCount} />
      </div>
    </Link>
  )
}

function PageLink({ page, children, current = false }: {
  page: number
  children: ReactNode
  current?: boolean
}) {
  return (
    <Link className={'page-link' + (current ? ' is-current' : '')} to={'/topics?page=' + page}
      aria-current={current ? 'page' : undefined}>{children}</Link>
  )
}

export function Pagination({ current, total }: { current: number; total: number }) {
  if (total <= 1) return null

  const start = Math.max(1, Math.min(current - 2, total - 4))
  const pages = Array.from({ length: Math.min(5, total) }, (_, index) => start + index)

  return (
    <nav className="pagination" aria-label="お題一覧のページ">
      {current > 1 ? <PageLink page={current - 1}>← 前へ</PageLink> : <span className="page-link is-disabled">← 前へ</span>}
      <span className="page-numbers">
        {pages.map(page => <PageLink key={page} page={page} current={page === current}>{page}</PageLink>)}
      </span>
      <span className="page-position">{current} / {total}</span>
      {current < total ? <PageLink page={current + 1}>次へ →</PageLink> : <span className="page-link is-disabled">次へ →</span>}
    </nav>
  )
}
