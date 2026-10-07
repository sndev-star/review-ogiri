import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { getEditableTopic, type EditableTopic, TopicCreateError } from './adminTopicsApi'
import { AdminTopicForm } from './AdminTopicCreatePage'

/** 管理者専用APIから保存内容を読み込み、対象が変わったら編集フォームを作り直す。 */
export function AdminTopicEditPage({ onLeaveGuardChange }: { onLeaveGuardChange: (guard: (() => boolean) | null) => void }) {
  const { id = '' } = useParams()
  return <EditContent key={id} id={id} onLeaveGuardChange={onLeaveGuardChange} />
}

function EditContent({ id, onLeaveGuardChange }: { id: string; onLeaveGuardChange: (guard: (() => boolean) | null) => void }) {
  const [topic, setTopic] = useState<EditableTopic | null>()
  const [error, setError] = useState('')
  useEffect(() => {
    const controller = new AbortController()
    if (!/^[1-9]\d*$/.test(id)) return () => controller.abort()
    getEditableTopic(id, controller.signal).then(value => { if (!controller.signal.aborted) setTopic(value) })
      .catch(cause => {
        if (controller.signal.aborted) return
        setError(cause instanceof TopicCreateError && [401, 403].includes(cause.status)
          ? 'ログイン状態または管理者権限を確認してください。' : 'お題を読み込めませんでした。')
      })
    return () => controller.abort()
  }, [id])
  if (topic) return <AdminTopicForm topic={topic} onLeaveGuardChange={onLeaveGuardChange} />
  return <main className="page-shell admin-shell"><h1 className="page-title">お題編集</h1>
    {error ? <p role="alert">{error}<button onClick={() => window.location.reload()}>再読み込み</button></p>
      : topic === null || !/^[1-9]\d*$/.test(id) ? <p>お題が見つかりません。</p>
        : <p role="status">お題を読み込んでいます…</p>}
    <Link to="/admin/topics">お題管理へ戻る</Link>
  </main>
}
