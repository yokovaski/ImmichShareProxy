<script setup lang="ts">
import { ref } from 'vue'
import { unlockShare } from '../api/client'
import { ApiError } from '../api/types'

const props = defineProps<{
  shareKey: string
  keyType: 'key' | 'slug'
  invalid?: boolean
}>()

const emit = defineEmits<{
  (e: 'unlocked'): void
}>()

const password = ref('')
const submitting = ref(false)
const error = ref(props.invalid ? 'Invalid password' : '')

async function submit() {
  if (!password.value || submitting.value) return
  submitting.value = true
  error.value = ''
  try {
    await unlockShare(props.shareKey, password.value, props.keyType)
    emit('unlocked')
  }
  catch (err) {
    if (err instanceof ApiError && err.status === 401) {
      error.value = 'Invalid password'
    }
    else if (err instanceof ApiError && err.status === 404) {
      error.value = 'Share not found'
    }
    else {
      error.value = (err as Error).message
    }
    password.value = ''
  }
  finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="flex min-h-screen items-center justify-center">
    <form
      class="w-full max-w-sm rounded-lg bg-neutral-800/60 p-6 shadow-xl ring-1 ring-white/5"
      @submit.prevent="submit"
    >
      <div class="mb-4 flex items-center gap-3">
        <svg
          xmlns="http://www.w3.org/2000/svg"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          stroke-width="2"
          stroke-linecap="round"
          stroke-linejoin="round"
          class="h-6 w-6 opacity-80"
        >
          <rect x="3" y="11" width="18" height="11" rx="2"/>
          <path d="M7 11V7a5 5 0 0 1 10 0"/>
        </svg>
        <h1 class="text-lg font-semibold">This share is password protected</h1>
      </div>

      <label class="mb-2 block text-xs uppercase tracking-wide opacity-70" for="pw">Password</label>
      <input
        id="pw"
        v-model="password"
        type="password"
        autocomplete="current-password"
        :autofocus="true"
        class="mb-3 block w-full rounded border border-white/10 bg-neutral-900 px-3 py-2 text-sm focus:border-white/40 focus:outline-none"
      >

      <p v-if="error" class="mb-3 text-sm text-red-300">{{ error }}</p>

      <button
        type="submit"
        :disabled="submitting || !password"
        class="inline-flex w-full items-center justify-center rounded bg-white/10 px-3 py-2 text-sm font-medium hover:bg-white/20 disabled:opacity-50"
      >
        {{ submitting ? 'Unlocking…' : 'Unlock' }}
      </button>
    </form>
  </div>
</template>
