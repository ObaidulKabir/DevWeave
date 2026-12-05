import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';
import { buildInfo, proxyTarget } from './build-info.mjs';

const build = buildInfo();
const apiTarget = proxyTarget();

// The dev server proxies control-plane traffic to DevWeave.Api so the studio can call the API
// without CORS configuration (see src/DevWeave.Api/Properties/launchSettings.json for the port).
export default defineConfig({
  plugins: [react(), tailwindcss()],
  define: {
    __DEVWEAVE_VERSION__: JSON.stringify(build.version),
    __DEVWEAVE_COMMIT__: JSON.stringify(build.commit),
    __DEVWEAVE_BUILT_AT__: JSON.stringify(build.builtAt),
  },
  server: {
    host: '127.0.0.1',
    port: 5174,
    strictPort: true,
    proxy: {
      '/api': { target: apiTarget, changeOrigin: true },
      '/auth': { target: apiTarget, changeOrigin: true },
      '/health': { target: apiTarget, changeOrigin: true },
      '/version': { target: apiTarget, changeOrigin: true },
      '/tenants': { target: apiTarget, changeOrigin: true },
      '/schemas': { target: apiTarget, changeOrigin: true },
      '/relation-types': { target: apiTarget, changeOrigin: true },
    },
  },
});
