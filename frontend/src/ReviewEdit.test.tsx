import { render, screen, fireEvent, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import App from './App'
import type { ReviewDetail } from './reviewsApi'

const member = { id: 'member', email: 'member@example.test', displayName: 'ねぼすけ', isAdmin: false }
const original: ReviewDetail = { id: 42, topicId: 1, topicName: '二度寝', imageUrl: '/api/topics/1/image', tags: ['朝'], authorId: 'member', authorName: 'ねぼすけ', rating: 3, title: 'あと5分', body: 'と思ったら\n30分。', createdAt: '2026-10-06T00:00:00Z', updatedAt: null, helpfulCount: 0, hasVoted: false, canVote: false }
const response = (body: unknown, status = 200) => ({ ok: status >= 200 && status < 300, status, json: async () => body }) as Response

function mockApi(options: { anonymous?: boolean; mine?: number; missing?: boolean; status?: number; put?: () => Promise<Response>; deletion?: () => Promise<Response> } = {}) {
  let review = { ...original }
  const api = vi.fn(async (url: string, init?: RequestInit) => {
    if (url === '/api/auth/me') return response(member, options.anonymous ? 401 : 200)
    if (url === '/api/auth/csrf') return response({ token: 'csrf-test' })
    if (url === '/api/auth/login') return response(member)
    if (url === '/api/auth/logout') return response(null)
    if (url === '/api/reviews/42' && init?.method === 'DELETE') {
      if (options.deletion) return options.deletion()
      if (options.status) return response(null, options.status)
      return response(null, 204)
    }
    if (url === '/api/reviews/42' && init?.method === 'PUT') {
      if (options.put) return options.put()
      if (options.status) return response({ errors: options.status === 400 ? { Title: ['タイトルを確認してください。'] } : {} }, options.status)
      const input = JSON.parse(String(init.body)) as { rating: number; title: string; body: string }
      review = { ...review, ...input, updatedAt: '2026-10-06T10:00:00Z' }
      return response(null, 204)
    }
    if (url === '/api/reviews/42') return response(review, options.missing ? 404 : 200)
    if (url === '/api/topics/1/reviews/mine') return response({ id: options.mine ?? 42 })
    if (url === '/api/topics/1') return response({ id: 1, name: review.topicName, imageUrl: review.imageUrl, tags: review.tags, createdAt: review.createdAt, averageRating: review.rating, reviewCount: 1 })
    if (url === '/api/topics/1/reviews?page=1') return response({ items: [], page: 1, pageSize: 6, totalCount: 0 })
    throw new Error(`Unexpected request: ${url}`)
  })
  vi.stubGlobal('fetch', api)
  return api
}

beforeEach(() => window.history.replaceState({}, '', '/reviews/42/edit'))
afterEach(() => { vi.unstubAllGlobals(); vi.restoreAllMocks() })

it('保存内容を初期表示し、CSRF付きで更新して詳細と集計を再取得する', async () => {
  const api = mockApi()
  render(<App />)
  expect(await screen.findByLabelText(/レビュータイトル/)).toHaveValue(original.title)
  expect(screen.getByLabelText(/レビュー本文/)).toHaveValue(original.body)
  expect(screen.getByLabelText('3点')).toBeChecked()
  expect(screen.getByRole('button', { name: '変更を保存する' })).toBeDisabled()
  fireEvent.click(screen.getByLabelText('5点'))
  fireEvent.change(screen.getByLabelText(/レビュータイトル/), { target: { value: ' 改訂版 ' } })
  fireEvent.change(screen.getByLabelText(/レビュー本文/), { target: { value: ' もっと寝る\n朝が来た。 ' } })
  await userEvent.click(screen.getByRole('button', { name: '変更を保存する' }))
  expect(await screen.findByRole('heading', { name: '改訂版' })).toBeInTheDocument()
  expect(screen.getByText('レビューを更新しました。')).toBeInTheDocument()
  expect(screen.queryByText(/更新日：/)).not.toBeInTheDocument()
  expect(await screen.findByLabelText('平均評価 5.0 / 5、1件のレビュー')).toBeInTheDocument()
  expect(api).toHaveBeenCalledWith('/api/reviews/42', expect.objectContaining({ method: 'PUT', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': 'csrf-test' }, body: JSON.stringify({ rating: 5, title: '改訂版', body: 'もっと寝る\n朝が来た。', expectedUpdatedAt: null }) }))
  expect(window.location.pathname).toBe('/reviews/42')
})

it('他人のレビューには編集フォームを表示しない', async () => {
  mockApi({ mine: 77 })
  render(<App />)
  expect(await screen.findByText('このレビューを編集する権限がありません。')).toBeInTheDocument()
  expect(screen.queryByLabelText(/レビュータイトル/)).not.toBeInTheDocument()
  expect(screen.queryByRole('button', { name: 'レビューを削除' })).not.toBeInTheDocument()
})

it('未変更でも確認後にCSRF付きで削除し、お題詳細を再取得して戻る', async () => {
  const api = mockApi()
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true)
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: 'レビューを削除' }))
  expect(confirm).toHaveBeenCalledExactlyOnceWith('このレビューを削除しますか？ 削除すると元に戻せません。')
  expect(await screen.findByText('レビューを削除しました。')).toBeInTheDocument()
  expect(window.location.pathname).toBe('/topics/1')
  expect(api).toHaveBeenCalledWith('/api/reviews/42', expect.objectContaining({ method: 'DELETE', credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': 'csrf-test' }, body: JSON.stringify({ expectedUpdatedAt: null }) }))
  expect(api).toHaveBeenCalledWith('/api/topics/1', expect.anything())
})

it('変更中の削除確認に未保存内容の破棄を含め、取消時は入力を保持する', async () => {
  const api = mockApi()
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  render(<App />)
  await screen.findByLabelText(/レビュータイトル/)
  fireEvent.change(screen.getByLabelText(/レビュータイトル/), { target: { value: '編集中' } })
  await userEvent.click(screen.getByRole('button', { name: 'レビューを削除' }))
  expect(confirm).toHaveBeenCalledWith(expect.stringContaining('未保存の変更も破棄されます。'))
  expect(screen.getByLabelText(/レビュータイトル/)).toHaveValue('編集中')
  expect(api.mock.calls.some(([, init]) => init?.method === 'DELETE')).toBe(false)
  confirm.mockReturnValue(true)
  await userEvent.click(screen.getByRole('button', { name: 'レビューを削除' }))
  await screen.findByText('レビューを削除しました。')
  expect(confirm).toHaveBeenCalledTimes(2)
})

it.each([400, 401, 403, 404, 409, 500])('削除APIが%sを返した場合は入力を保持して案内する', async status => {
  mockApi({ status })
  vi.spyOn(window, 'confirm').mockReturnValue(true)
  render(<App />)
  await screen.findByLabelText(/レビュータイトル/)
  fireEvent.change(screen.getByLabelText(/レビュータイトル/), { target: { value: '編集中' } })
  await userEvent.click(screen.getByRole('button', { name: 'レビューを削除' }))
  await screen.findByRole('alert')
  expect(screen.getByLabelText(/レビュータイトル/)).toHaveValue('編集中')
  expect(window.location.pathname).toBe('/reviews/42/edit')
  if (status === 409) {
    expect(screen.getByRole('button', { name: 'レビューを削除' })).toBeDisabled()
    expect(screen.getByRole('button', { name: '変更を保存する' })).toBeDisabled()
    expect(screen.getByRole('button', { name: '最新のレビューを再読み込み' })).toBeInTheDocument()
  }
  if (status === 401) expect(screen.getByRole('link', { name: '再ログインする' })).toBeInTheDocument()
})

it('削除中は未変更でも二重送信・保存・画面遷移・ログアウト・再読み込みを止める', async () => {
  let finish!: (value: Response) => void
  const pending = new Promise<Response>(resolve => { finish = resolve })
  const api = mockApi({ deletion: () => pending })
  vi.spyOn(window, 'confirm').mockReturnValue(true)
  render(<App />)
  await userEvent.click(await screen.findByRole('button', { name: 'レビューを削除' }))
  expect(await screen.findByRole('button', { name: '削除中…' })).toBeDisabled()
  expect(screen.getByRole('button', { name: '変更を保存する' })).toBeDisabled()
  fireEvent.click(screen.getByRole('button', { name: '削除中…' }))
  fireEvent.submit(screen.getByLabelText(/レビュー本文/).closest('form')!)
  await userEvent.click(screen.getByRole('link', { name: 'キャンセル' }))
  await userEvent.click(screen.getByRole('link', { name: '参考になった？ お題一覧へ' }))
  await userEvent.click(screen.getByRole('button', { name: member.displayName }))
  await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
  const event = new Event('beforeunload', { cancelable: true })
  window.dispatchEvent(event)
  expect(event.defaultPrevented).toBe(true)
  expect(window.location.pathname).toBe('/reviews/42/edit')
  expect(api.mock.calls.filter(([, init]) => init?.method === 'DELETE')).toHaveLength(1)
  expect(api.mock.calls.some(([url, init]) => url === '/api/auth/logout' || init?.method === 'PUT')).toBe(false)
  finish(response(null, 500))
  await screen.findByText('削除できませんでした。時間をおいて再度お試しください。')
})

it('削除の通信失敗でも編集内容を保持し、再試行できる', async () => {
  mockApi({ deletion: () => Promise.reject(new Error('offline')) })
  vi.spyOn(window, 'confirm').mockReturnValue(true)
  render(<App />)
  await screen.findByLabelText(/レビュータイトル/)
  fireEvent.change(screen.getByLabelText(/レビュータイトル/), { target: { value: '編集中' } })
  await userEvent.click(screen.getByRole('button', { name: 'レビューを削除' }))
  await screen.findByText('削除できませんでした。通信状態を確認して再度お試しください。')
  expect(screen.getByLabelText(/レビュータイトル/)).toHaveValue('編集中')
  expect(screen.getByRole('button', { name: 'レビューを削除' })).toBeEnabled()
})

it('見つからないレビューには編集フォームを表示しない', async () => {
  mockApi({ missing: true })
  render(<App />)
  expect(await screen.findByText('レビューが見つかりません。')).toBeInTheDocument()
  expect(screen.queryByLabelText(/レビュータイトル/)).not.toBeInTheDocument()
})

it('未ログインの直接アクセスはログイン後に元の編集画面へ戻る', async () => {
  mockApi({ anonymous: true })
  render(<App />)
  await screen.findByRole('heading', { name: 'ログイン' })
  await userEvent.type(screen.getByLabelText('メールアドレス'), member.email)
  await userEvent.type(screen.getByLabelText('パスワード'), 'dummy-password')
  await userEvent.click(screen.getByRole('button', { name: 'ログインする' }))
  expect(await screen.findByLabelText(/レビュータイトル/)).toHaveValue(original.title)
  expect(window.location.pathname).toBe('/reviews/42/edit')
})

it('未変更のキャンセルは確認せず、変更後のキャンセルとログアウトは確認する', async () => {
  mockApi()
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  render(<App />)
  await screen.findByLabelText(/レビュータイトル/)
  await userEvent.click(screen.getByRole('link', { name: 'キャンセル' }))
  await screen.findByRole('heading', { name: original.title })
  expect(confirm).not.toHaveBeenCalled()
  await userEvent.click(await screen.findByRole('link', { name: 'レビューを編集する' }))
  await screen.findByLabelText(/レビュータイトル/)
  fireEvent.change(screen.getByLabelText(/レビュータイトル/), { target: { value: '編集中' } })
  await userEvent.click(screen.getByRole('link', { name: 'キャンセル' }))
  expect(confirm).toHaveBeenCalled()
  expect(window.location.pathname).toBe('/reviews/42/edit')
  await userEvent.click(screen.getByRole('button', { name: member.displayName }))
  await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
  expect(screen.getByLabelText(/レビュータイトル/)).toHaveValue('編集中')
})

it.each([400, 401, 403, 404, 409, 500])('保存APIが%sを返した場合、入力を保持して案内する', async status => {
  mockApi({ status })
  render(<App />)
  await screen.findByLabelText(/レビュータイトル/)
  fireEvent.change(screen.getByLabelText(/レビュータイトル/), { target: { value: '編集中' } })
  await userEvent.click(screen.getByRole('button', { name: '変更を保存する' }))
  await waitFor(() => expect(screen.getAllByRole('alert').length).toBeGreaterThan(0))
  expect(screen.getByLabelText(/レビュータイトル/)).toHaveValue('編集中')
  expect(window.location.pathname).toBe('/reviews/42/edit')
  if (status === 409) {
    expect(screen.getByText(/別の画面で更新されています/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: '変更を保存する' })).toBeDisabled()
    expect(screen.getByRole('button', { name: '最新のレビューを再読み込み' })).toBeInTheDocument()
  }
  if (status === 401) expect(screen.getByRole('link', { name: '再ログインする' })).toHaveAttribute('href', '/login')
})

it('保存中は二重送信と画面遷移を止める', async () => {
  let finish!: (value: Response) => void
  const pending = new Promise<Response>(resolve => { finish = resolve })
  const api = mockApi({ put: () => pending })
  render(<App />)
  await screen.findByLabelText(/レビュータイトル/)
  fireEvent.change(screen.getByLabelText(/レビュータイトル/), { target: { value: '編集中' } })
  await userEvent.click(screen.getByRole('button', { name: '変更を保存する' }))
  expect(await screen.findByRole('button', { name: '保存中…' })).toBeDisabled()
  fireEvent.submit(screen.getByLabelText(/レビュー本文/).closest('form')!)
  await userEvent.click(screen.getByRole('link', { name: '参考になった？ お題一覧へ' }))
  expect(window.location.pathname).toBe('/reviews/42/edit')
  expect(api.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(1)
  finish(response(null, 500))
  await screen.findByText('保存できませんでした。時間をおいて再度お試しください。')
})

it('編集でも必須・文字数を検証し、不正な内容はAPIへ送信しない', async () => {
  const api = mockApi()
  render(<App />)
  await screen.findByLabelText(/レビュータイトル/)
  fireEvent.change(screen.getByLabelText(/レビュータイトル/), { target: { value: '　 ' } })
  fireEvent.change(screen.getByLabelText(/レビュー本文/), { target: { value: 'い'.repeat(3001) } })
  await userEvent.click(screen.getByRole('button', { name: '変更を保存する' }))
  expect(screen.getByText('タイトルを入力してください。')).toBeInTheDocument()
  expect(screen.getByText('本文は3,000文字以内で入力してください。')).toBeInTheDocument()
  expect(api.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(0)
})
