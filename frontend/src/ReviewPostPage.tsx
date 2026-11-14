import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useBlocker, useNavigate, useParams } from 'react-router-dom'
import type { CurrentUser } from './authApi'
import { getTopic, type TopicDetail } from './topicsApi'
import { createReview, deleteReview, getMyReview, updateReview, ReviewApiError, type MyReview, type ReviewFields, type ReviewDetail } from './reviewsApi'

type LeaveGuardChange = (guard: (() => boolean) | null) => void
type Props = { currentUser: CurrentUser | null; authLoading: boolean; authError: boolean; onLeaveGuardChange: LeaveGuardChange }

/** 直接アクセスも認証確認を待ち、お題・本人が変わったらフォームを作り直す。 */
export function ReviewPostPage({ currentUser, authLoading, authError, onLeaveGuardChange }: Props) {
  const { id = '' } = useParams()
  if (authLoading) return <main className="page-shell"><p className="status-message" role="status">ログイン状態を確認しています…</p></main>
  if (authError) return <main className="page-shell"><p className="status-message" role="alert">ログイン状態を確認できませんでした。再読み込みしてお試しください。</p></main>
  return <ReviewPostContent key={`${id}:${currentUser?.id ?? 'guest'}`} id={id} currentUser={currentUser} onLeaveGuardChange={onLeaveGuardChange} />
}

function ReviewPostContent({ id, currentUser, onLeaveGuardChange }: { id: string; currentUser: CurrentUser | null; onLeaveGuardChange: LeaveGuardChange }) {
  const [topic, setTopic] = useState<TopicDetail | null>()
  const [mine, setMine] = useState<MyReview | null>(null)
  const [loadError, setLoadError] = useState(false)
  useEffect(() => {
    const controller = new AbortController()
    if (!/^[1-9]\d*$/.test(id)) return () => controller.abort()
    Promise.all([getTopic(id, controller.signal), currentUser ? getMyReview(Number(id), controller.signal) : Promise.resolve(null)])
      .then(([value, review]) => { if (!controller.signal.aborted) { setTopic(value); setMine(review) } })
      .catch(() => { if (!controller.signal.aborted) setLoadError(true) })
    return () => controller.abort()
  }, [id, currentUser])
  return <main className="page-shell review-shell">
    <p className="eyebrow"><span className="eyebrow-line" /> WRITE A REVIEW</p>
    <h1 className="page-title">レビュー投稿</h1>
    {loadError ? <p className="status-message" role="alert">投稿に必要な情報を読み込めませんでした。<button onClick={() => window.location.reload()}>再読み込み</button></p>
      : topic === null || !/^[1-9]\d*$/.test(id) ? <div className="not-found"><p>お題が見つかりません。</p><Link to="/topics">お題一覧へ戻る →</Link></div>
        : topic === undefined ? <p className="status-message" role="status">お題を読み込んでいます…</p>
          : <><ReviewTopic topic={topic} />{mine !== null
            ? <div className="form-notice">{mine.isHidden
              ? <p>このお題への投稿は非公開になっています。同じお題への再投稿はできません。</p>
              : <><p>このお題には投稿済みです。</p><Link to={`/reviews/${mine.id}/edit`}>レビューを編集する</Link><br /><Link to={`/reviews/${mine.id}`}>投稿したレビューを見る →</Link></>}</div>
            : <><p className="field-help">投稿者名：{currentUser?.displayName ?? 'ゲスト'}</p>
              <ReviewForm topic={topic} isGuest={!currentUser} onLeaveGuardChange={onLeaveGuardChange} /></>}</>}
  </main>
}

export function ReviewTopic({ topic }: { topic: { id: number; name: string; imageUrl: string } }) {
  return <div className="review-topic"><img src={topic.imageUrl} alt={topic.name + 'のお題画像'} /><div><p className="eyebrow">TOPIC</p><h2><Link to={`/topics/${topic.id}`}>{topic.name}</Link></h2></div></div>
}

