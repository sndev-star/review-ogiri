export type TopicSummary = {
  id: string
  name: string
  imageUrl: string
  createdAt: string
  averageRating: number | null
  reviewCount: number
}

export type TopicPage = {
  items: TopicSummary[]
  page: number
  pageSize: number
  totalCount: number
}

export type TopicDetail = TopicSummary & { tags: string[] }

async function readResponse<T>(response: Response): Promise<T> {
  if (!response.ok) throw new Error(`HTTP ${response.status}`)
  return (await response.json()) as T
}

/** お題の一覧を新着順・24件単位で取得する。 */
export async function getTopics(page: number, signal: AbortSignal): Promise<TopicPage> {
  const response = await fetch(`/api/topics?page=${page}`, { signal })
  return readResponse<TopicPage>(response)
}

/** お題の詳細を取得する。削除済みまたは存在しない場合はnullを返す。 */
export async function getTopic(id: string, signal: AbortSignal): Promise<TopicDetail | null> {
  const response = await fetch(`/api/topics/${encodeURIComponent(id)}`, { signal })
  if (response.status === 404) return null
  return readResponse<TopicDetail>(response)
}
