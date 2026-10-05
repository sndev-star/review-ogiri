import { useRef, useState, type FormEvent } from 'react'
import { Link, Navigate, useNavigate } from 'react-router-dom'
import type { CurrentUser } from './authApi'
import { register, RegistrationError, type RegistrationErrors, type RegistrationInput } from './registrationApi'

/** 表示名・認証情報・同意だけを入力し、未確認アカウントとして登録する。 */
export function RegisterPage({ currentUser, authLoading }: { currentUser: CurrentUser | null; authLoading: boolean }) {
  const navigate = useNavigate()
  const busy = useRef(false)
  const [input, setInput] = useState<RegistrationInput>({ displayName: '', email: '', password: '', passwordConfirmation: '', acceptedPolicies: false })
  const [errors, setErrors] = useState<RegistrationErrors>({})
  const [submitting, setSubmitting] = useState(false)
  const [visible, setVisible] = useState({ password: false, passwordConfirmation: false })
  if (currentUser) return <Navigate to="/topics" replace />

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy.current) return
    const trimmed = { ...input, displayName: input.displayName.trim(), email: input.email.trim() }
    const next: RegistrationErrors = {}
    if (trimmed.displayName.length < 1 || trimmed.displayName.length > 30) next.displayName = ['ユーザー名は1文字以上30文字以下で入力してください。']
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(trimmed.email) || trimmed.email.length > 254) next.email = ['メールアドレスの形式を確認してください。']
    if (input.password.length < 8 || input.password.length > 64) next.password = ['パスワードは8文字以上64文字以下で入力してください。']
    if (!input.passwordConfirmation || input.password !== input.passwordConfirmation) next.passwordConfirmation = ['パスワードが一致しません。']
    if (!input.acceptedPolicies) next.acceptedPolicies = ['利用規約とプライバシーポリシーへの同意が必要です。']
    setErrors(next)
    if (Object.keys(next).length) return
    busy.current = true
    setSubmitting(true)
    try {
      const confirmation = await register(trimmed)
      // パスワードは次の画面やストレージへ渡さない。
      navigate('/verify-email', { replace: true, state: { email: trimmed.email, confirmation } })
    } catch (cause) {
      setErrors(cause instanceof RegistrationError
        ? { ...cause.errors, ...(Object.keys(cause.errors).length ? {} : { form: [cause.message] }) }
        : { form: ['登録できませんでした。時間をおいて再度お試しください。'] })
    } finally { busy.current = false; setSubmitting(false) }
  }

  const fieldError = (key: keyof RegistrationInput) => errors[key] && <p id={key + '-error'} className="field-error" role="alert">{errors[key]?.join(' ')}</p>
  return <main className="page-shell auth-shell">
    <section className="auth-card registration-card" aria-labelledby="register-title">
      <p className="eyebrow">JOIN US</p>
      <h1 className="page-title" id="register-title">新規登録</h1>
      <p className="auth-copy">アカウントを作成して、あなたのレビューを。</p>
      {authLoading && <p role="status">ログイン状態を確認しています…</p>}
      {errors.form && <p className="form-error" role="alert">{errors.form.join(' ')}</p>}
      <form onSubmit={handleSubmit} noValidate>
        <fieldset disabled={submitting || authLoading}>
          <div className="registration-field">
            <label htmlFor="displayName">ユーザー名</label>
            <input id="displayName" autoComplete="nickname" required maxLength={30} value={input.displayName}
              aria-invalid={!!errors.displayName} aria-describedby={'displayName-help' + (errors.displayName ? ' displayName-error' : '')}
              onChange={event => setInput({ ...input, displayName: event.target.value })} />
            <p id="displayName-help" className="field-help">後から変更できます</p>{fieldError('displayName')}
          </div>
          <div className="registration-field">
            <label htmlFor="email">メールアドレス</label>
            <input id="email" type="email" autoComplete="email" required maxLength={254} value={input.email}
              aria-invalid={!!errors.email} aria-describedby={errors.email ? 'email-error' : undefined}
              onChange={event => setInput({ ...input, email: event.target.value })} />{fieldError('email')}
          </div>
          {(['password', 'passwordConfirmation'] as const).map(key => <div className="registration-field" key={key}>
            <label htmlFor={key}>{key === 'password' ? 'パスワード' : 'パスワード（確認）'}</label>
            <div className="password-input">
              <input id={key} type={visible[key] ? 'text' : 'password'} autoComplete="new-password" required maxLength={64}
                value={input[key]} aria-invalid={!!errors[key]}
                aria-describedby={[key === 'password' ? 'password-help' : '', errors[key] ? key + '-error' : ''].filter(Boolean).join(' ') || undefined}
                onChange={event => setInput({ ...input, [key]: event.target.value })} />
              <button type="button" aria-label={(key === 'password' ? 'パスワード' : '確認用パスワード') + (visible[key] ? 'を隠す' : 'を表示')}
                aria-pressed={visible[key]} onClick={() => setVisible({ ...visible, [key]: !visible[key] })}>
                <svg viewBox="0 0 24 24" width="22" height="22" aria-hidden="true"><path d="M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12Z" fill="none" stroke="currentColor" strokeWidth="1.6" /><circle cx="12" cy="12" r="3" fill="none" stroke="currentColor" strokeWidth="1.6" />{visible[key] && <path d="m3 3 18 18" stroke="currentColor" strokeWidth="1.6" />}</svg>
              </button>
            </div>
            {key === 'password' && <p id="password-help" className="field-help">8文字以上64文字以下</p>}{fieldError(key)}
          </div>)}
          <div className="registration-field">
            <label className="policy-consent"><input type="checkbox" checked={input.acceptedPolicies} required
              aria-invalid={!!errors.acceptedPolicies} aria-describedby={errors.acceptedPolicies ? 'acceptedPolicies-error' : undefined}
              onChange={event => setInput({ ...input, acceptedPolicies: event.target.checked })} />
              <span><Link to="/terms" target="_blank" rel="noopener">利用規約</Link> と <Link to="/privacy" target="_blank" rel="noopener">プライバシーポリシー</Link> に同意する</span>
            </label>{fieldError('acceptedPolicies')}
          </div>
          <button className="auth-submit" type="submit">{submitting ? '登録中…' : '新規登録'}</button>
        </fieldset>
      </form>
      <p className="auth-alternative">すでにアカウントをお持ちの方はこちら<br /><Link to="/login">ログイン</Link></p>
    </section>
  </main>
}
