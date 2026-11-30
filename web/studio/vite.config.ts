import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';
import { buildInfo } from './build-info.mjs';

const build = buildInfo();

// The dev server proxies control-plane traffic to DevWeave.Api so the studio can call the API
// without CORS configuration (see src/DevWeave.Api/Properties/launchSettings.json for the port).
export default defineConfig({
  plugins: [react(), tailwindcss()],
  define: {
    __STUDIO_VERSION__: JSON.stringify(build.version),
    __STUDIO_COMMIT__: JSON.stringify(build.commit),
    __STUDIO_BUILT_AT__: JSON.stringify(build.builtAt),
  },
  server: {
    host: '127.0.0.1',
    port: 5174,
    strictPort: true,
    proxy: {
      '/api': { target: 'http://localhost:5080', changeOrigin: true },
      '/auth': { target: 'http://localhost:5080', changeOrigin: true },
      '/health': { target: 'http://localhost:5080', changeOrigin: true },
      '/version': { target: 'http://localhost:5080', changeOrigin: true },
      '/tenants': { target: 'http://localhost:5080', changeOrigin: true },
      '/schemas': { target: 'http://localhost:5080', changeOrigin: true },
      '/relation-types': { target: 'http://localhost:5080', changeOrigin: true },
    },
  },
});
