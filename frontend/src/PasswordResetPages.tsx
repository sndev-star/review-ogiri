import { useEffect, useState, type FormEvent } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { RegistrationError, requestPasswordReset, resetPassword } from './registrationApi'

export function ForgotPasswordPage() {
  const location = useLocation()
  const [email, setEmail] = useState((location.state as { email?: string } | null)?.email ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy) return
    setBusy(true)
    setError('')
    setNotice('')
    try {
      setNotice((await requestPasswordReset(email)).message)
    } catch (cause) {
      setError(cause instanceof RegistrationError ? cause.errors.email?.[0] ?? cause.message
        : '再設定を申請できませんでした。時間をおいてお試しください。')
    } finally {
      setBusy(false)
    }
  }

  return <main className="page-shell auth-shell"><section className="auth-card" aria-labelledby="forgot-password-title">
    <h1 className="page-title" id="forgot-password-title">パスワード再設定</h1>
    <p className="auth-copy">登録したメールアドレスを入力してください。</p>
    <form onSubmit={handleSubmit}>
      <label htmlFor="reset-email">メールアドレス</label>
      <input id="reset-email" type="email" autoComplete="email" required maxLength={254}
        value={email} onChange={event => { setEmail(event.target.value); setNotice(''); setError('') }} disabled={busy} />
      {error && <p className="form-error" role="alert">{error}</p>}
      <button className="auth-submit" disabled={busy}>{busy ? '申請中…' : '再設定メールを申請する'}</button>
    </form>
    {notice && <p className="form-notice" role="status">{notice}</p>}
    <p className="field-help">登録直後の方は、先にメールアドレスを確認してください。</p>
    <Link className="confirmation-link" to="/verify-email" state={{ email: email.trim() }}>確認メールを再発行する</Link>
    <Link className="auth-back" to="/login">ログインへ</Link>
  </section></main>
}

const invalidLink = '再設定リンクが無効、期限切れ、または使用済みです。再設定メールをもう一度申請してください。'

/** トークンは画面内だけで保持し、パスワードを送信するまで消費しない。 */
export function ResetPasswordPage() {
  const [params] = useState(() => new URLSearchParams(window.location.hash.slice(1)))
  const userId = params.get('userId')
  const token = params.get('token')
  const [password, setPassword] = useState('')
  const [confirmation, setConfirmation] = useState('')
  const [visible, setVisible] = useState({ password: false, confirmation: false })
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  useEffect(() => {
    if (window.location.hash)
      window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search)
  }, [])

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || !userId || !token) return
    if (password !== confirmation) {
      setError('パスワードが一致しません。')
      return
    }
    setBusy(true)
    setError('')
    try {
      const result = await resetPassword(userId, token, password, confirmation)
      setPassword('')
      setConfirmation('')
      setNotice(result.message)
    } catch (cause) {
      setError(cause instanceof RegistrationError
        ? cause.errors.password?.[0] ?? cause.errors.passwordConfirmation?.[0] ?? cause.message
        : 'パスワードを再設定できませんでした。時間をおいてお試しください。')
    } finally {
      setBusy(false)
    }
  }

  return <main className="page-shell auth-shell"><section className="auth-card" aria-labelledby="reset-password-title">
    <h1 className="page-title" id="reset-password-title">パスワード再設定</h1>
    {notice ? <>
      <p className="form-success" role="status">{notice}</p>
      <Link className="auth-back" to="/login" reloadDocument>ログインへ</Link>
    </> : <>
      {userId && token ? <form onSubmit={handleSubmit}>
        {([
          { key: 'password', id: 'reset-password', label: '新しいパスワード（8〜64文字）',
            toggleLabel: '新しいパスワード', value: password, setValue: setPassword, minLength: 8 },
          { key: 'confirmation', id: 'reset-password-confirmation', label: '新しいパスワード（確認）',
            toggleLabel: '新しいパスワード（確認）', value: confirmation, setValue: setConfirmation },
        ] as const).map(field => <div className="registration-field" key={field.key}>
          <label htmlFor={field.id}>{field.label}</label>
          <div className="password-input">
            <input id={field.id} type={visible[field.key] ? 'text' : 'password'} autoComplete="new-password"
              required minLength={'minLength' in field ? field.minLength : undefined} maxLength={64}
              value={field.value} onChange={event => field.setValue(event.target.value)} disabled={busy} />
            <button type="button" aria-label={field.toggleLabel + (visible[field.key] ? 'を隠す' : 'を表示')}
              aria-pressed={visible[field.key]} disabled={busy}
              onClick={() => setVisible(previous => ({ ...previous, [field.key]: !previous[field.key] }))}>
              <svg viewBox="0 0 24 24" width="22" height="22" aria-hidden="true">
                <path d="M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12Z" fill="none" stroke="currentColor" strokeWidth="1.6" />
                <circle cx="12" cy="12" r="3" fill="none" stroke="currentColor" strokeWidth="1.6" />
                {visible[field.key] && <path d="m3 3 18 18" stroke="currentColor" strokeWidth="1.6" />}
              </svg>
            </button>
          </div>
        </div>)}
        {error && <p className="form-error" role="alert">{error}</p>}
        <button className="auth-submit" disabled={busy}>{busy ? '再設定中…' : 'パスワードを再設定する'}</button>
      </form> : <p className="form-error" role="alert">{invalidLink}</p>}
      <Link className="auth-back" to="/forgot-password">再設定メールをもう一度申請する</Link>
    </>}
  </section></main>
}
