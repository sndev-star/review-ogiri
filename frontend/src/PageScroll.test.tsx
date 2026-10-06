import { act, fireEvent, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { createMemoryRouter, Link, Outlet, RouterProvider } from 'react-router-dom'
import { PageScroll } from './PageScroll'

let height = 2000
let resize: ResizeObserverCallback

beforeEach(() => {
  height = 2000
  vi.spyOn(document.documentElement, 'scrollHeight', 'get').mockImplementation(() => height)
  vi.stubGlobal('scrollY', 0)
  vi.stubGlobal('scrollX', 0)
  vi.stubGlobal('ResizeObserver', class {
    constructor(callback: ResizeObserverCallback) { resize = callback }
    observe() {}
    disconnect() {}
  })
  vi.spyOn(window, 'scrollTo').mockClear()
})
afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals() })

function mount() {
  const router = createMemoryRouter([{ path: '/', element: <><PageScroll /><Link to="/a">Aへ</Link><Link to="/b">Bへ</Link><Link to="/a?page=2">次のページ</Link><Outlet /></>, children: [
    { path: 'a', element: <h1>A画面</h1> }, { path: 'b', element: <h1>B画面</h1> },
  ] }], { initialEntries: ['/a'] })
  render(<RouterProvider router={router} />)
  return router
}
function scroll(y: number) {
  vi.stubGlobal('scrollY', y)
  fireEvent.scroll(window)
}

it('別画面とページ番号の切り替えでは元のスクロール位置を引き継がない', async () => {
  mount()
  scroll(800)
  await userEvent.click(screen.getByRole('link', { name: 'Bへ' }))
  expect(window.scrollTo).toHaveBeenLastCalledWith({ left: 0, top: 0, behavior: 'instant' })
  scroll(600)
  await userEvent.click(screen.getByRole('link', { name: '次のページ' }))
  expect(window.scrollTo).toHaveBeenLastCalledWith({ left: 0, top: 0, behavior: 'instant' })
})

it('戻る・進むではそれぞれの履歴の位置を復元する', async () => {
  const router = mount()
  scroll(800)
  await userEvent.click(screen.getByRole('link', { name: 'Bへ' }))
  scroll(200)
  await act(() => router.navigate(-1))
  expect(window.scrollTo).toHaveBeenLastCalledWith({ left: 0, top: 800, behavior: 'instant' })
  await act(() => router.navigate(1))
  expect(window.scrollTo).toHaveBeenLastCalledWith({ left: 0, top: 200, behavior: 'instant' })
})

it('戻った画面の本文が読み込まれてから保存位置へ再移動する', async () => {
  const router = mount()
  scroll(800)
  await userEvent.click(screen.getByRole('link', { name: 'Bへ' }))
  height = 900
  await act(() => router.navigate(-1))
  vi.mocked(window.scrollTo).mockClear()
  height = 2000
  act(() => resize([], {} as ResizeObserver))
  expect(window.scrollTo).toHaveBeenLastCalledWith({ left: 0, top: 800, behavior: 'instant' })
})

it('復元待ち中にユーザーがスクロールしたら自動移動を止める', async () => {
  const router = mount()
  scroll(800)
  await userEvent.click(screen.getByRole('link', { name: 'Bへ' }))
  height = 900
  await act(() => router.navigate(-1))
  fireEvent.wheel(window)
  vi.mocked(window.scrollTo).mockClear()
  height = 2000
  act(() => resize([], {} as ResizeObserver))
  expect(window.scrollTo).not.toHaveBeenCalled()
})
