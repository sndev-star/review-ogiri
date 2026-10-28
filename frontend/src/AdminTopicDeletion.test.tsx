import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, it, vi } from 'vitest'
import App from './App'

const admin = { id: 'admin-1', displayName: '管理者', email: 'admin@example.test', isAdmin: true }
const topic = { id: 1, name: '重力', imageUrl: '/api/admin/topics/1/image', tags: ['自然'], version: 'version-1', isPublished: false, createdAt: '2026-10-01', reviewCount: 2 }
function response(body: unknown, status = 200): Response {
  return { ok: status >= 200 && status < 300, status, json: async () => body } as Response
}
function mockDeletion(status = 204, pending?: Promise<Response>) {
  let deleted = false
  const mock = vi.fn((url: string, options?: RequestInit) => {
    if (url === '/api/auth/me') return Promise.resolve(response(admin))
    if (url === '/api/auth/csrf') return Promise.resolve(response({ token: 'token' }))
    if (url === '/api/admin/topics/1' && options?.method === 'DELETE') {
      if (status === 204) deleted = true
      return pending ?? Promise.resolve(response({}, status))
    }
    if (url === '/api/admin/topics/1') return Promise.resolve(response(topic))
    if (url.startsWith('/api/admin/topics?page=')) return Promise.resolve(response({ items: deleted ? [] : [topic], page: Number(url.split('=').pop()), pageSize: 24, totalCount: deleted ? 0 : 25 }))
    throw new Error(`Unexpected request: ${url}`)
  })
  vi.stubGlobal('fetch', mock)
  return mock
}
afterEach(() => { vi.unstubAllGlobals(); vi.restoreAllMocks() })

it('管理一覧の削除を取り消すと通信せず、お題が残る', async () => {
  window.history.replaceState({}, '', '/admin/topics')
  const mock = mockDeletion()
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: '「重力」を削除' }))
  expect(confirm).toHaveBeenCalledWith(expect.stringContaining('関連レビューも閲覧できなくなります'))
  expect(confirm).toHaveBeenCalledWith(expect.stringContaining('「重力」'))
  expect(mock.mock.calls.some(([, options]) => options?.method === 'DELETE')).toBe(false)
  expect(screen.getByRole('heading', { name: '重力' })).toBeInTheDocument()
})

it('管理一覧で非公開のお題を削除し、トークンと版を送り一覧を再取得する', async () => {
  window.history.replaceState({}, '', '/admin/topics')
  const mock = mockDeletion()
  vi.spyOn(window, 'confirm').mockReturnValue(true)
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: '「重力」を削除' }))
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('お題を削除しました'))
  await waitFor(() => expect(screen.queryByRole('heading', { name: '重力' })).not.toBeInTheDocument())
  const options = mock.mock.calls.find(([, options]) => options?.method === 'DELETE')?.[1]
  expect(options?.headers).toMatchObject({ 'Content-Type': 'application/json', 'X-CSRF-TOKEN': 'token' })
  expect(JSON.parse(options?.body as string)).toEqual({ expectedVersion: topic.version })
  expect(mock.mock.calls.filter(([url]) => url === '/api/admin/topics?page=1')).toHaveLength(2)
})

it('最終ページの最後のお題を削除すると前のページに戻る', async () => {
  window.history.replaceState({}, '', '/admin/topics?page=2')
  mockDeletion()
  vi.spyOn(window, 'confirm').mockReturnValue(true)
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: '「重力」を削除' }))
  await waitFor(() => expect(window.location.search).toBe('?deleted=1'))
  expect(await screen.findByRole('heading', { name: 'お題がまだ登録されていません。' })).toBeInTheDocument()
})

it.each([401, 403, 404, 409, 500])('削除失敗%sではお題を残し、エラーと再試行可否を表示する', async status => {
  window.history.replaceState({}, '', '/admin/topics')
  mockDeletion(status)
  vi.spyOn(window, 'confirm').mockReturnValue(true)
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: '「重力」を削除' }))
  expect(await screen.findByRole('alert')).toHaveTextContent(status === 409 ? '別の画面で更新' : status === 401 ? 'ログインが切れ' : status === 403 ? '権限' : status === 404 ? '見つかりません' : '削除できませんでした')
  expect(screen.getByRole('heading', { name: '重力' })).toBeInTheDocument()
  const button = screen.getByRole('button', { name: '「重力」を削除' })
  if (status === 500) expect(button).toBeEnabled()
  else expect(button).toBeDisabled()
})

it('削除中は二重送信・画面遷移・ログアウトを防ぐ', async () => {
  window.history.replaceState({}, '', '/admin/topics')
  let finish!: (value: Response) => void
  const mock = mockDeletion(204, new Promise(resolve => { finish = resolve }))
  vi.spyOn(window, 'confirm').mockReturnValue(true)
  render(<App />)
  const button = await screen.findByRole('button', { name: '「重力」を削除' })
  await userEvent.dblClick(button)
  expect(button).toBeDisabled()
  await userEvent.click(screen.getByRole('link', { name: '重力を編集' }))
  await userEvent.click(screen.getByRole('button', { name: admin.displayName }))
  await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
  expect(window.location.pathname).toBe('/admin/topics')
  expect(mock.mock.calls.filter(([, options]) => options?.method === 'DELETE')).toHaveLength(1)
  finish(response({}, 204))
  expect(await screen.findByText('お題を削除しました。')).toBeInTheDocument()
})

it('編集内容を変更した後の削除では破棄を確認し、成功時は離脱確認なしで一覧へ戻る', async () => {
  window.history.replaceState({}, '', '/admin/topics/1/edit')
  const mock = mockDeletion()
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true)
  render(<App />)
  await userEvent.type(await screen.findByLabelText(/お題名/), '変更')
  await userEvent.click(screen.getByRole('button', { name: '「重力」を削除' }))
  expect(confirm).toHaveBeenCalledWith(expect.stringContaining('保存していない編集内容は破棄されます'))
  expect(await screen.findByRole('status')).toHaveTextContent('お題を削除しました')
  expect(confirm).toHaveBeenCalledTimes(1)
  expect(mock.mock.calls.some(([, options]) => options?.method === 'PUT')).toBe(false)
})

it('編集画面で削除に失敗しても入力を保持する', async () => {
  window.history.replaceState({}, '', '/admin/topics/1/edit')
  mockDeletion(409)
  vi.spyOn(window, 'confirm').mockReturnValue(true)
  render(<App />)
  await userEvent.type(await screen.findByLabelText(/お題名/), '変更')
  await userEvent.click(screen.getByRole('button', { name: '「重力」を削除' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('最新のお題を確認')
  expect(screen.getByLabelText(/お題名/)).toHaveValue('重力変更')
  expect(window.location.pathname).toBe('/admin/topics/1/edit')
})
