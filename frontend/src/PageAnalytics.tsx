import { useEffect, useState } from 'react'
import { useLocation } from 'react-router-dom'
import { createPageTracker } from './analytics'

/** ページ遷移ごとに計測し、画面のタイトル取得やAPI応答には依存しない。 */
export function PageAnalytics() {
  const { pathname, key } = useLocation()
  const [track] = useState(createPageTracker)
  useEffect(() => { track(pathname, key) }, [pathname, key, track])
  return null
}
