export type ProfileReview = {
  id: number; topicId: number; topicName: string; imageUrl: string
  rating: number; title: string; body: string; createdAt: string; helpfulCount: number
}
export type PublicProfile = { isDeleted: true } | {
  isDeleted: false; displayName: string; biography: string | null
  reviews: { items: ProfileReview[]; page: number; pageSize: number; totalCount: number }
}

/** 公開情報のみを取得する。退会状態と存在しないユーザーを区別する。 */
export async function getPublicProfile(userId: string, page: number, signal: AbortSignal): Promise<PublicProfile | null> {
  const response = await fetch(`/api/users/${encodeURIComponent(userId)}?page=${page}`, {
    signal, credentials: 'same-origin', cache: 'no-store',
  })
  if (response.status === 404) return null
  if (!response.ok) throw new Error(`公開プロフィールの取得に失敗しました: HTTP ${response.status}`)
  return response.json() as Promise<PublicProfile>
}
