// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { mount, tick, unmount } from 'svelte';
import DumbbellChart from './DumbbellChart.svelte';
import type { DumbbellRow } from './dumbbell-chart';

let component: ReturnType<typeof mount> | undefined;

const rows: DumbbellRow[] = [
	{ key: 'MATH', label: 'Mathematics', a: 61.2, b: 68, href: '/subjects/MATH' },
	{ key: 'PHYS', label: 'Physical Sciences', a: 80, b: 72.5 },
	{ key: 'CAT', label: 'Computer Applications Technology', a: null, b: 90, note: 'new' }
];

async function render(props: Record<string, unknown> = {}) {
	const target = document.createElement('div');
	document.body.append(target);
	component = mount(DumbbellChart, {
		target,
		props: { rows, label: 'Subject pass percentage', seriesA: '2023', seriesB: '2024', ...props }
	});
	await tick();
	return target;
}

function rowKeys(target: HTMLElement) {
	return [...target.querySelectorAll('[data-dumbbell-row]')].map((row) =>
		row.getAttribute('data-dumbbell-row')
	);
}

function button(target: HTMLElement, name: string) {
	const match = [...target.querySelectorAll('button')].find(
		(candidate) => candidate.textContent?.trim() === name
	);
	if (!match) throw new Error(`No ${name} button`);
	return match;
}

beforeEach(() => {
	vi.stubGlobal(
		'ResizeObserver',
		class {
			observe() {}
			unobserve() {}
			disconnect() {}
		}
	);
});

afterEach(async () => {
	if (component) await unmount(component);
	component = undefined;
	document.body.replaceChildren();
});

describe('dumbbell chart', () => {
	it('draws both dots, signed changes and the note for rows without an earlier value', async () => {
		const target = await render();
		const changes = [...target.querySelectorAll('[data-dumbbell-change]')].map((node) =>
			node.textContent?.trim()
		);

		expect(rowKeys(target)).toEqual(['CAT', 'PHYS', 'MATH']);
		expect(changes).toEqual(['new', '▼ -7.5', '▲ +6.8']);
		expect(target.querySelectorAll('[data-dumbbell-dot="a"]')).toHaveLength(2);
		expect(target.querySelectorAll('[data-dumbbell-dot="b"]')).toHaveLength(3);
		expect(target.textContent).toContain('2023');
	});

	it('links rows with an href and makes the others focusable', async () => {
		const target = await render();
		const math = target.querySelector('[data-dumbbell-row="MATH"]');
		const physics = target.querySelector('[data-dumbbell-row="PHYS"]');

		expect(math?.tagName.toLowerCase()).toBe('a');
		expect(math?.getAttribute('href')).toBe('/subjects/MATH');
		expect(physics?.getAttribute('tabindex')).toBe('0');
		expect(physics?.getAttribute('aria-label')).toBe(
			'Physical Sciences: 2023 80.0%, 2024 72.5%, down 7.5 points'
		);
	});

	it('sorts by change', async () => {
		const target = await render();

		button(target, 'Change').click();
		await tick();

		expect(rowKeys(target)).toEqual(['MATH', 'PHYS', 'CAT']);
		expect(button(target, 'Change').getAttribute('aria-pressed')).toBe('true');
	});

	it('shows a tooltip on hover and keyboard focus', async () => {
		const target = await render();
		const physics = target.querySelector('[data-dumbbell-row="PHYS"]')!;

		physics.dispatchEvent(new MouseEvent('mouseenter'));
		await tick();
		const tooltip = target.querySelector('[role="tooltip"]');
		expect(tooltip?.textContent).toContain('Physical Sciences');
		expect(tooltip?.textContent).toContain('-7.5 pts');

		physics.dispatchEvent(new MouseEvent('mouseleave'));
		await tick();
		expect(target.querySelector('[role="tooltip"]')).toBeNull();

		physics.dispatchEvent(new FocusEvent('focus'));
		await tick();
		expect(target.querySelector('[role="tooltip"]')?.textContent).toContain('80.0%');
	});

	it('offers a table alternative', async () => {
		const target = await render();

		button(target, 'Table').click();
		await tick();

		const cells = [...target.querySelectorAll('tbody tr')].map((row) =>
			[...row.querySelectorAll('td')].map((cell) => cell.textContent?.trim())
		);
		expect(target.querySelector('[data-dumbbell-chart]')).toBeNull();
		expect(cells).toEqual([
			['Computer Applications Technology', '-', '90.0%', 'new'],
			['Physical Sciences', '80.0%', '72.5%', '-7.5'],
			['Mathematics', '61.2%', '68.0%', '+6.8']
		]);
	});

	it('shows single dots without a change column when there is no earlier series', async () => {
		const target = await render({ seriesA: undefined });

		expect(target.querySelectorAll('[data-dumbbell-dot="a"]')).toHaveLength(0);
		expect(target.querySelectorAll('[data-dumbbell-change]')).toHaveLength(0);
		expect([...target.querySelectorAll('button')].map((b) => b.textContent?.trim())).toEqual([
			'Table'
		]);
	});
});
