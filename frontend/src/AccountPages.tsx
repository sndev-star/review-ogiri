import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react'
import { Link, Navigate, useBlocker, useLocation, useNavigate } from 'react-router-dom'
import { logout, type CurrentUser } from './authApi'
import { AccountApiError, changePassword, deleteAccount, type PasswordInput, type PasswordErrors } from './accountApi'

type AuthProps = { currentUser: CurrentUser | null; authLoading: boolean; authError: boolean }
type GuardProps = { onLeaveGuardChange: (guard: (() => boolean) | null) => void }
const accountPath = '/mypage/account'
const passwordPath = accountPath + '/password'
const deletionWarning = 'アカウントを削除すると元に戻せません。投稿済みのレビューは削除されず、投稿者名は「退会済みユーザー」として表示されます。'

function Authenticated({ currentUser, authLoading, authError, children, path }: AuthProps & { children: ReactNode; path: string }) {
  if (authLoading) return <main className="page-shell review-shell"><p role="status">ログイン状態を確認しています…</p></main>
  if (authError) return <main className="page-shell review-shell"><p role="alert">ログイン状態を確認できませんでした。再読み込みしてお試しください。</p></main>
  if (!currentUser) return <Navigate to="/login" replace state={{ returnTo: path }} />
  return children
}

/** 保存中の画面遷移・ヘッダーログアウト・再読み込みを抑止する。 */
function useBusyGuard(busy: boolean, onLeaveGuardChange: GuardProps['onLeaveGuardChange']) {
  const completedRef = useRef(false)
  const blocker = useBlocker(() => busy && !completedRef.current)
  useEffect(() => { if (blocker.state === 'blocked') blocker.reset() }, [blocker])
  useEffect(() => {
    onLeaveGuardChange(() => !busy)
    const warn = (event: BeforeUnloadEvent) => { event.preventDefault(); event.returnValue = '' }
    if (busy) window.addEventListener('beforeunload', warn)
    return () => { onLeaveGuardChange(null); window.removeEventListener('beforeunload', warn) }
  }, [busy, onLeaveGuardChange])
  return completedRef
}

/** 認証情報の確認と通常操作・退会の入口を、公開プロフィール編集から分離する。 */
export function AccountSettingsPage(props: AuthProps & GuardProps & { onSignedOut: () => void }) {
  const [signedOut, setSignedOut] = useState(false)
  // 完了後は認証必須画面のログイン誘導より、公開画面への遷移を優先する。
  if (signedOut) return <Navigate to="/topics" replace />
  return <Authenticated {...props} path={accountPath}><AccountSettingsContent key={props.currentUser?.id} {...props}
    onSignedOut={() => { setSignedOut(true); props.onSignedOut() }} /></Authenticated>
}

function AccountSettingsContent({ currentUser, onSignedOut, onLeaveGuardChange }: AuthProps & GuardProps & { onSignedOut: () => void }) {
  const location = useLocation()
  const navigate = useNavigate()
  const [busy, setBusy] = useState(false)
  const [operation, setOperation] = useState<'logout' | 'delete'>()
  const [error, setError] = useState('')
  const [expired, setExpired] = useState(false)
  const sending = useRef(false)
  const completedRef = useBusyGuard(busy, onLeaveGuardChange)
  const [success, setSuccess] = useState(!!(location.state as { passwordChanged?: boolean } | null)?.passwordChanged)
  useEffect(() => {
    if (!success) return
    // 履歴に完了フラグを残さず、再訪問で古い成功メッセージを表示しない。
    navigate(accountPath, { replace: true, state: null })
    const timer = window.setTimeout(() => setSuccess(false), 8000)
    return () => window.clearTimeout(timer)
  }, [success, navigate])

  async function run(action: 'logout' | 'delete') {
    if (sending.current) return
    if (action === 'delete' && !window.confirm('アカウントを削除しますか？\n' + deletionWarning)) return
    sending.current = true
    setError(''); setOperation(action)
    const request = action === 'delete' ? deleteAccount() : logout()
    setBusy(true)
    try {
      await request
      completedRef.current = true
      setBusy(false)
      onSignedOut()
    } catch (cause) {
      if (cause instanceof AccountApiError && cause.status === 401) setExpired(true)
      else setError(action === 'delete' ? 'アカウントを削除できませんでした。通信状態を確認して再度お試しください。' : 'ログアウトできませんでした。再度お試しください。')
    } finally { sending.current = false; setBusy(false) }
  }
  if (expired) return <Navigate to="/login" replace state={{ returnTo: accountPath, reauthenticate: true }} />
  return <main className="page-shell review-shell account-shell">
    <h1 className="page-title">アカウント設定</h1>
    {success && <p className="form-success" role="status">パスワードを変更しました。</p>}
    {error && <p className="form-error" role="alert">{error}</p>}
    <div className="account-card" aria-busy={busy}>
      <section className="account-section" aria-labelledby="email-heading">
        <h2 id="email-heading">メールアドレス</h2>
        <dl className="account-email"><dt>メールアドレス</dt><dd>{currentUser?.email}</dd></dl>
      </section>
      <section className="account-section" aria-labelledby="password-heading">
        <h2 id="password-heading">パスワード</h2><p>ログインに使用するパスワードを変更できます。</p>
        <Link className="account-button" to={passwordPath} aria-disabled={busy} onClick={event => { if (busy) event.preventDefault() }}>パスワードを変更する <span aria-hidden="true">→</span></Link>
      </section>
      <section className="account-section" aria-labelledby="logout-heading">
        <h2 id="logout-heading">ログアウト</h2>
        <button className="account-button" disabled={busy} onClick={() => void run('logout')}>{busy && operation === 'logout' ? 'ログアウト中…' : 'ログアウト'}</button>
      </section>
      <section className="account-section account-danger" aria-labelledby="delete-heading">
        <h2 id="delete-heading">アカウント削除</h2>
        <p>アカウントを削除すると元に戻せません。<br />投稿済みのレビューは削除されず、投稿者名は「退会済みユーザー」として表示されます。</p>
        <button className="account-button account-delete" disabled={busy} onClick={() => void run('delete')}>{busy && operation === 'delete' ? '削除中…' : 'アカウントを削除'}</button>
      </section>
    </div>
  </main>
}

