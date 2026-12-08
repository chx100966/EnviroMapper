import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The app calls the API at /api on its own origin. In development Vite forwards /api (and the
// SignalR WebSocket) to the API: `docker compose up` (port 8081) or `dotnet run` in backend/.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': { target: process.env.API_URL ?? 'http://localhost:8081', changeOrigin: true, ws: true },
    },
  },
})
