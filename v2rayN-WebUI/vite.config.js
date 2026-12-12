import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

const apiTarget = new URL(process.env.VITE_API_TARGET || 'http://127.0.0.1:5080')
const loopbackHosts = new Set(['localhost', '127.0.0.1', '::1', '[::1]'])
if (!['http:', 'https:'].includes(apiTarget.protocol) || !loopbackHosts.has(apiTarget.hostname.toLowerCase())) {
  throw new Error('VITE_API_TARGET must point to a loopback WebAPI during local development.')
}

export default defineConfig({
  base: './',
  publicDir: 'Public',
  plugins: [vue()],
  server: {
    host: '127.0.0.1',
    port: 5173,
    proxy: {
      '/api': {
        target: apiTarget.origin,
        changeOrigin: true,
        configure(proxy) {
          // The browser sees one Vite origin. Recreate the API origin on the
          // loopback-only dev proxy so same-origin and local-session checks pass.
          proxy.on('proxyReq', request => request.setHeader('Origin', apiTarget.origin))
        },
      },
    },
  },
})
