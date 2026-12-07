/**
 * Build-time stand-in for `sveltekit-superforms/adapters`, wired up by the alias
 * in `vite.config.ts`. The real entry re-exports every validation adapter, which
 * drags typebox, effect, class-validator, arktype and others into the build
 * (about 1,700 extra modules) even though only Zod 4 is used. Add an export here
 * if another adapter is ever needed.
 */
export {
	zod as zod4,
	zodClient as zod4Client
} from '../../../node_modules/sveltekit-superforms/dist/adapters/zod4.js';
