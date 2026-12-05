import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  plugins: [react()],
  // Fixed build identity for tests (vite.config.ts bakes the real one in from build-info.mjs).
  define: {
    __DEVWEAVE_VERSION__: JSON.stringify('1.4.99'),
    __DEVWEAVE_COMMIT__: JSON.stringify('abc1234'),
    __DEVWEAVE_BUILT_AT__: JSON.stringify('2026-12-06T00:00:00.000Z'),
  },
  test: {
    environment: 'jsdom',
    include: ['tests/**/*.test.tsx'],
  },
});
