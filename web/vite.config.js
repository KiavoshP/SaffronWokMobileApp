import { defineConfig, loadEnv } from 'vite';

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '');
  return {
    server: {
      proxy: {
        '/api': {
          target: env.SAFFRONWOK_API_TARGET || 'https://api.saffronwok.com',
          changeOrigin: true,
        },
      },
    },
  };
});
