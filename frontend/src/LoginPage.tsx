import { useState, type FormEvent } from 'react'
import { Link, Navigate, useLocation, useNavigate } from 'react-router-dom'
import { login, type CurrentUser } from './authApi'

type Props = {
  currentUser: CurrentUser | null
  authLoading: boolean
  authError: boolean
  onLogin: (user: CurrentUser) => void
}

/** ログイン結果をCookieと画面状態へ反映し、失敗時は入力を残して再試行できる。 */
export function LoginPage({ currentUser, authLoading, authError, onLogin }: Props) {
  const navigate = useNavigate()
  const location = useLocation()
  const requested = (location.state as { returnTo?: unknown } | null)?.returnTo
  // 戻り先は既知の画面とレビュー一覧のページ番号に限定し、外部URLを受け入れない。
  const returnTo = typeof requested === 'string' && /^(?:\/(?:reviews)?(?:\?(?:page=[1-9]\d*(?:&sort=(?:newest|oldest|popular|least))?|sort=(?:newest|oldest|popular|least)(?:&page=[1-9]\d*)?))?|\/mypage(?:\/profile\/edit|\/account(?:\/password)?)?|\/topics\/[1-9]\d*(?:\?(?:page=[1-9]\d*(?:&sort=(?:newest|popular))?|sort=(?:newest|popular)(?:&page=[1-9]\d*)?)|\/reviews\/new)?|\/reviews\/[1-9]\d*(?:\/edit)?|\/admin\/(?:topics(?:\/new|\/[1-9]\d*\/edit)?|reviews(?:\/[1-9]\d*)?|unconfirmed-accounts))$/.test(requested) ? requested : '/topics'
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [passwordVisible, setPasswordVisible] = useState(false)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState('')
  const [unconfirmed, setUnconfirmed] = useState(false)

  const reauthenticate = (location.state as { reauthenticate?: boolean } | null)?.reauthenticate === true
  if (currentUser && !reauthenticate) return <Navigate to={returnTo} replace />

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setError('')
    setUnconfirmed(false)
    setSubmitting(true)
    try {
      const user = await login(email, password)
      onLogin(user)
      navigate(returnTo, { replace: true })
    } catch (cause) {
      if (cause instanceof Error && cause.message === 'EMAIL_UNCONFIRMED') {
        setUnconfirmed(true)
        setError('メールアドレスの確認が必要です。確認リンクを開いてからログインしてください。')
        return
      }
      setError(cause instanceof Error && cause.message === 'INVALID_CREDENTIALS'
        ? 'メールアドレスまたはパスワードが正しくありません。'
        : 'ログインできませんでした。時間をおいて再度お試しください。')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <main className="page-shell auth-shell">
      <section className="auth-card" aria-labelledby="login-title">
        <p className="eyebrow">WELCOME BACK</p>
        <h1 id="login-title" className="page-title">ログイン</h1>
        <p className="auth-copy">登録済みのメールアドレスとパスワードを入力してください。</p>
        {authLoading && <p role="status">ログイン状態を確認しています…</p>}
        {authError && <p className="form-notice" role="alert">ログイン状態を確認できませんでした。ログインをお試しください。</p>}
        {error && <p className="form-error" role="alert">{error}</p>}
        {unconfirmed && <Link className="confirmation-link" to="/verify-email" state={{ email: email.trim() }}>確認リンクを再発行する</Link>}
        <form onSubmit={handleSubmit}>
          <label htmlFor="login-email">メールアドレス</label>
          <input id="login-email" type="email" autoComplete="username" required maxLength={254}
            value={email} onChange={event => setEmail(event.target.value)} disabled={submitting || authLoading} />
          <label htmlFor="login-password">パスワード</label>
          <div className="password-input">
            <input id="login-password" type={passwordVisible ? 'text' : 'password'} autoComplete="current-password" required
              value={password} onChange={event => setPassword(event.target.value)} disabled={submitting || authLoading} />
            <button type="button" aria-label={passwordVisible ? 'パスワードを隠す' : 'パスワードを表示'}
              aria-pressed={passwordVisible} disabled={submitting || authLoading} onClick={() => setPasswordVisible(value => !value)}>
              <svg viewBox="0 0 24 24" width="22" height="22" aria-hidden="true"><path d="M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12Z" fill="none" stroke="currentColor" strokeWidth="1.6" /><circle cx="12" cy="12" r="3" fill="none" stroke="currentColor" strokeWidth="1.6" />{passwordVisible && <path d="m3 3 18 18" stroke="currentColor" strokeWidth="1.6" />}</svg>
            </button>
          </div>
          <button className="auth-submit" type="submit" disabled={submitting || authLoading}>
            {submitting ? 'ログイン中…' : 'ログインする'}
          </button>
        </form>
        <Link className="auth-back" to="/forgot-password" state={{ email: email.trim() }}>パスワードをお忘れですか？</Link>
        <p className="auth-alternative">アカウントをお持ちでない方は<br /><Link to="/register">新規登録</Link></p>
        <Link className="auth-back" to="/topics">← お題一覧へ戻る</Link>
      </section>
    </main>
  )
}
