import { act, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { Link, MemoryRouter } from 'react-router-dom'
import { PageMetadata } from './PageMetadata'

vi.unmock('./PageMetadata')

const metadata = (title: string, includeOgp = true, noIndex = false) => ({
  title, description: title + 'の説明', url: 'https://share.example/topics',
  image: { url: 'https://share.example/ogp.png', alt: '共通画像', type: 'image/png', width: 1200, height: 630 },
  noIndex, includeOgp,
})

function setup(path = '/topics') {
  render(<MemoryRouter initialEntries={[path]}><PageMetadata />
    <Link to="/reviews/1">レビュー</Link><Link to="/reset-password?token=secret">再設定</Link>
  </MemoryRouter>)
}

afterEach(() => {
  vi.unstubAllGlobals()
  document.head.querySelectorAll('meta[data-page-metadata]').forEach(node => node.remove())
  delete document.documentElement.dataset.metadataPath
})

describe('ページのメタ情報', () => {
  it('初回HTMLの情報を保持し、取得後は安全に更新して重複させない', async () => {
    document.title = '初回HTML'
    const tag = document.createElement('meta')
    tag.setAttribute('property', 'og:title')
    tag.dataset.pageMetadata = ''
    tag.content = '初回HTML'
    document.head.append(tag)
    let finish!: (response: Response) => void
    vi.stubGlobal('fetch', vi.fn(() => new Promise<Response>(resolve => { finish = resolve })))
    setup()
    expect(document.title).toBe('初回HTML')
    await waitFor(() => expect(finish).toBeDefined())
    await act(async () => { finish(Response.json(metadata('タイトル"><script>危険</script>'))) })
    expect(document.title).toBe('タイトル"><script>危険</script>')
    expect(document.head.querySelectorAll('meta[property="og:title"]')).toHaveLength(1)
    expect(document.head.querySelector('meta[property="og:title"]')).toHaveAttribute('content', document.title)
    expect(document.head.querySelector('script')).toBeNull()
    expect(document.head.querySelector('meta[name="twitter:card"]')).toHaveAttribute('content', 'summary_large_image')
  })

  it('操作ページへ移動したら以前の共有情報を消し、トークンを送らずnoindexにする', async () => {
    const fetchMock = vi.fn(async (url: string) => Response.json(metadata(url.includes('reset-password') ? '再設定' : '一覧', !url.includes('reset-password'), url.includes('reset-password'))))
    vi.stubGlobal('fetch', fetchMock)
    setup()
    await waitFor(() => expect(document.title).toBe('一覧'))
    fireEvent.click(screen.getByText('再設定'))
    await waitFor(() => expect(document.title).toBe('再設定'))
    expect(fetchMock.mock.calls.at(-1)?.[0]).toBe('/api/page-metadata?path=%2Freset-password')
    expect(document.head.querySelector('meta[property="og:title"]')).toBeNull()
    expect(document.head.querySelector('meta[name="robots"]')).toHaveAttribute('content', 'noindex')
  })

  it('古い画面の遅い応答を反映せず、404応答では公開情報を残さない', async () => {
    let oldResponse!: (response: Response) => void
    vi.stubGlobal('fetch', vi.fn((url: string) => url.includes('reviews')
      ? Promise.resolve(Response.json(metadata('見つかりません', false, true), { status: 404 }))
      : new Promise<Response>(resolve => { oldResponse = resolve })))
    setup()
    await waitFor(() => expect(oldResponse).toBeDefined())
    fireEvent.click(screen.getByText('レビュー'))
    await waitFor(() => expect(document.title).toBe('見つかりません'))
    await act(async () => { oldResponse(Response.json(metadata('古い一覧'))) })
    expect(document.title).toBe('見つかりません')
    expect(document.head.querySelector('meta[property="og:title"]')).toBeNull()
    expect(document.head.querySelector('meta[name="robots"]')).toHaveAttribute('content', 'noindex')
  })

  it('取得失敗時に前の投稿内容を残さない', async () => {
    vi.stubGlobal('fetch', vi.fn(async (url: string) => {
      if (url.includes('reviews')) throw new Error('offline')
      return Response.json(metadata('一覧'))
    }))
    setup()
    await waitFor(() => expect(document.title).toBe('一覧'))
    fireEvent.click(screen.getByText('レビュー'))
    await waitFor(() => expect(document.title).toBe('参考になった？'))
    expect(document.head.querySelector('meta[property="og:title"]')).toBeNull()
    expect(document.head.querySelector('meta[name="robots"]')).toHaveAttribute('content', 'noindex')
  })
})
