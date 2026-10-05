import { useEffect, useState, type FormEvent, type KeyboardEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { createTopic, TopicCreateError, type TopicFields } from './adminTopicsApi'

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
export function AdminTopicCreatePage() {
  const navigate = useNavigate()
  const [name, setName] = useState('')
  const [image, setImage] = useState<File | null>(null)
  const [previewUrl, setPreviewUrl] = useState('')
  const [tags, setTags] = useState<string[]>([])
  const [tagInput, setTagInput] = useState('')
  const [errors, setErrors] = useState<Partial<Record<TopicFields, string>>>({})
  const [submitError, setSubmitError] = useState('')
  const [submitting, setSubmitting] = useState(false)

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
    if (event.key === 'Enter') { event.preventDefault(); addTag() }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) return
    setSubmitError('')
    const trimmedName = name.trim()
    const pendingTag = tagInput.trim()
    const allTags = pendingTag ? [...tags, pendingTag] : tags
    const nextErrors: Partial<Record<TopicFields, string>> = {}
    if (!trimmedName) nextErrors.Name = 'お題名を入力してください。'
    else if (trimmedName.length > 50) nextErrors.Name = 'お題名は50文字以内で入力してください。'
    nextErrors.Image = imageError(image)
    if (allTags.length > 5) nextErrors.Tags = 'タグは5個以内で設定してください。'
    else if (allTags.some(tag => tag.length > 50)) nextErrors.Tags = 'タグ名は50文字以内で入力してください。'
    else if (new Set(allTags).size !== allTags.length) nextErrors.Tags = '同じタグを重複して設定できません。'
    setErrors(nextErrors)
    if (Object.values(nextErrors).some(Boolean) || !image) return

    setSubmitting(true)
    try {
      await createTopic(trimmedName, image, allTags)
      navigate('/admin/topics?created=1', { replace: true })
    } catch (cause) {
      if (cause instanceof TopicCreateError) {
        setErrors(cause.fieldErrors)
        setSubmitError(cause.status === 401 ? 'ログインが切れました。再度ログインしてください。'
          : cause.status === 403 ? 'お題を登録する権限がありません。'
            : Object.keys(cause.fieldErrors).length ? '' : 'お題を登録できませんでした。時間をおいて再度お試しください。')
      } else {
        setSubmitError('お題を登録できませんでした。通信状態を確認して再度お試しください。')
      }
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <main className="page-shell admin-shell">
      <div className="admin-heading"><div><p className="eyebrow"><span className="eyebrow-line" /> ADMIN</p><h1 className="page-title">お題登録</h1></div></div>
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
          <label htmlFor="topic-image">お題画像 <span className="required-label">必須</span></label>
          <input id="topic-image" type="file" accept=".jpg,.jpeg,.png,.webp,image/jpeg,image/png,image/webp" required
            disabled={submitting} aria-invalid={Boolean(errors.Image)} aria-describedby={errors.Image ? 'topic-image-error' : 'topic-image-help'}
            onChange={event => {
              const selected = event.target.files?.[0] ?? null
              setImage(selected)
              setPreviewUrl(selected && !imageError(selected) ? URL.createObjectURL(selected) : '')
              setErrors(current => ({ ...current, Image: undefined }))
            }} />
          {errors.Image ? <p className="field-error" id="topic-image-error" role="alert">{errors.Image}</p>
            : <p className="field-help" id="topic-image-help">JPG・PNG・WebP、5MB以下。4:3の画像を推奨します。</p>}
          {previewUrl && <div className="topic-image-preview"><img src={previewUrl} alt="選択したお題画像のプレビュー" /></div>}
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

        <p className="topic-form-note">平均評価・レビュー数は登録後にレビューから自動計算されます。</p>
        {submitError && <p className="form-error" role="alert">{submitError}</p>}
        <div className="topic-form-actions">
          <Link className="admin-cancel-link" to="/admin/topics" aria-disabled={submitting} onClick={event => { if (submitting) event.preventDefault() }}>キャンセル</Link>
          <button className="auth-submit" type="submit" disabled={submitting}>{submitting ? '登録中…' : '登録する'}</button>
        </div>
      </form>
    </main>
  )
}
