import { useRef, useState } from 'react'
import { deleteTopic, TopicCreateError, type EditableTopic } from './adminTopicsApi'

/** 一覧と編集で同じ削除確認・エラー処理を使う。確認取消や失敗では入力を保持する。 */
export function TopicDeleteButton({ topic, disabled, dirty = false, onBusyChange, onDeleted }: {
  topic: Pick<EditableTopic, 'id' | 'name' | 'version'>
  disabled: boolean
  dirty?: boolean
  onBusyChange: (busy: boolean) => void
  onDeleted: () => void
}) {
  const sending = useRef(false)
  const [error, setError] = useState('')
  const [unavailable, setUnavailable] = useState(false)
  const [busy, setBusy] = useState(false)

  async function handleDelete() {
    if (sending.current || disabled || unavailable) return
    if (!window.confirm(`「${topic.name}」を削除しますか？\n管理一覧から除外され、関連レビューも閲覧できなくなります。画像・レビューなどのデータは保持されます。画面からは復元できません。${dirty ? '\n保存していない編集内容は破棄されます。' : ''}`)) return
    sending.current = true
    setBusy(true)
    onBusyChange(true)
    setError('')
    try {
      await deleteTopic(topic)
      onDeleted()
    } catch (cause) {
      const status = cause instanceof TopicCreateError ? cause.status : 0
      setUnavailable([401, 403, 404, 409].includes(status))
      setError(status === 401 ? 'ログインが切れました。再度ログインしてから削除してください。'
        : status === 403 ? 'お題を削除する権限がありません。'
          : status === 404 ? 'お題が見つかりません。削除された可能性があります。再読み込みしてください。'
            : status === 409 ? '別の画面で更新されています。再読み込みし、最新のお題を確認してから削除してください。'
              : 'お題を削除できませんでした。通信状態を確認して再度お試しください。')
    } finally {
      sending.current = false
      setBusy(false)
      onBusyChange(false)
    }
  }

  return <div className="topic-delete-control">
    <button className="topic-delete-button" type="button" aria-label={`「${topic.name}」を削除`}
      disabled={disabled || busy || unavailable} onClick={handleDelete}>{busy ? '削除中…' : '削除'}</button>
    {error && <p className="field-error" role="alert">{error}</p>}
  </div>
}
