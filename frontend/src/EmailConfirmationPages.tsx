import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { confirmEmail, resendConfirmation, type ConfirmationResponse } from './registrationApi'

/** 確認URLは受け取った画面内だけで表示し、永続保存しない。 */
export function VerifyEmailPage() {
  const location = useLocation()
  const initial = location.state as { email?: string; confirmation?: ConfirmationResponse } | null
  const [email, setEmail] = useState(initial?.email ?? '')
  const [confirmation, setConfirmation] = useState(initial?.confirmation)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  useEffect(() => {
    // 遷移時に受け取った本人確認URLを、ブラウザーの履歴へ残し続けない。
    if (initial?.confirmation) window.history.replaceState({ ...window.history.state,
      usr: { email: initial.email } }, '', window.location.href)
  }, [initial])
  async function handleResend(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy) return
    setBusy(true); setError(''); setNotice('')
    try {
      const result = await resendConfirmation(email)
      setConfirmation(result)
      setNotice(result.message)
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : '確認リンクを発行できませんでした。')
    } finally { setBusy(false) }
  }
  return <main className="page-shell auth-shell"><section className="auth-card registration-card" aria-labelledby="verify-title">
    <p className="eyebrow">ONE MORE STEP</p><h1 id="verify-title" className="page-title">メールアドレス確認</h1>
    <p className="auth-copy">メールアドレスの確認が完了すると、ログインできます。</p>
    {confirmation && <div className="form-notice">
      <p>{confirmation.message}</p>
      {confirmation.localConfirmationUrl && <Link className="confirmation-link" to={confirmation.localConfirmationUrl}>ローカル開発用の確認リンクを開く →</Link>}
    </div>}
    {!confirmation?.localConfirmationUrl && <p className="field-help">確認メールが届かない場合は、迷惑メールフォルダもご確認ください。</p>}
    <form onSubmit={handleResend}>
      <label htmlFor="confirmation-email">確認するメールアドレス</label>
      <input id="confirmation-email" type="email" autoComplete="email" required maxLength={254} value={email}
        onChange={event => { setEmail(event.target.value); setConfirmation(undefined) }} disabled={busy} />
      {error && <p role="alert" className="form-error">{error}</p>}
      {notice && <p role="status" className="form-notice">{notice}</p>}
      <button className="auth-submit" disabled={busy}>{busy ? '発行中…' : '確認リンクを再発行する'}</button>
    </form>
    <p className="field-help">再発行は60秒以上間隔をあけてください。再発行すると以前のリンクは使えなくなります。</p>
    <Link className="auth-back" to="/login">ログインへ</Link>
  </section></main>
}

/** リンクを開いた結果を表示する。StrictModeでEffectが再実行されてもトークンは一度だけ送る。 */
export function ConfirmEmailPage() {
  const [params] = useState(() => new URLSearchParams(window.location.hash.slice(1)))
  const pending = useRef<Promise<{ message: string }> | null>(null)
  const [result, setResult] = useState<{ success: boolean; message: string } | null>(null)
  useEffect(() => {
    let active = true
    if (!pending.current) {
      const userId = params.get('userId'), token = params.get('token')
      pending.current = userId && token ? confirmEmail(userId, token)
        : Promise.reject(new Error('確認リンクが無効、期限切れ、または使用済みです。確認リンクを再発行してください。'))
      // 確認情報をブラウザーの履歴からも除く。再読み込み時は再発行の案内へ進める。
      window.history.replaceState(window.history.state, '', window.location.pathname)
    }
    pending.current.then(body => { if (active) setResult({ success: true, message: body.message }) })
      .catch((cause: unknown) => { if (active) setResult({ success: false, message: cause instanceof Error ? cause.message : '確認できませんでした。' }) })
    return () => { active = false }
  }, [params])
  return <main className="page-shell auth-shell"><section className="auth-card registration-card" aria-labelledby="confirm-title">
    <h1 className="page-title" id="confirm-title">メールアドレス確認</h1>
    {!result ? <p role="status">確認しています…</p> : <>
      <p role={result.success ? 'status' : 'alert'} className={result.success ? 'form-success' : 'form-error'}>{result.message}</p>
      <Link className="auth-back" to={result.success ? '/login' : '/verify-email'}>{result.success ? 'ログインへ' : '確認リンクを再発行する'}</Link>
    </>}
  </section></main>
}
