// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest';
import { mount, tick, unmount } from 'svelte';
import SubjectRegionBreakdown from './SubjectRegionBreakdown.svelte';
import type { SubjectRegionBreakdown as Row } from '$lib/types/dashboard';

let component: ReturnType<typeof mount> | undefined;

const rows: Row[] = [
	{ name: 'LIMPOPO', schoolCount: 10, totalWrote: 500, achieved: null, percentAchieved: null },
	{ name: 'GAUTENG', schoolCount: 20, totalWrote: 900, achieved: 720, percentAchieved: 80 },
	{ name: 'FREE STATE', schoolCount: 8, totalWrote: 300, achieved: 255, percentAchieved: 85 }
];

async function render(props: Record<string, unknown>) {
	const target = document.createElement('div');
	document.body.append(target);
	component = mount(SubjectRegionBreakdown, {
		target,
		props: { rows, kind: 'province', onSelect: vi.fn(), ...props }
	});
	await tick();
	return target;
}

afterEach(async () => {
	if (component) await unmount(component);
	component = undefined;
	document.body.replaceChildren();
});

describe('subject regional breakdown', () => {
	it('orders regions by pass rate with unavailable results last', async () => {
		const target = await render({});
		const names = [...target.querySelectorAll('[data-region-slice]')].map((row) =>
			row.getAttribute('data-region-slice')
		);
		expect(names).toEqual(['FREE STATE', 'GAUTENG', 'LIMPOPO']);
		expect(target.textContent).toContain('Free State');
	});

	it('sizes pie slices by share of learners who wrote', async () => {
		const target = await render({});

		expect(target.querySelectorAll('[data-region-slice]')).toHaveLength(3);
		// 900 of 1,700 learners wrote in Gauteng.
		expect(target.textContent).toContain('52.9%');
	});

	it('drills into a region by click or keyboard and marks the selected one', async () => {
		const onSelect = vi.fn();
		const target = await render({ onSelect, selected: 'GAUTENG', kind: 'district' });
		const gauteng = target.querySelector<HTMLElement>('[data-region-slice="GAUTENG"]')!;
		const limpopo = target.querySelector<HTMLElement>('[data-region-slice="LIMPOPO"]')!;

		gauteng.dispatchEvent(new MouseEvent('click', { bubbles: true }));
		limpopo.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));

		expect(onSelect.mock.calls).toEqual([['GAUTENG'], ['LIMPOPO']]);
		expect(gauteng.getAttribute('aria-current')).toBe('true');
		expect(limpopo.hasAttribute('aria-current')).toBe(false);
		expect(target.querySelector('ul')).toBeNull();
	});

	it('shows region details when a segment is hovered or focused', async () => {
		const target = await render({ kind: 'district' });
		const gauteng = target.querySelector('[data-region-slice="GAUTENG"]')!;
		const centerLabel = () => target.querySelector('text')?.textContent?.trim();

		gauteng.dispatchEvent(new MouseEvent('mouseenter'));
		await tick();
		expect(centerLabel()).toBe('Gauteng');
		expect(target.querySelector('svg')?.textContent).toContain('80.0% pass rate');

		gauteng.dispatchEvent(new MouseEvent('mouseleave'));
		await tick();
		expect(centerLabel()).toBe('Learners who wrote');

		gauteng.dispatchEvent(new FocusEvent('focus'));
		await tick();
		expect(centerLabel()).toBe('Gauteng');

		gauteng.dispatchEvent(new FocusEvent('blur'));
		await tick();
		expect(centerLabel()).toBe('Learners who wrote');
	});
});