/** 現在のパスワードによる確認を伴う本人専用の変更フォーム。 */
export function PasswordChangePage(props: AuthProps & GuardProps) {
  return <Authenticated {...props} path={passwordPath}><PasswordForm key={props.currentUser?.id} onLeaveGuardChange={props.onLeaveGuardChange} /></Authenticated>
}

function PasswordForm({ onLeaveGuardChange }: GuardProps) {
  const navigate = useNavigate()
  const [input, setInput] = useState<PasswordInput>({ currentPassword: '', newPassword: '', passwordConfirmation: '' })
  const [visible, setVisible] = useState({ currentPassword: false, newPassword: false, passwordConfirmation: false })
  const [errors, setErrors] = useState<PasswordErrors>({})
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)
  const [expired, setExpired] = useState(false)
  const sending = useRef(false)
  const completedRef = useBusyGuard(busy, onLeaveGuardChange)

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (sending.current || expired) return
    const next: PasswordErrors = {}
    if (!input.currentPassword) next.currentPassword = '現在のパスワードを入力してください。'
    if (!input.newPassword) next.newPassword = '新しいパスワードを入力してください。'
    else if (input.newPassword.length < 8 || input.newPassword.length > 64) next.newPassword = '新しいパスワードは8文字以上64文字以下で入力してください。'
    else if (input.newPassword === input.currentPassword) next.newPassword = '現在と異なるパスワードを入力してください。'
    if (!input.passwordConfirmation) next.passwordConfirmation = '新しいパスワード（確認）を入力してください。'
    else if (input.newPassword !== input.passwordConfirmation) next.passwordConfirmation = '新しいパスワードが一致しません。'
    setErrors(next); setMessage('')
    if (Object.keys(next).length) return
    sending.current = true; setBusy(true)
    try {
      await changePassword(input)
      completedRef.current = true
      setBusy(false)
      navigate(accountPath, { replace: true, state: { passwordChanged: true } })
    } catch (cause) {
      if (cause instanceof AccountApiError) {
        setErrors(cause.fieldErrors)
        if (cause.status === 401) setExpired(true)
        setMessage(cause.status === 401 ? 'ログインが切れました。再度ログインしてください。'
          : cause.status === 429 ? '操作が続いています。しばらく待ってから再度お試しください。'
            : Object.keys(cause.fieldErrors).length ? '' : 'パスワードを変更できませんでした。再度お試しください。')
      } else setMessage('パスワードを変更できませんでした。通信状態を確認して再度お試しください。')
    } finally { sending.current = false; setBusy(false) }
  }
  const labels = { currentPassword: '現在のパスワード', newPassword: '新しいパスワード', passwordConfirmation: '新しいパスワード（確認）' }
  return <main className="page-shell review-shell">
    <h1 className="page-title">パスワード変更</h1>
    <form className="auth-card registration-card password-change-card" onSubmit={submit} noValidate aria-busy={busy}>
      {message && <p className="form-error" role="alert">{message}{expired && <> <Link to="/login" state={{ returnTo: passwordPath, reauthenticate: true }}>ログインへ</Link></>}</p>}
      <fieldset disabled={busy || expired}>
        {(Object.keys(labels) as (keyof PasswordInput)[]).map(key => <div className="registration-field" key={key}>
          <label htmlFor={key}>{labels[key]}</label>
          <div className="password-input">
            <input id={key} type={visible[key] ? 'text' : 'password'} required value={input[key]}
              autoComplete={key === 'currentPassword' ? 'current-password' : 'new-password'}
              aria-invalid={!!errors[key]} aria-describedby={[key === 'newPassword' ? 'new-password-help' : '', errors[key] ? key + '-error' : ''].filter(Boolean).join(' ') || undefined}
              onChange={event => setInput({ ...input, [key]: event.target.value })} />
            <button type="button" aria-label={labels[key] + (visible[key] ? 'を隠す' : 'を表示')} aria-pressed={visible[key]}
              onClick={() => setVisible({ ...visible, [key]: !visible[key] })}>
              <svg viewBox="0 0 24 24" width="22" height="22" aria-hidden="true"><path d="M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12Z" fill="none" stroke="currentColor" strokeWidth="1.6" /><circle cx="12" cy="12" r="3" fill="none" stroke="currentColor" strokeWidth="1.6" />{visible[key] && <path d="m3 3 18 18" stroke="currentColor" strokeWidth="1.6" />}</svg>
            </button>
          </div>
          {key === 'newPassword' && <p id="new-password-help" className="field-help">8文字以上64文字以下で入力してください</p>}
          {errors[key] && <p id={key + '-error'} className="field-error" role="alert">{errors[key]}</p>}
        </div>)}
        <button className="auth-submit" type="submit">{busy ? '変更中…' : 'パスワードを変更する'}</button>
      </fieldset>
      <Link className="password-cancel" to={accountPath} aria-disabled={busy} onClick={event => { if (busy) event.preventDefault() }}>キャンセル</Link>
    </form>
  </main>
}
