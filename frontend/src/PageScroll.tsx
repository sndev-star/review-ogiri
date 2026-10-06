import { useLayoutEffect, useRef } from 'react'
import { useLocation, useNavigationType } from 'react-router-dom'

type Position = { x: number; y: number }

/** 新規遷移は先頭へ、履歴移動はその履歴の位置へ戻す。非同期で本文が伸びる画面にも対応する。 */
export function PageScroll() {
  const location = useLocation()
  const navigationType = useNavigationType()
  const positions = useRef(new Map<string, Position>())

  useLayoutEffect(() => {
    const previous = window.history.scrollRestoration
    window.history.scrollRestoration = 'manual'
    return () => { window.history.scrollRestoration = previous }
  }, [])

  useLayoutEffect(() => {
    const saved = navigationType === 'POP' ? positions.current.get(location.key) : undefined
    const target = saved ?? { x: 0, y: 0 }
    let waiting = Boolean(saved)
    const remember = () => {
      if (!waiting) positions.current.set(location.key, { x: window.scrollX, y: window.scrollY })
    }
    const restore = () => {
      window.scrollTo({ left: target.x, top: target.y, behavior: 'instant' })
      if (document.documentElement.scrollHeight - window.innerHeight >= target.y) {
        waiting = false
        observer.disconnect()
        remember()
      }
    }
    // 読み込み中の短い画面では保存位置まで移動できないため、本文・画像の表示後に再試行する。
    const observer = new ResizeObserver(() => { if (waiting) restore() })
    if (waiting) observer.observe(document.body)
    restore()
    // 復元待ち中でもユーザーが操作したら、その操作を優先して自動移動を終える。
    const stopWaiting = () => { waiting = false; observer.disconnect(); remember() }
    window.addEventListener('scroll', remember, { passive: true })
    window.addEventListener('wheel', stopWaiting, { passive: true })
    window.addEventListener('touchstart', stopWaiting, { passive: true })
    window.addEventListener('keydown', stopWaiting)
    return () => {
      observer.disconnect()
      window.removeEventListener('scroll', remember)
      window.removeEventListener('wheel', stopWaiting)
      window.removeEventListener('touchstart', stopWaiting)
      window.removeEventListener('keydown', stopWaiting)
    }
  }, [location.key, navigationType])
  return null
}
