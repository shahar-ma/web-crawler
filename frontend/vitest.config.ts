import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

// Unit tests run in jsdom with Testing Library; see src/test/setup.ts.
export default defineConfig({
  plugins: [react()],
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    include: ['src/**/*.test.{ts,tsx}'],
  },
})