/** 投稿・編集の入力検証と離脱確認を共用し、本人の削除と保存中の二重送信を防ぐ。 */
export function ReviewForm({ topic, onLeaveGuardChange, review, isGuest = false }: { topic: Pick<TopicDetail, 'id' | 'name' | 'imageUrl'>; onLeaveGuardChange: LeaveGuardChange; review?: ReviewDetail; isGuest?: boolean }) {
  const navigate = useNavigate()
  const [rating, setRating] = useState(review?.rating ?? 0)
  const [title, setTitle] = useState(review?.title ?? '')
  const [body, setBody] = useState(review?.body ?? '')
  const [errors, setErrors] = useState<Partial<Record<ReviewFields, string>>>({})
  const [message, setMessage] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [expired, setExpired] = useState(false)
  const [conflictReview, setConflictReview] = useState<MyReview | null>(null)
  const [editConflict, setEditConflict] = useState(false)
  const sending = useRef(false)
  const saved = useRef(false)
  const dirty = rating !== (review?.rating ?? 0) || title !== (review?.title ?? '') || body !== (review?.body ?? '')
  const returnPath = review ? `/reviews/${review.id}/edit` : `/topics/${topic.id}/reviews/new`
  // SPA内の遷移と、再読み込み・タブを閉じる操作の両方で入力喪失を確認する。
  const blocker = useBlocker(() => (dirty || sending.current) && !saved.current)
  useEffect(() => {
    if (blocker.state !== 'blocked') return
    if (sending.current) { blocker.reset(); return }
    if (window.confirm('入力内容が失われます。この画面を離れますか？')) blocker.proceed()
    else blocker.reset()
  }, [blocker])
  useEffect(() => {
    // ログアウトはルーターの遷移ではないため、認証状態を消す前にも確認する。
    onLeaveGuardChange(() => !sending.current && (!dirty || window.confirm('入力内容が失われます。ログアウトしますか？')))
    return () => onLeaveGuardChange(null)
  }, [dirty, submitting, onLeaveGuardChange])
  useEffect(() => {
    if (!dirty && !submitting) return
    const warn = (event: BeforeUnloadEvent) => { event.preventDefault(); event.returnValue = '' }
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [dirty, submitting])

  async function handleDelete() {
    if (!review || sending.current || expired || editConflict) return
    const warning = 'このレビューを削除しますか？ 削除すると元に戻せません。' + (dirty ? '\n未保存の変更も破棄されます。' : '')
    if (!window.confirm(warning)) return
    sending.current = true; setSubmitting(true); setDeleting(true); setMessage(''); setErrors({})
    try {
      await deleteReview(review.id, review.updatedAt)
      // 削除確認で未保存内容の破棄も承認済み。遷移時の離脱確認は重ねない。
      saved.current = true
      navigate(`/topics/${topic.id}`, { replace: true, state: { reviewDeleted: true } })
    } catch (cause) {
      if (cause instanceof ReviewApiError) {
        if (cause.status === 401) { setExpired(true); setMessage('ログインが切れました。再度ログインしてください。') }
        else if (cause.status === 403) setMessage('このレビューを削除する権限がありません。')
        else if (cause.status === 404) setMessage('レビューまたはお題が非公開になったか、削除された可能性があります。')
        else if (cause.status === 409) { setEditConflict(true); setMessage('別の画面で更新または削除されています。入力内容を確認してから再読み込みしてください。') }
        else setMessage('削除できませんでした。時間をおいて再度お試しください。')
      } else setMessage('削除できませんでした。通信状態を確認して再度お試しください。')
    } finally { sending.current = false; setSubmitting(false); setDeleting(false) }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (sending.current || expired || conflictReview !== null || editConflict || (review && !dirty)) return
    const next: Partial<Record<ReviewFields, string>> = {}
    if (!rating) next.Rating = '星評価を選択してください'
    if (!title.trim()) next.Title = 'タイトルを入力してください。'
    else if (title.trim().length > 50) next.Title = 'タイトルは50文字以内で入力してください。'
    if (!body.trim()) next.Body = '本文を入力してください。'
    else if (body.trim().length > 3000) next.Body = '本文は3,000文字以内で入力してください。'
    setErrors(next); setMessage('')
    if (Object.keys(next).length) return
    sending.current = true; setSubmitting(true)
    try {
      const input = { rating, title: title.trim(), body: body.trim() }
      let reviewId: number
      if (review) { await updateReview(review.id, input, review.updatedAt); reviewId = review.id }
      else reviewId = await createReview(topic.id, input, isGuest)
      saved.current = true
      navigate(`/reviews/${reviewId}`, { replace: true, state: review ? { updated: true } : { created: true } })
    } catch (cause) {
      if (cause instanceof ReviewApiError) {
        setErrors(cause.fieldErrors)
        if (cause.status === 401) { setExpired(true); setMessage('ログインが切れました。再度ログインしてください。') }
        else if (cause.status === 403) setMessage('このレビューを編集する権限がありません。')
        else if (cause.status === 404) setMessage(review ? 'レビューまたはお題が非公開になったか、削除された可能性があります。変更内容は保存されていません。' : 'お題が非公開になったか、削除された可能性があります。お題一覧をご確認ください。')
        else if (cause.status === 409 && review) { setEditConflict(true); setMessage('別の画面で更新されています。入力内容を確認してから再読み込みしてください。変更内容は保存されていません。') }
        else if (cause.status === 409) {
          setMessage('このお題には投稿済みです。入力内容は保存されていません。')
          // 別タブの投稿と競合した場合も、既存レビューを上書きせず閲覧へ案内する。
          const mine = await getMyReview(topic.id).catch(() => null)
          if (mine?.isHidden) setMessage('このお題への投稿は非公開になっています。同じお題への再投稿はできません。')
          setConflictReview(mine)
        } else if (cause.status === 429) setMessage('投稿が集中しています。1分ほど待ってから再度お試しください。')
        else setMessage(cause.fieldErrors.Review ?? (Object.keys(cause.fieldErrors).length ? '入力内容をご確認ください。' : `${review ? '保存' : '投稿'}できませんでした。時間をおいて再度お試しください。`))
      } else setMessage(`${review ? '保存' : '投稿'}できませんでした。通信状態を確認して再度お試しください。`)
    } finally { sending.current = false; setSubmitting(false) }
  }

  return <form className="topic-form review-form" noValidate onSubmit={handleSubmit}>
    {isGuest && <div className="form-notice">
      <p>ゲスト投稿は、投稿後の編集・削除ができません。登録・ログイン後もアカウントには引き継がれません。</p>
      <p>投稿を管理したい方は、<Link to="/login" state={{ returnTo: returnPath }}>ログイン</Link>してから投稿してください。</p>
    </div>}
    <fieldset className="review-fields" disabled={submitting}>
      <fieldset className="star-field" aria-describedby={errors.Rating ? 'rating-error' : 'rating-help'} aria-invalid={Boolean(errors.Rating)}>
        <legend>星評価 <span className="required-label">必須</span></legend>
        <div className="star-options">{[1, 2, 3, 4, 5].map(value => <label key={value} className={value <= rating ? 'selected' : ''}>
          <input type="radio" name="rating" value={value} checked={rating === value} aria-label={`${value}点`} onChange={() => { setRating(value); setErrors(current => ({ ...current, Rating: undefined })) }} />
          <span aria-hidden="true">{value <= rating ? '★' : '☆'}</span>
        </label>)}</div>
        <p className="field-help" id="rating-help">{rating ? `${rating} / 5` : '星を選んで評価してください。'}</p>
        {errors.Rating && <p className="field-error" id="rating-error" role="alert">{errors.Rating}</p>}
      </fieldset>
      <div className="topic-field">
        <label htmlFor="review-title">レビュータイトル <span className="required-label">必須</span></label>
        <input id="review-title" type="text" required value={title} placeholder="ひとことで言うと？" aria-invalid={Boolean(errors.Title)} aria-describedby="title-count title-error"
          onChange={event => { setTitle(event.target.value); setErrors(current => ({ ...current, Title: undefined })) }}
          onKeyDown={event => { if (event.key === 'Enter' && !event.nativeEvent.isComposing) event.preventDefault() }} />
        <p className={title.trim().length > 50 ? 'field-error character-count' : 'field-help character-count'} id="title-count">{title.trim().length} / 50</p>
        <p className="field-error" id="title-error" role={errors.Title ? 'alert' : undefined}>{errors.Title}</p>
      </div>
      <div className="topic-field">
        <label htmlFor="review-body">レビュー本文 <span className="required-label">必須</span></label>
        <textarea id="review-body" rows={9} required value={body} placeholder="このお題について、あなたのレビューを書いてください。" aria-invalid={Boolean(errors.Body)} aria-describedby="body-count body-error"
          onChange={event => { setBody(event.target.value); setErrors(current => ({ ...current, Body: undefined })) }} />
        <p className={body.trim().length > 3000 ? 'field-error character-count' : 'field-help character-count'} id="body-count">{body.trim().length} / 3000</p>
        <p className="field-error" id="body-error" role={errors.Body ? 'alert' : undefined}>{errors.Body}</p>
      </div>
    </fieldset>
    <p className="field-help">前後の空白は保存時に取り除きます。{!isGuest && '1つのお題に投稿できるレビューは1件です。'}</p>
    {isGuest && <p className="field-help">投稿ボタンを押すと、<Link to="/terms">利用規約</Link>と<Link to="/privacy">プライバシーポリシー</Link>に同意したものとします。個人情報や秘密情報を書き込まないでください。</p>}
    {message && <p className="form-error" role="alert">{message}</p>}
    {expired && <Link className="confirmation-link" to="/login" state={{ returnTo: returnPath, reauthenticate: true }}>再ログインする</Link>}
    {editConflict && <button type="button" onClick={() => { if (!dirty || window.confirm('入力内容が失われます。最新のレビューを読み込みますか？')) window.location.reload() }}>最新のレビューを再読み込み</button>}
    {conflictReview && !conflictReview.isHidden && <Link className="confirmation-link" to={`/reviews/${conflictReview.id}`}>投稿したレビューを見る →</Link>}
    <div className={review ? 'review-edit-actions' : undefined}>
      {review && <button className="topic-delete-button review-delete-button" type="button" disabled={submitting || expired || editConflict} onClick={handleDelete}>{deleting ? '削除中…' : 'レビューを削除'}</button>}
      <div className="topic-form-actions">
        <Link className="admin-cancel-link" to={review ? `/reviews/${review.id}` : `/topics/${topic.id}`} aria-disabled={submitting} onClick={event => { if (submitting) event.preventDefault() }}>キャンセル</Link>
        <button className="auth-submit" type="submit" disabled={submitting || expired || conflictReview !== null || editConflict || Boolean(review && !dirty)}>{submitting && !deleting ? (review ? '保存中…' : '投稿中…') : (review ? '変更を保存する' : 'レビューを投稿する')}</button>
      </div>
    </div>
  </form>
}
