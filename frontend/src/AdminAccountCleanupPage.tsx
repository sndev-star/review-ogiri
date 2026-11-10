import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { getCsrfToken } from './authApi'

const endpoint = '/api/admin/unconfirmed-accounts'
type Preview = { eligibleCount: number; cutoff: string }

/** 対象件数を確認してから、同じ基準日時で手動整理を実行する。 */
export function AdminAccountCleanupPage() {
  const [preview, setPreview] = useState<Preview>()
  const [revision, setRevision] = useState(0)
  const [loadFailed, setLoadFailed] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [deleteFailed, setDeleteFailed] = useState(false)
  const [deletedCount, setDeletedCount] = useState<number>()

  useEffect(() => {
    const controller = new AbortController()
    async function load() {
      const response = await fetch(endpoint, { signal: controller.signal, cache: 'no-store' })
      if (!response.ok) throw new Error()
      const result = await response.json() as Preview
      if (!controller.signal.aborted) setPreview(result)
    }
    load().catch(() => { if (!controller.signal.aborted) setLoadFailed(true) })
    return () => controller.abort()
  }, [revision])

  function refresh() {
    setPreview(undefined)
    setLoadFailed(false)
    setDeleteFailed(false)
    setRevision(value => value + 1)
  }

  async function handleCleanup() {
    if (!preview?.eligibleCount || deleting) return
    if (!window.confirm(`削除対象の未確認アカウント ${preview.eligibleCount} 件を整理しますか？ 削除した登録情報は元に戻せません。`)) return

    setDeleting(true)
    setDeleteFailed(false)
    setDeletedCount(undefined)
    try {
      const token = await getCsrfToken()
      const response = await fetch(endpoint + '/cleanup', {
        method: 'POST', cache: 'no-store',
        headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
        body: JSON.stringify({ cutoff: preview.cutoff }),
      })
      if (!response.ok) throw new Error()
      const result = await response.json() as { deletedCount: number }
      setDeletedCount(result.deletedCount)
      refresh()
    } catch {
      setDeleteFailed(true)
    } finally {
      setDeleting(false)
    }
  }

  return <main className="page-shell admin-shell">
    <h1 className="page-title">未確認アカウントの整理</h1>
    <section className="review-article" aria-label="削除対象">
      <p>登録から7日以上経過し、メールアドレスが未確認の一般アカウントが対象です。</p>
      <p className="field-help">削除された利用者は同じメールアドレスで再登録できます。</p>
      {deletedCount !== undefined && <p className="form-success" role="status">{deletedCount} 件のアカウントを削除しました。</p>}
      {loadFailed ? <p role="alert" className="form-error">削除対象の件数を取得できませんでした。</p>
        : preview ? <p>削除対象 <strong>{preview.eligibleCount} 件</strong></p>
          : <p role="status">削除対象を確認しています…</p>}
      {deleteFailed && <p role="alert" className="form-error">削除結果を確認できませんでした。対象件数を再確認してください。</p>}
      <div className="admin-cleanup-actions">
        <button type="button" onClick={refresh} disabled={deleting || (!preview && !loadFailed)}>対象件数を再確認</button>
        <button type="button" className="primary-button" onClick={handleCleanup}
          disabled={!preview?.eligibleCount || deleting || deleteFailed}>
          {deleting ? '整理中…' : '対象のアカウントを削除する'}
        </button>
      </div>
    </section>
    <Link className="back-link" to="/admin/topics">← お題管理へ</Link>
  </main>
}
