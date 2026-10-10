import { useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react'
import { Link, useBlocker, useNavigate } from 'react-router-dom'
import { createTopic, updateTopic, TopicCreateError, type TopicFields, type EditableTopic } from './adminTopicsApi'
import { TopicDeleteButton } from './TopicDeleteButton'

const maxImageBytes = 5_000_000
const allowedImages: Record<string, string[]> = {
  'image/jpeg': ['jpg', 'jpeg'],
  'image/png': ['png'],
  'image/webp': ['webp'],
}

function imageError(file: File | null): string | undefined {
  if (!file) return 'お題画像を選択してください。'
  if (file.size === 0) return '空の画像は登録できません。'
  if (file.size > maxImageBytes) return '画像は5MB以下にしてください。'
  const extension = file.name.split('.').pop()?.toLowerCase() ?? ''
  if (!allowedImages[file.type]?.includes(extension)) return 'JPG・PNG・WebP形式の画像を選択してください。'
}

/** APIと同じ入力制限を先に確認し、登録後は管理一覧へ戻る。 */
export function AdminTopicCreatePage({ onLeaveGuardChange }: { onLeaveGuardChange?: (guard: (() => boolean) | null) => void }) {
  return <AdminTopicForm onLeaveGuardChange={onLeaveGuardChange} />
}

/** 登録・編集で入力欄を共用し、編集時は画像の維持と入力中の離脱確認に対応する。 */
export function AdminTopicForm({ topic, onLeaveGuardChange }: { topic?: EditableTopic; onLeaveGuardChange?: (guard: (() => boolean) | null) => void }) {
  const navigate = useNavigate()
  const [name, setName] = useState(topic?.name ?? '')
  const [image, setImage] = useState<File | null>(null)
  const [previewUrl, setPreviewUrl] = useState('')
  const [tags, setTags] = useState<string[]>(topic?.tags ?? [])
  const [tagInput, setTagInput] = useState('')
  const [errors, setErrors] = useState<Partial<Record<TopicFields, string>>>({})
  const [submitError, setSubmitError] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [unavailable, setUnavailable] = useState(false)
  const [expired, setExpired] = useState(false)
  const [isPublished, setIsPublished] = useState(topic?.isPublished ?? false)
  const sending = useRef(false)
  const saved = useRef(false)
  const imageInput = useRef<HTMLInputElement>(null)
  const dirty = Boolean(name !== (topic?.name ?? '') || image || tagInput.trim() || isPublished !== (topic?.isPublished ?? false) ||
    JSON.stringify([...tags].sort()) !== JSON.stringify([...(topic?.tags ?? [])].sort()))
  const blocker = useBlocker(() => !saved.current && (dirty || sending.current))
  useEffect(() => {
    if (blocker.state !== 'blocked') return
    if (sending.current) blocker.reset()
    else if (window.confirm('入力内容が失われます。この画面を離れますか？')) blocker.proceed()
    else blocker.reset()
  }, [blocker])
  useEffect(() => {
    if (!onLeaveGuardChange) return
    onLeaveGuardChange(() => !sending.current && (!dirty || window.confirm('入力内容が失われます。ログアウトしますか？')))
    return () => onLeaveGuardChange(null)
  }, [topic, dirty, submitting, onLeaveGuardChange])
  useEffect(() => {
    if (!dirty && !submitting) return
    const warn = (event: BeforeUnloadEvent) => { event.preventDefault(); event.returnValue = '' }
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [dirty, submitting])

  useEffect(() => () => { if (previewUrl) URL.revokeObjectURL(previewUrl) }, [previewUrl])

  function addTag() {
    const tag = tagInput.trim()
    if (!tag) { setErrors(current => ({ ...current, Tags: 'タグ名を入力してください。' })); return }
    if (tag.length > 50) { setErrors(current => ({ ...current, Tags: 'タグ名は50文字以内で入力してください。' })); return }
    if (tags.includes(tag)) { setErrors(current => ({ ...current, Tags: '同じタグを重複して設定できません。' })); return }
    if (tags.length >= 5) { setErrors(current => ({ ...current, Tags: 'タグは5個以内で設定してください。' })); return }
    setTags(current => [...current, tag])
    setTagInput('')
    setErrors(current => ({ ...current, Tags: undefined }))
  }

  function handleTagKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'Enter' && !event.nativeEvent.isComposing) { event.preventDefault(); addTag() }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (sending.current || unavailable || (topic && !dirty)) return
    setSubmitError('')
    const trimmedName = name.trim()
    const pendingTag = tagInput.trim()
    const allTags = pendingTag ? [...tags, pendingTag] : tags
    const nextErrors: Partial<Record<TopicFields, string>> = {}
    if (!trimmedName) nextErrors.Name = 'お題名を入力してください。'
    else if (trimmedName.length > 50) nextErrors.Name = 'お題名は50文字以内で入力してください。'
    nextErrors.Image = topic && !image ? undefined : imageError(image)
    if (allTags.length > 5) nextErrors.Tags = 'タグは5個以内で設定してください。'
    else if (allTags.some(tag => tag.length > 50)) nextErrors.Tags = 'タグ名は50文字以内で入力してください。'
    else if (new Set(allTags).size !== allTags.length) nextErrors.Tags = '同じタグを重複して設定できません。'
    setErrors(nextErrors)
    if (Object.values(nextErrors).some(Boolean) || (!topic && !image)) return

    sending.current = true
    setSubmitting(true)
    try {
      if (topic) await updateTopic(topic, trimmedName, image, allTags, isPublished)
      else await createTopic(trimmedName, image!, allTags, isPublished)
      saved.current = true
      navigate(topic ? '/admin/topics?updated=1' : '/admin/topics?created=1', { replace: true })
    } catch (cause) {
      if (cause instanceof TopicCreateError) {
        setErrors(cause.fieldErrors)
        if ([401, 403, 404].includes(cause.status) || cause.fieldErrors.ExpectedVersion) setUnavailable(true)
        if (cause.status === 401) setExpired(true)
        setSubmitError(cause.status === 401 ? 'ログインが切れました。再度ログインしてください。'
          : cause.status === 403 ? 'お題を管理する権限がありません。'
          : cause.status === 404 ? 'お題が見つかりません。削除された可能性があります。'
          : cause.fieldErrors.ExpectedVersion ? cause.fieldErrors.ExpectedVersion
            : Object.keys(cause.fieldErrors).length ? '' : `お題を${topic ? '保存' : '登録'}できませんでした。時間をおいて再度お試しください。`)
      } else {
        setSubmitError(`お題を${topic ? '保存' : '登録'}できませんでした。通信状態を確認して再度お試しください。`)
      }
    } finally {
      sending.current = false
      setSubmitting(false)
    }
  }

  return (
    <main className="page-shell admin-shell">
      <div className="admin-heading"><div><p className="eyebrow"><span className="eyebrow-line" /> ADMIN</p><h1 className="page-title">{topic ? 'お題編集' : 'お題登録'}</h1></div></div>
      <form className="topic-form" onSubmit={handleSubmit} noValidate>
        <div className="topic-field">
          <label htmlFor="topic-name">お題名 <span className="required-label">必須</span></label>
          <input id="topic-name" type="text" placeholder="例：行けたら行く" maxLength={50} required
            value={name} disabled={submitting} aria-invalid={Boolean(errors.Name)} aria-describedby={errors.Name ? 'topic-name-error' : 'topic-name-help'}
            onChange={event => { setName(event.target.value); setErrors(current => ({ ...current, Name: undefined })) }}
            onKeyDown={event => {
              // 日本語入力の変換確定は妨げず、通常のEnterによる意図しない登録だけを防ぐ。
              if (event.key === 'Enter' && !event.nativeEvent.isComposing) event.preventDefault()
            }} />
          {errors.Name ? <p className="field-error" id="topic-name-error" role="alert">{errors.Name}</p>
            : <p className="field-help" id="topic-name-help">50文字以内。前後の空白は登録時に取り除きます。</p>}
        </div>

        <div className="topic-field">
          <label htmlFor="topic-image">お題画像 <span className="required-label">{topic ? '変更する場合のみ選択' : '必須'}</span></label>
          <input ref={imageInput} id="topic-image" type="file" accept=".jpg,.jpeg,.png,.webp,image/jpeg,image/png,image/webp" required={!topic}
            disabled={submitting} aria-invalid={Boolean(errors.Image)} aria-describedby={errors.Image ? 'topic-image-error' : 'topic-image-help'}
            onChange={event => {
              const selected = event.target.files?.[0] ?? null
              setImage(selected)
              setPreviewUrl(selected && !imageError(selected) ? URL.createObjectURL(selected) : '')
              setErrors(current => ({ ...current, Image: undefined }))
            }} />
          {errors.Image ? <p className="field-error" id="topic-image-error" role="alert">{errors.Image}</p>
            : <p className="field-help" id="topic-image-help">JPG・PNG・WebP、5MB以下。16:9の画像を推奨します。表示枠に合わせて画像の一部が切り抜かれます。{topic && '選択しなければ現在の画像を保持します。'}</p>}
          {(previewUrl || topic?.imageUrl) && <div className="topic-image-preview"><img src={previewUrl || topic?.imageUrl} alt={previewUrl ? '選択したお題画像のプレビュー' : '現在のお題画像'} /></div>}
          {topic && image && <button type="button" disabled={submitting} onClick={() => {
            setImage(null); setPreviewUrl(''); setErrors(current => ({ ...current, Image: undefined }))
            if (imageInput.current) imageInput.current.value = ''
          }}>画像の変更を取り消す</button>}
        </div>

        <div className="topic-field">
          <label htmlFor="topic-tag">タグ <span className="optional-label">任意・最大5個</span></label>
          <div className="tag-entry">
            <input id="topic-tag" type="text" placeholder="例：言葉" maxLength={50} value={tagInput}
              disabled={submitting || tags.length >= 5} aria-invalid={Boolean(errors.Tags)} aria-describedby={errors.Tags ? 'topic-tags-error' : 'topic-tags-help'}
              onChange={event => { setTagInput(event.target.value); setErrors(current => ({ ...current, Tags: undefined })) }} onKeyDown={handleTagKeyDown} />
            <button type="button" onClick={addTag} disabled={submitting || tags.length >= 5}>追加</button>
          </div>
          {errors.Tags ? <p className="field-error" id="topic-tags-error" role="alert">{errors.Tags}</p>
            : <p className="field-help" id="topic-tags-help">タグを入力して「追加」を押してください。</p>}
          {tags.length > 0 && <ul className="tag-chips" aria-label="追加済みタグ">{tags.map(tag => (
            <li key={tag}><span>#{tag}</span><button type="button" aria-label={`${tag}を削除`} disabled={submitting}
              onClick={() => setTags(current => current.filter(value => value !== tag))}>×</button></li>
          ))}</ul>}
        </div>

        <div className="topic-field">
          <label className="publication-switch" htmlFor="topic-published">
            <input id="topic-published" type="checkbox" role="switch" checked={isPublished} disabled={submitting}
              aria-describedby="topic-publication-help" onChange={event => setIsPublished(event.target.checked)} />
            <span className="switch-track" aria-hidden="true" /><span>公開する</span>
          </label>
          <p className="field-help" id="topic-publication-help">{isPublished ? '保存すると公開一覧に表示されます。' : '非公開で保存します。管理画面から後で公開できます。'}非公開のお題と関連レビューは閲覧・投稿・編集できません。データは保持されます。</p>
        </div>
        <p className="topic-form-note">平均評価・レビュー数はレビューから自動計算されます。</p>
        {submitError && <p className="form-error" role="alert">{submitError}</p>}
        {topic && expired && <Link to="/login" state={{ returnTo: `/admin/topics/${topic.id}/edit`, reauthenticate: true }}>再ログインする</Link>}
        {unavailable && <button type="button" onClick={() => { if (!dirty || window.confirm('入力内容が失われます。再読み込みしますか？')) window.location.reload() }}>再読み込み</button>}
        <div className="topic-form-actions">
          <Link className="admin-cancel-link" to="/admin/topics" aria-disabled={submitting} onClick={event => { if (submitting) event.preventDefault() }}>キャンセル</Link>
          <button className="auth-submit" type="submit" disabled={submitting || unavailable || Boolean(topic && !dirty)}>{topic ? (submitting ? '保存中…' : '変更を保存する') : (submitting ? '登録中…' : '登録する')}</button>
        </div>
      </form>
      {topic && <section className="topic-delete-section" aria-label="お題の削除">
        <p>削除すると管理一覧から除外され、関連レビューも閲覧できなくなります。</p>
        <TopicDeleteButton topic={topic} disabled={submitting || unavailable} dirty={dirty}
          onBusyChange={busy => { sending.current = busy; setSubmitting(busy) }}
          onDeleted={() => { saved.current = true; navigate('/admin/topics?deleted=1', { replace: true }) }} />
      </section>}
    </main>
  )
}
