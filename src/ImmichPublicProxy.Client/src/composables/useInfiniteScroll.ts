import { onBeforeUnmount, onMounted, ref, type Ref } from 'vue'

export interface InfiniteScrollOptions {
  rootMargin?: string
  threshold?: number
}

export function useInfiniteScroll(
  sentinel: Ref<Element | null>,
  loadMore: () => void | Promise<void>,
  options: InfiniteScrollOptions = {},
) {
  const isLoading = ref(false)
  let observer: IntersectionObserver | null = null

  async function trigger() {
    if (isLoading.value) return
    isLoading.value = true
    try {
      await loadMore()
    }
    finally {
      isLoading.value = false
    }
  }

  onMounted(() => {
    if (!sentinel.value) return
    observer = new IntersectionObserver((entries) => {
      for (const entry of entries) {
        if (entry.isIntersecting) {
          void trigger()
        }
      }
    }, {
      rootMargin: options.rootMargin ?? '600px',
      threshold: options.threshold ?? 0,
    })
    observer.observe(sentinel.value)
  })

  onBeforeUnmount(() => observer?.disconnect())

  return { isLoading }
}
