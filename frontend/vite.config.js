import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const frontendDir = path.dirname(fileURLToPath(import.meta.url));

export default defineConfig({
  root: frontendDir,
  base: '/Scripts/react-app/',
  plugins: [react()],
  server: {
    host: 'localhost',
    port: 5173,
    strictPort: true,
    proxy: {
      '/Account': {
        target: 'https://localhost:44356',
        changeOrigin: true,
        secure: false
      }
    }
  },
  build: {
    outDir: path.resolve(frontendDir, '../Scripts/react-app'),
    emptyOutDir: true,
    manifest: true,
    rollupOptions: {
      input: path.resolve(frontendDir, 'src/main.jsx')
    }
  }
});
