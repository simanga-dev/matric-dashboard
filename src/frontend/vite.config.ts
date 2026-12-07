/// <reference types="vitest/config" />
import { paraglideVitePlugin } from '@inlang/paraglide-js';
import tailwindcss from '@tailwindcss/vite';
import { sveltekit } from '@sveltejs/kit/vite';
import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vite';

export default defineConfig({
	plugins: [
		paraglideVitePlugin({ project: './project.inlang', outdir: './src/lib/paraglide' }),
		tailwindcss(),
		sveltekit()
	],
	server: {
		host: true,
		port: Number(process.env.PORT) || 5173
	},
	resolve: {
		alias: [
			{
				// Load only the Zod 4 adapter instead of all 14 superforms adapters.
				find: /^sveltekit-superforms\/adapters$/,
				replacement: fileURLToPath(
					new URL('./src/lib/schemas/superforms-adapters.ts', import.meta.url)
				)
			}
		],
		// DOM tests need Svelte's client runtime. Production resolution is unchanged.
		...(process.env.VITEST ? { conditions: ['browser'] } : {})
	},
	test: {
		include: ['src/**/*.test.ts'],
		environment: 'node',
		setupFiles: ['src/test-setup.ts'],
		restoreMocks: true
	}
});
