import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterEach, vi } from 'vitest'

// 既存の画面操作テストでは共有情報の通信を分離する。実際のhead更新はPageMetadata.test.tsxで検証する。
vi.mock('../PageMetadata', () => ({ PageMetadata: () => null }))

// jsdomには実レイアウトとスクロールがないため、画面テストではブラウザーAPIを置き換える。
window.scrollTo = vi.fn()
globalThis.ResizeObserver = class {
  observe() {}
  unobserve() {}
  disconnect() {}
}

afterEach(cleanup)
