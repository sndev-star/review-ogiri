import { render, screen, fireEvent, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import App from './App'

const topic = { id: 1, name: '二度寝', imageUrl: '/api/topics/1/image', tags: ['朝'], createdAt: '2026-10-06T00:00:00Z', averageRating: null, reviewCount: 0 }
const member = { id: 'member', email: 'member@example.test', displayName: 'ねぼすけ', isAdmin: false }
const detail = { id: 42, topicId: 1, topicName: topic.name, imageUrl: topic.imageUrl, tags: topic.tags, authorName: member.displayName, rating: 3, title: 'あと5分', body: 'と思ったら\n30分。', createdAt: '2026-10-06T00:00:00Z', updatedAt: null, helpfulCount: 0, hasVoted: false, canVote: false }
const response = (body: unknown, status = 200) => ({ ok: status >= 200 && status < 300, status, json: async () => body }) as Response

function mockApi(options: { anonymous?: boolean; mine?: number; postStatus?: number; fieldErrors?: Record<string, string[]>; post?: () => Promise<Response>; topicMissing?: boolean; network?: boolean; readTopic?: () => Response; readMine?: () => Response } = {}) {
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    if (url === '/api/auth/me') return response(member, options.anonymous ? 401 : 200)
    if (url === '/api/auth/csrf') return response({ token: 'csrf-test' })
    if (url === '/api/auth/login') return response(member)
    if (url === '/api/auth/logout') return response(null)
    if (url === '/api/topics/1') return options.readTopic?.() ?? response(topic, options.topicMissing ? 404 : 200)
    if (url === '/api/topics/1/reviews?page=1') return response({ items: [], page: 1, pageSize: 6, totalCount: 0 })
    if (url === '/api/topics/1/reviews/mine') return options.readMine?.() ?? response({ id: options.mine }, options.mine ? 200 : 404)
    if (url === '/api/topics/1/reviews' && init?.method === 'POST') {
      if (options.network) throw new Error('offline')
      if (options.post) return options.post()
      return response(options.postStatus ? { errors: options.fieldErrors } : { id: 42 }, options.postStatus ?? 201)
    }
    if (url === '/api/reviews/42') return response(detail)
    if (url === '/api/reviews/77') return response({ ...detail, id: 77 })
    throw new Error(`Unexpected request: ${url}`)
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

async function fillForm() {
  await screen.findByLabelText('3点')
  fireEvent.click(screen.getByLabelText('3点'))
  fireEvent.change(screen.getByLabelText(/レビュータイトル/), { target: { value: ' あと5分 ' } })
  fireEvent.change(screen.getByLabelText(/レビュー本文/), { target: { value: ' と思ったら\n30分。 ' } })
}

beforeEach(() => window.history.replaceState({}, '', '/topics/1/reviews/new'))
afterEach(() => { vi.unstubAllGlobals(); vi.restoreAllMocks() })

it('評価は未選択で始まり、必須と文字数を検証して不正な入力を送信しない', async () => {
  const api = mockApi()
  render(<App />)
  expect(await screen.findByLabelText('3点')).not.toBeChecked()
  await userEvent.click(screen.getByRole('button', { name: 'レビューを投稿する' }))
  expect(screen.getByText('星評価を選択してください')).toBeInTheDocument()
  expect(screen.getByText('タイトルを入力してください。')).toBeInTheDocument()
  expect(screen.getByText('本文を入力してください。')).toBeInTheDocument()
  await fillForm()
  fireEvent.change(screen.getByLabelText(/レビュータイトル/), { target: { value: 'あ'.repeat(51) } })
  fireEvent.change(screen.getByLabelText(/レビュー本文/), { target: { value: 'い'.repeat(3001) } })
  expect(screen.getByText('51 / 50')).toBeInTheDocument()
  expect(screen.getByText('3001 / 3000')).toBeInTheDocument()
  await userEvent.click(screen.getByRole('button', { name: 'レビューを投稿する' }))
  expect(screen.getByText('タイトルは50文字以内で入力してください。')).toBeInTheDocument()
  expect(screen.getByText('本文は3,000文字以内で入力してください。')).toBeInTheDocument()
  expect(api.mock.calls.filter(([, init]) => init?.method === 'POST')).toHaveLength(0)
})

it('CSRF付きで投稿し、保存内容を再取得した詳細へ移動する', async () => {
  const api = mockApi()
  const confirm = vi.spyOn(window, 'confirm')
  render(<App />)
  await fillForm()
  await userEvent.click(screen.getByRole('button', { name: 'レビューを投稿する' }))
  expect(await screen.findByRole('heading', { name: 'あと5分' })).toBeInTheDocument()
  expect(screen.getByText('レビューを投稿しました。')).toBeInTheDocument()
  expect(screen.getByText('と思ったら 30分。')).toHaveTextContent('と思ったら 30分。')
  expect(window.location.pathname).toBe('/reviews/42')
  expect(api).toHaveBeenCalledWith('/api/topics/1/reviews', expect.objectContaining({
    method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': 'csrf-test' },
    body: JSON.stringify({ rating: 3, title: 'あと5分', body: 'と思ったら\n30分。' }),
  }))
  expect(confirm).not.toHaveBeenCalled()
})

it('未ログインでも投稿画面へ進めて、ゲスト投稿の条件とログイン導線を確認できる', async () => {
  window.history.replaceState({}, '', '/topics/1')
  const api = mockApi({ anonymous: true })
  render(<App />)
  await userEvent.click(await screen.findByRole('link', { name: 'レビューを投稿する' }))
  expect(await screen.findByText('投稿者名：ゲスト')).toBeInTheDocument()
  expect(screen.getByText(/ゲスト投稿は、投稿後の編集・削除ができません/)).toBeInTheDocument()
  expect(api.mock.calls.some(([url]) => url.endsWith('/reviews/mine'))).toBe(false)
  const login = screen.getAllByRole('link', { name: 'ログイン' }).find(link => link.closest('.form-notice'))!
  await userEvent.click(login)
  expect(await screen.findByRole('heading', { name: 'ログイン' })).toBeInTheDocument()
  await userEvent.type(screen.getByLabelText('メールアドレス'), 'member@example.test')
  await userEvent.type(screen.getByLabelText('パスワード'), 'dummy-password')
  await userEvent.click(screen.getByRole('button', { name: 'ログインする' }))
  expect(await screen.findByLabelText('1点')).toBeInTheDocument()
  expect(window.location.pathname).toBe('/topics/1/reviews/new')
})

it('ゲスト投稿を明示してCSRF付きで送信し、投稿後の詳細へ移動する', async () => {
  const api = mockApi({ anonymous: true })
  render(<App />)
  await fillForm()
  await userEvent.click(screen.getByRole('button', { name: 'レビューを投稿する' }))
  expect(await screen.findByText('レビューを投稿しました。')).toBeInTheDocument()
  expect(api).toHaveBeenCalledWith('/api/topics/1/reviews', expect.objectContaining({
    method: 'POST', headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': 'csrf-test' },
    body: JSON.stringify({ rating: 3, title: 'あと5分', body: 'と思ったら\n30分。', isGuest: true }),
  }))
})

it('ゲスト投稿が制限された場合は入力を保持して待機を案内する', async () => {
  mockApi({ anonymous: true, postStatus: 429 })
  render(<App />)
  await fillForm()
  await userEvent.click(screen.getByRole('button', { name: 'レビューを投稿する' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('投稿が集中しています。')
  expect(screen.getByLabelText(/レビュー本文/)).toHaveValue(' と思ったら\n30分。 ')
})

it('入力中のキャンセルとヘッダー遷移を確認し、拒否時は内容を保持する', async () => {
  mockApi()
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
  render(<App />)
  await fillForm()
  await userEvent.click(screen.getByRole('link', { name: '参考になった？ お題一覧へ' }))
  expect(confirm).toHaveBeenCalled()
  expect(screen.getByLabelText(/レビュータイトル/)).toHaveValue(' あと5分 ')
  const event = new Event('beforeunload', { cancelable: true })
  window.dispatchEvent(event)
  expect(event.defaultPrevented).toBe(true)
  confirm.mockReturnValue(true)
  await userEvent.click(screen.getByRole('link', { name: 'キャンセル' }))
  await screen.findByRole('heading', { name: /このお題のレビュー/ })
  expect(window.location.pathname).toBe('/topics/1')
})

it('投稿済みなら新規フォームを表示せず既存レビューを案内する', async () => {
  mockApi({ mine: 42 })
  render(<App />)
  expect(await screen.findByRole('link', { name: '投稿したレビューを見る →' })).toHaveAttribute('href', '/reviews/42')
  expect(screen.queryByRole('button', { name: 'レビューを投稿する' })).not.toBeInTheDocument()
})

it.each([400, 404, 409, 500])('投稿APIが%sを返した場合は入力を残して日本語で案内する', async status => {
  mockApi({ postStatus: status, fieldErrors: status === 400 ? { Title: ['サーバーでタイトルが拒否されました。'] } : undefined })
  render(<App />)
  await fillForm()
  await userEvent.click(screen.getByRole('button', { name: 'レビューを投稿する' }))
  await waitFor(() => expect(screen.getAllByRole('alert').length).toBeGreaterThan(0))
  expect(screen.getByLabelText(/レビュータイトル/)).toHaveValue(' あと5分 ')
  expect(window.location.pathname).toBe('/topics/1/reviews/new')
})

it('通信失敗でも入力を残す', async () => {
  mockApi({ network: true })
  render(<App />)
  await fillForm()
  await userEvent.click(screen.getByRole('button', { name: 'レビューを投稿する' }))
  expect(await screen.findByText('投稿できませんでした。通信状態を確認して再度お試しください。')).toBeInTheDocument()
  expect(screen.getByLabelText(/レビュー本文/)).toHaveValue(' と思ったら\n30分。 ')
})

it('認証切れの案内から再ログインできる', async () => {
  mockApi({ postStatus: 401 })
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true)
  render(<App />)
  await fillForm()
  await userEvent.click(screen.getByRole('button', { name: 'レビューを投稿する' }))
  await userEvent.click(await screen.findByRole('link', { name: '再ログインする' }))
  expect(confirm).toHaveBeenCalled()
  expect(await screen.findByRole('heading', { name: 'ログイン' })).toBeInTheDocument()
  await userEvent.type(screen.getByLabelText('メールアドレス'), 'member@example.test')
  await userEvent.type(screen.getByLabelText('パスワード'), 'dummy-password')
  await userEvent.click(screen.getByRole('button', { name: 'ログインする' }))
  expect(await screen.findByLabelText('3点')).toBeInTheDocument()
})

it('入力中のログアウトを拒否すれば入力と認証状態を保持する', async () => {
  const api = mockApi()
  vi.spyOn(window, 'confirm').mockReturnValue(false)
  render(<App />)
  await fillForm()
  await userEvent.click(screen.getByRole('button', { name: member.displayName }))
  await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
  expect(screen.getByLabelText(/レビュータイトル/)).toHaveValue(' あと5分 ')
  expect(api.mock.calls.some(([url]) => url === '/api/auth/logout')).toBe(false)
})

it('投稿処理中はフォームを止めて二重送信しない', async () => {
  let finish!: (value: Response) => void
  const pending = new Promise<Response>(resolve => { finish = resolve })
  const api = mockApi({ post: () => pending })
  render(<App />)
  await fillForm()
  await userEvent.click(screen.getByRole('button', { name: 'レビューを投稿する' }))
  expect(await screen.findByRole('button', { name: '投稿中…' })).toBeDisabled()
  expect(screen.getByLabelText(/レビュー本文/)).toBeDisabled()
  fireEvent.submit(screen.getByLabelText(/レビュー本文/).closest('form')!)
  expect(api.mock.calls.filter(([url]) => url === '/api/topics/1/reviews')).toHaveLength(1)
  await userEvent.click(screen.getByRole('link', { name: '参考になった？ お題一覧へ' }))
  expect(window.location.pathname).toBe('/topics/1/reviews/new')
  finish(response({ id: 42 }, 201))
  await screen.findByRole('heading', { name: 'あと5分' })
})

it('存在しないお題にはフォームを表示しない', async () => {
  mockApi({ topicMissing: true })
  render(<App />)
  expect(await screen.findByText('お題が見つかりません。')).toBeInTheDocument()
  expect(screen.queryByLabelText(/レビュータイトル/)).not.toBeInTheDocument()
})

it.each([true, false])('レビュー詳細のお題カードにタグ・平均評価と未投稿の閲覧者への投稿ボタンを表示する（未ログイン：%s）', async anonymous => {
  window.history.replaceState({}, '', '/reviews/42')
  mockApi({ anonymous, readTopic: () => response({ ...topic, averageRating: 4.5, reviewCount: 8 }) })
  render(<App />)
  const card = await screen.findByRole('region', { name: 'お題情報' })
  expect(within(card).getByRole('heading', { name: '二度寝' })).toBeInTheDocument()
  expect(within(card).getByLabelText('タグ')).toHaveTextContent('#朝')
  expect(await within(card).findByLabelText('平均評価 4.5 / 5、8件のレビュー')).toBeInTheDocument()
  expect(screen.getByLabelText('評価 3点 / 5点')).toBeInTheDocument()
  expect(await within(card).findByRole('link', { name: 'レビューを投稿する' })).toHaveAttribute('href', '/topics/1/reviews/new')
  expect(within(card).queryByRole('button')).not.toBeInTheDocument()
})

it('お題の評価取得に失敗してもレビュー本文を表示し、再取得できる', async () => {
  window.history.replaceState({}, '', '/reviews/42')
  let attempts = 0
  mockApi({ readTopic: () => ++attempts === 1 ? response(null, 500) : response({ ...topic, tags: [] }) })
  render(<App />)
  expect(await screen.findByRole('alert')).toHaveTextContent('お題の評価を読み込めませんでした。')
  expect(screen.getByRole('heading', { name: 'あと5分' })).toBeInTheDocument()
  expect(screen.getByText('と思ったら 30分。')).toBeInTheDocument()
  await userEvent.click(screen.getByRole('button', { name: '再読み込み' }))
  expect(await screen.findByLabelText('評価はまだありません、0件のレビュー')).toBeInTheDocument()
  expect(screen.queryByLabelText('タグ')).not.toBeInTheDocument()
})

it.each(['/topics/1', '/reviews/42'])('本人の投稿があれば編集表示になり、ログアウトで編集ボタンを消す（%s）', async path => {
  window.history.replaceState({}, '', path)
  mockApi({ mine: 42 })
  render(<App />)
  expect(await screen.findByRole('link', { name: 'レビューを編集する' })).toHaveAttribute('href', '/reviews/42/edit')
  expect(screen.queryByRole('link', { name: 'レビューを投稿する' })).not.toBeInTheDocument()
  await userEvent.click(screen.getByRole('button', { name: member.displayName }))
  await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
  await screen.findByRole('link', { name: 'ログイン' })
  expect(await screen.findByRole('link', { name: 'レビューを投稿する' })).toHaveAttribute('href', '/topics/1/reviews/new')
  expect(screen.queryByRole('link', { name: 'レビューを編集する' })).not.toBeInTheDocument()
})

it('お題詳細では未投稿なら投稿ボタンから新規フォームへ進む', async () => {
  window.history.replaceState({}, '', '/topics/1')
  mockApi()
  render(<App />)
  await userEvent.click(await screen.findByRole('link', { name: 'レビューを投稿する' }))
  expect(await screen.findByLabelText('1点')).toBeInTheDocument()
  expect(screen.queryByRole('link', { name: 'レビューを編集する' })).not.toBeInTheDocument()
})

it('他人のレビュー詳細で自分も投稿済みなら投稿・編集ボタンを表示しない', async () => {
  window.history.replaceState({}, '', '/reviews/42')
  mockApi({ mine: 77 })
  render(<App />)
  const card = await screen.findByRole('region', { name: 'お題情報' })
  await within(card).findByLabelText('評価はまだありません、0件のレビュー')
  await waitFor(() => expect(within(card).queryByRole('button')).not.toBeInTheDocument())
  expect(within(card).queryByRole('link', { name: 'レビューを編集する' })).not.toBeInTheDocument()
  expect(within(card).queryByRole('link', { name: 'レビューを投稿する' })).not.toBeInTheDocument()
  expect(window.location.pathname).toBe('/reviews/42')
})

it('自分のレビュー詳細では編集ボタンから自分の編集画面へ進む', async () => {
  window.history.replaceState({}, '', '/reviews/77')
  mockApi({ mine: 77 })
  render(<App />)
  await userEvent.click(await screen.findByRole('link', { name: 'レビューを編集する' }))
  expect(await screen.findByLabelText(/レビュータイトル/)).toHaveValue(detail.title)
  expect(window.location.pathname).toBe('/reviews/77/edit')
})

it('他人のレビューで投稿済みのボタンを隠しても、お題詳細では自分の編集ボタンを表示する', async () => {
  window.history.replaceState({}, '', '/reviews/42')
  mockApi({ mine: 77 })
  render(<App />)
  const card = await screen.findByRole('region', { name: 'お題情報' })
  await waitFor(() => expect(within(card).queryByRole('button')).not.toBeInTheDocument())
  expect(screen.queryByRole('link', { name: 'レビューを編集する' })).not.toBeInTheDocument()
  await userEvent.click(within(card).getByRole('link', { name: '二度寝' }))
  expect(await screen.findByRole('link', { name: 'レビューを編集する' })).toHaveAttribute('href', '/reviews/77/edit')
})

it('他人のレビューでボタン非表示の状態からログアウトすると未ログインの投稿導線を表示する', async () => {
  window.history.replaceState({}, '', '/reviews/42')
  mockApi({ mine: 77 })
  render(<App />)
  const card = await screen.findByRole('region', { name: 'お題情報' })
  await waitFor(() => expect(within(card).queryByRole('button')).not.toBeInTheDocument())
  expect(screen.queryByRole('link', { name: 'レビューを投稿する' })).not.toBeInTheDocument()
  await userEvent.click(screen.getByRole('button', { name: member.displayName }))
  await userEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
  expect(await screen.findByRole('link', { name: 'レビューを投稿する' })).toHaveAttribute('href', '/topics/1/reviews/new')
  expect(screen.queryByRole('link', { name: 'レビューを編集する' })).not.toBeInTheDocument()
})

it('本人の投稿確認に失敗したときは投稿リンクを表示せず、再確認で編集表示にする', async () => {
  window.history.replaceState({}, '', '/topics/1')
  let attempts = 0
  mockApi({ readMine: () => ++attempts === 1 ? response(null, 500) : response({ id: 42 }) })
  render(<App />)
  expect(await screen.findByRole('alert')).toHaveTextContent('投稿状況を確認できませんでした。')
  expect(screen.queryByRole('link', { name: 'レビューを投稿する' })).not.toBeInTheDocument()
  await userEvent.click(screen.getByRole('button', { name: '再確認' }))
  expect(await screen.findByRole('link', { name: 'レビューを編集する' })).toBeInTheDocument()
})
