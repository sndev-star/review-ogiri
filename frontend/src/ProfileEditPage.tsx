import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, Navigate, useBlocker, useNavigate } from 'react-router-dom'
import type { CurrentUser } from './authApi'
import { getProfile, saveProfile, ProfileApiError, type Profile, type ProfileErrors } from './profileApi'

type Props = {
  currentUser: CurrentUser | null; authLoading: boolean; authError: boolean
  onProfileSaved: (displayName: string) => void
  onLeaveGuardChange: (guard: (() => boolean) | null) => void
}
const returnTo = '/mypage/profile/edit'

/** 本人のプロフィールを取得してからフォームを表示する。 */
export function ProfileEditPage(props: Props) {
  if (props.authLoading) return <main className="page-shell review-shell"><p role="status">ログイン状態を確認しています…</p></main>
  if (props.authError) return <main className="page-shell review-shell"><p role="alert">ログイン状態を確認できませんでした。再読み込みしてお試しください。</p></main>
  if (!props.currentUser) return <Navigate to="/login" replace state={{ returnTo }} />
  return <ProfileEditContent key={props.currentUser.id} {...props} />
}

function ProfileEditContent(props: Props) {
  const [profile, setProfile] = useState<Profile>()
  const [error, setError] = useState(false)
  const [expired, setExpired] = useState(false)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    const controller = new AbortController()
    getProfile(controller.signal).then(value => { if (!controller.signal.aborted) setProfile(value) })
      .catch(cause => {
        if (controller.signal.aborted) return
        if (cause instanceof ProfileApiError && cause.status === 401) setExpired(true)
        else setError(true)
      })
    return () => controller.abort()
  }, [attempt])
  if (expired) return <Navigate to="/login" replace state={{ returnTo, reauthenticate: true }} />
  return <main className="page-shell review-shell">
    <h1 className="page-title">プロフィール編集</h1>
    {error ? <p className="status-message" role="alert">プロフィールを読み込めませんでした。<button onClick={() => { setError(false); setAttempt(value => value + 1) }}>再読み込み</button></p>
      : !profile ? <p className="status-message" role="status">プロフィールを読み込んでいます…</p>
        : <ProfileForm profile={profile} onProfileSaved={props.onProfileSaved} onLeaveGuardChange={props.onLeaveGuardChange} />}
  </main>
}

function ProfileForm({ profile, onProfileSaved, onLeaveGuardChange }: Pick<Props, 'onProfileSaved' | 'onLeaveGuardChange'> & { profile: Profile }) {
  const navigate = useNavigate()
  const [displayName, setDisplayName] = useState(profile.displayName)
  const [biography, setBiography] = useState(profile.biography ?? '')
  const [errors, setErrors] = useState<ProfileErrors>({})
  const [message, setMessage] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [expired, setExpired] = useState(false)
  const sending = useRef(false)
  const saved = useRef(false)
  const dirty = displayName !== profile.displayName || biography !== (profile.biography ?? '')
  const blocker = useBlocker(() => (dirty || sending.current) && !saved.current)
  useEffect(() => {
    if (blocker.state !== 'blocked') return
    if (!sending.current && window.confirm('入力内容が失われます。移動しますか？')) blocker.proceed()
    else blocker.reset()
  }, [blocker])
  useEffect(() => {
    onLeaveGuardChange(() => !sending.current && (!dirty || window.confirm('入力内容が失われます。ログアウトしますか？')))
    return () => onLeaveGuardChange(null)
  }, [dirty, submitting, onLeaveGuardChange])
  useEffect(() => {
    if (!dirty && !submitting) return
    const warn = (event: BeforeUnloadEvent) => { event.preventDefault(); event.returnValue = '' }
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [dirty, submitting])

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (sending.current || expired || !dirty) return
    const next: ProfileErrors = {}
    if (!displayName.trim()) next.displayName = 'ユーザー名を入力してください。'
    else if (displayName.length > 30) next.displayName = 'ユーザー名は30文字以内で入力してください。'
    if (biography.length > 300) next.biography = '自己紹介は300文字以内で入力してください。'
    setErrors(next); setMessage('')
    if (Object.keys(next).length) return
    sending.current = true; setSubmitting(true)
    try {
      const updated = await saveProfile({ displayName, biography })
      saved.current = true
      onProfileSaved(updated.displayName)
      navigate('/mypage', { replace: true, state: { profileUpdated: true } })
    } catch (cause) {
      if (cause instanceof ProfileApiError) {
        setErrors(cause.fieldErrors)
        if (cause.status === 401) { setExpired(true); setMessage('ログインが切れました。入力内容を控えてから再ログインしてください。') }
        else if (cause.status === 409) setMessage('別の処理で更新されました。入力内容を控えてから再読み込みしてください。')
        else setMessage(Object.keys(cause.fieldErrors).length ? '入力内容をご確認ください。' : '保存できませんでした。時間をおいて再度お試しください。')
      } else setMessage('保存できませんでした。通信状態を確認して再度お試しください。')
    } finally { sending.current = false; setSubmitting(false) }
  }

  return <form className="topic-form review-form profile-form" noValidate onSubmit={handleSubmit}>
    <fieldset className="review-fields" disabled={submitting}>
      <div className="topic-field">
        <label htmlFor="profile-name">ユーザー名 <span className="required-label">必須</span></label>
        <input id="profile-name" type="text" required autoComplete="nickname" value={displayName}
          aria-invalid={Boolean(errors.displayName)} aria-describedby="profile-name-help profile-name-error"
          onChange={event => { setDisplayName(event.target.value); setErrors(value => ({ ...value, displayName: undefined })) }} />
        <p className="field-help" id="profile-name-help">30文字以内で入力してください。</p>
        <p className="field-error" id="profile-name-error" role={errors.displayName ? 'alert' : undefined}>{errors.displayName}</p>
      </div>
      <div className="topic-field">
        <label htmlFor="profile-biography">自己紹介 <span className="optional-label">任意</span></label>
        <textarea id="profile-biography" rows={6} value={biography} aria-invalid={Boolean(errors.biography)} aria-describedby="profile-biography-count profile-biography-error"
          onChange={event => { setBiography(event.target.value); setErrors(value => ({ ...value, biography: undefined })) }} />
        <p className="field-help character-count" id="profile-biography-count">{biography.length} / 300文字</p>
        <p className="field-error" id="profile-biography-error" role={errors.biography ? 'alert' : undefined}>{errors.biography}</p>
      </div>
    </fieldset>
    {message && <p className="form-error" role="alert">{message}</p>}
    {expired && <Link className="confirmation-link" to="/login" state={{ returnTo, reauthenticate: true }}>再ログインする</Link>}
    <div className="topic-form-actions">
      <Link className="admin-cancel-link" to="/mypage" aria-disabled={submitting} onClick={event => { if (sending.current) event.preventDefault() }}>キャンセル</Link>
      <button className="auth-submit" type="submit" disabled={submitting || !dirty || expired}>{submitting ? '保存中…' : '変更を保存'}</button>
    </div>
  </form>
}
