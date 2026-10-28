import { useEffect, useState } from 'react'
import { Link, Navigate, useLocation } from 'react-router-dom'
import type { CurrentUser } from './authApi'

type Profile = { displayName: string; biography: string | null; reviewCount: number }

/** 本人専用の入口。投稿レビューと設定画面への入口を表示する。 */
export function MyPage({ currentUser, authLoading, authError }: {
  currentUser: CurrentUser | null; authLoading: boolean; authError: boolean
}) {
  if (authLoading) return <main className="page-shell review-shell"><p role="status">ログイン状態を確認しています…</p></main>
  if (authError) return <main className="page-shell review-shell"><p role="alert">ログイン状態を確認できませんでした。再読み込みしてお試しください。</p></main>
  if (!currentUser) return <Navigate to="/login" replace state={{ returnTo: '/mypage' }} />
  return <MyPageContent key={currentUser.id} userId={currentUser.id} />
}

function PendingLink({ children }: { children: React.ReactNode }) {
  // hrefを付けず、クリックやキーボード操作でも未実装ページへ移動させない。
  return <a className="mypage-link" role="link" aria-disabled="true">{children}</a>
}

function MyPageContent({ userId }: { userId: string }) {
  const location = useLocation()
  const [profile, setProfile] = useState<Profile>()
  const [error, setError] = useState(false)
  const [unauthorized, setUnauthorized] = useState(false)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    const controller = new AbortController()
    async function load() {
      try {
        const response = await fetch('/api/mypage', { credentials: 'same-origin', cache: 'no-store', signal: controller.signal })
        if (controller.signal.aborted) return
        if (response.status === 401) { setUnauthorized(true); return }
        if (!response.ok) throw new Error('My page request failed')
        const data = await response.json() as Profile
        if (!controller.signal.aborted) setProfile(data)
      } catch {
        if (!controller.signal.aborted) setError(true)
      }
    }
    void load()
    return () => controller.abort()
  }, [attempt])
  if (unauthorized) return <Navigate to="/login" replace state={{ returnTo: '/mypage', reauthenticate: true }} />
  return <main className="page-shell review-shell mypage-shell">
    <h1 className="page-title">マイページ</h1>
    {(location.state as { profileUpdated?: boolean } | null)?.profileUpdated && <p className="form-success" role="status">プロフィールを更新しました。</p>}
    {error ? <p className="status-message" role="alert">マイページを読み込めませんでした。<button onClick={() => { setError(false); setAttempt(value => value + 1) }}>再読み込み</button></p>
      : !profile ? <p className="status-message" role="status">マイページを読み込んでいます…</p>
        : <>
          <section className="mypage-section" aria-labelledby="profile-heading">
            <h2 id="profile-heading">プロフィール</h2>
            <dl className="mypage-profile">
              <dt>ユーザー名：</dt>
              <dd>{profile.displayName}</dd>
              <dt>自己紹介：</dt>
              <dd className="mypage-biography">{profile.biography?.trim() ? profile.biography : '入力されていません'}</dd>
            </dl>
            <Link className="mypage-link" to="/mypage/profile/edit">プロフィール編集</Link>
          </section>
          <section className="mypage-section" aria-labelledby="my-reviews-heading">
            <h2 id="my-reviews-heading">投稿したレビュー <span className="mypage-count">{profile.reviewCount}件</span></h2>
            <p className="mypage-description">これまでに投稿したレビューを確認できます。</p>
            <Link className="mypage-link" to={`/users/${encodeURIComponent(userId)}`}>投稿したレビューを見る</Link>
          </section>
          <section className="mypage-section" aria-labelledby="account-heading">
            <h2 id="account-heading">アカウント</h2>
            <p className="mypage-description">メールアドレス・パスワードなどを管理します。</p>
            <PendingLink>アカウント設定</PendingLink>
          </section>
        </>}
  </main>
}
