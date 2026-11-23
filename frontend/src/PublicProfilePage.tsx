import { useEffect, useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import type { CurrentUser } from './authApi'
import { Pagination } from './TopicUI'
import { getPublicProfile, type PublicProfile, type ProfileReview } from './publicProfilesApi'

type Props = { currentUser: CurrentUser | null; authLoading: boolean; authError: boolean }

/** 未ログインでも閲覧できる公開画面。本人だけ既存のプロフィール編集画面へ案内する。 */
export function PublicProfilePage(props: Props) {
  const { userId = '' } = useParams()
  const [params] = useSearchParams()
  const value = Number(params.get('page') ?? 1)
  const page = Number.isSafeInteger(value) && value >= 1 && (value - 1) * 10 <= 2147483647 ? value : 1
  // URL変更時に前のユーザーの情報・エラーを残さず、ブラウザーで戻った際も再取得する。
  return <PublicProfileContent key={`${userId}:${page}`} userId={userId} page={page} {...props} />
}

function PublicProfileContent({ userId, page, currentUser, authLoading, authError }: Props & { userId: string; page: number }) {
  const [profile, setProfile] = useState<PublicProfile | null>()
  const [error, setError] = useState(false)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    const controller = new AbortController()
    getPublicProfile(userId, page, controller.signal).then(value => {
      if (!controller.signal.aborted) setProfile(value)
    }).catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [userId, page, attempt])

  const basePath = `/users/${encodeURIComponent(userId)}`
  return <main className="page-shell review-shell public-profile-shell">
    <h1 className="page-title">ユーザープロフィール</h1>
    {error ? <p className="status-message" role="alert">プロフィールを読み込めませんでした。<button type="button" onClick={() => { setError(false); setAttempt(value => value + 1) }}>再読み込み</button></p>
      : profile === undefined ? <p className="status-message" role="status">プロフィールを読み込んでいます…</p>
        : profile === null ? <div className="not-found"><p>ユーザーが見つかりません。</p><Link to="/topics">お題一覧へ戻る →</Link></div>
          : profile.isDeleted ? <p className="status-message">このユーザーは退会済みです。</p>
            : <>
              <section className="public-profile-info" aria-labelledby="public-profile-name">
                <div>
                  <h2 id="public-profile-name">{profile.displayName}</h2>
                  {profile.biography?.trim() && <p className="mypage-biography">{profile.biography}</p>}
                </div>
                {!authLoading && !authError && currentUser?.id === userId && <Link className="mypage-link" to="/mypage/profile/edit">プロフィールを編集</Link>}
              </section>
              <section className="profile-reviews" aria-labelledby="profile-reviews-heading">
                <div className="section-heading">
                  <h2 id="profile-reviews-heading">{profile.displayName}さんのレビュー</h2>
                  <span>全{profile.reviews.totalCount}件<span className="profile-review-order">新着順</span></span>
                </div>
                {profile.reviews.items.length > 0 ? <div className="profile-review-list">{profile.reviews.items.map(review => <ProfileReviewCard key={review.id} review={review} />)}</div>
                  : <div className="reviews-empty">
                    <p>{profile.reviews.totalCount === 0 ? 'まだレビューを投稿していません。' : 'このページにはレビューがありません。'}</p>
                    {profile.reviews.totalCount > 0 && <Link to={basePath}>最初のページへ戻る</Link>}
                  </div>}
                {profile.reviews.items.length > 0 && <Pagination current={page} total={Math.ceil(profile.reviews.totalCount / profile.reviews.pageSize)} basePath={basePath} label="投稿レビュー一覧のページ" />}
              </section>
            </>}
  </main>
}

export function ProfileReviewCard({ review, body, footer }: { review: ProfileReview; body?: React.ReactNode; footer?: React.ReactNode }) {
  return <article className="profile-review-card" aria-labelledby={`profile-review-${review.id}`}>
    <Link className="profile-review-image" to={`/topics/${review.topicId}`}><img src={review.imageUrl} alt={`${review.topicName}のお題画像`} loading="lazy" /></Link>
    <div className="profile-review-content">
      <p className="profile-review-topic">お題：<Link to={`/topics/${review.topicId}`}>{review.topicName}</Link></p>
      <h3 id={`profile-review-${review.id}`}><Link to={`/reviews/${review.id}`}>{review.title}</Link></h3>
      <p className="review-score" aria-label={`評価 ${review.rating}点 / 5点`}><span aria-hidden="true">{'★'.repeat(review.rating)}{'☆'.repeat(5 - review.rating)}</span> {review.rating.toFixed(1)}</p>
      {body ?? <p className="review-row-body is-collapsed">{review.body}</p>}
    </div>
    <div className="profile-review-meta">
      <time dateTime={review.createdAt}>{new Date(review.createdAt).toLocaleDateString('ja-JP')}</time>
      {!footer && <span className="profile-helpful-count">参考になった <strong>{review.helpfulCount}</strong></span>}
    </div>
    {footer}
  </article>
}
