import { ref, shallowRef, onBeforeUnmount, watchEffect } from 'vue'
import { useRoute } from 'vue-router'
import { fetchShare } from '../api/client'
import { ApiError, type ShareResponse } from '../api/types'

export type ShareStatus = 'idle' | 'loading' | 'ready' | 'password' | 'invalid-password' | 'not-found' | 'error'

export function useShare() {
  const route = useRoute()

  const status = ref<ShareStatus>('idle')
  const share = shallowRef<ShareResponse | null>(null)
  const error = ref<string | null>(null)

  let controller: AbortController | null = null

  async function load() {
    controller?.abort()
    controller = new AbortController()
    status.value = 'loading'
    error.value = null

    const key = String(route.params.key ?? '')
    const keyType = route.name === 'share-short' ? 'slug' : 'key'

    if (!key) {
      status.value = 'not-found'
      return
    }

    try {
      const data = await fetchShare(key, keyType, controller.signal)
      share.value = data
      status.value = data.requiresPassword ? 'password' : 'ready'
    }
    catch (err) {
      if ((err as Error).name === 'AbortError') return
      if (err instanceof ApiError) {
        if (err.status === 401) {
          status.value = 'invalid-password'
        }
        else if (err.status === 404) {
          status.value = 'not-found'
        }
        else {
          status.value = 'error'
          error.value = err.message
        }
      }
      else {
        status.value = 'error'
        error.value = (err as Error).message
      }
    }
  }

  watchEffect(load)

  onBeforeUnmount(() => controller?.abort())

  return { status, share, error, reload: load }
}
